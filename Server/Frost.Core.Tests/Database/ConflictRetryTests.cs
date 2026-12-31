using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Frost.Core.Tests.Database;

/// <summary>
/// 競合したときに、検証からやり直す処理（ConflictRetry）を確かめる。
/// 最初のテストだけは、実際に行を書き換えて競合させる。ほかのテストで競合やロックの失敗が要るときは、渡す処理の中で例外を投げて代わりにする。
/// 設計は data-consistency.md にある。
/// </summary>
[Collection(CoreCollection.Name)]
public class ConflictRetryTests(CoreFixture core)
{
    [Fact]
    public async Task 行の版が違ったら_行を読み直してやり直す()
    {
        var id = await core.AddUserAsync();
        await using var scope = core.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FrostDbContext>();
        var retry = scope.ServiceProvider.GetRequiredService<ConflictRetry>();

        var attempts = 0;
        ServiceResult<string?>? result = null;
        var logs = await core.Logs.During(async () => result = await retry.RunAsync(async () =>
        {
            attempts++;
            var user = await db.Users.SingleAsync(u => u.Id == id);

            // 1 回目だけ、行を読んだ後に、ほかの要求がその行を書き換える
            if (attempts == 1) await ChangeBio(id, "changed");

            await using var tx = await db.Database.BeginTransactionAsync();
            await RowLocks.LockUserAsync(db, user, CancellationToken.None);
            await tx.CommitAsync();
            return ServiceResult<string?>.Ok(user.Bio);
        }));

        Assert.Equal(2, attempts);
        Assert.Equal("changed", result!.Value);

        // ログから、競合した処理と行、何回目か、やり直すかどうかが分かる
        var line = Assert.Single(logs);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains(nameof(行の版が違ったら_行を読み直してやり直す), line.Message);
        Assert.Contains("1 回目", line.Message);
        Assert.Contains("やり直す", line.Message);
        Assert.Contains(id.ToString(), line.Message);
    }

    [Fact]
    public async Task 競合し続けたら_10回でやめて_競合の例外を投げる()
    {
        await WithRetry(TimeProvider.System, async (_, retry) =>
        {
            var attempts = 0;
            var logs = await core.Logs.During(() =>
                Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => retry.RunAsync<int>(() =>
                {
                    attempts++;
                    throw Conflict();
                })));

            Assert.Equal(10, attempts);
            Assert.Equal(10, logs.Count);
            Assert.All(logs, l => Assert.Equal(LogLevel.Warning, l.Level));
            Assert.Contains("やめる", logs[^1].Message);
        });
    }

    [Fact]
    public async Task 始めてから5秒たって競合したら_やり直さない()
    {
        var time = new ManualTime();
        await WithRetry(time, async (_, retry) =>
        {
            // 1 回に 3 秒かかるので、2 回目が終わると 6 秒たっている
            var attempts = 0;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => retry.RunAsync<int>(() =>
            {
                attempts++;
                time.Advance(TimeSpan.FromSeconds(3));
                throw Conflict();
            }));

            Assert.Equal(2, attempts);
        });
    }

    [Fact]
    public async Task 始めてから5秒を過ぎても_成功すれば成功を返す()
    {
        var time = new ManualTime();
        await WithRetry(time, async (_, retry) =>
        {
            var attempts = 0;
            var result = await retry.RunAsync(() =>
            {
                attempts++;
                time.Advance(TimeSpan.FromSeconds(4));
                if (attempts == 1) throw Conflict();

                return Task.FromResult(ServiceResult<int>.Ok(attempts));
            });

            Assert.Equal(2, result.Value);
        });
    }

    [Fact]
    public async Task 検証を通らない結果は_やり直さずに返す()
    {
        await WithRetry(TimeProvider.System, async (_, retry) =>
        {
            var attempts = 0;
            var result = await retry.RunAsync(() =>
            {
                attempts++;
                return Task.FromResult(ServiceResult<int>.Failed(new ServiceError("test", "Test.")));
            });

            Assert.Equal("test", Assert.Single(result.Errors).Code);
            Assert.Equal(1, attempts);
        });
    }

    [Fact]
    public async Task やり直した先でロックの失敗が起きたら_そこでやめる()
    {
        await WithRetry(TimeProvider.System, async (_, retry) =>
        {
            var attempts = 0;
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => retry.RunAsync<int>(() =>
            {
                attempts++;
                throw attempts == 1 ? Conflict() : LockFailure();
            }));

            Assert.True(LockFailures.IsLockFailure(error));
            Assert.Equal(2, attempts);
        });
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 1)]
    public async Task TryRunAsyncは_やめたときとロックの失敗のときに_ログに残してnullを返す(bool lockFailure, int expectedAttempts)
    {
        await WithRetry(TimeProvider.System, async (db, retry) =>
        {
            var attempts = 0;
            var error = lockFailure ? LockFailure() : Conflict();
            ServiceResult<int>? result = null;
            var logs = await core.Logs.During(async () => result = await retry.TryRunAsync<int>(() =>
            {
                attempts++;
                db.Users.Add(new User
                {
                    UserName = "unsaved",
                    NormalizedUserName = "unsaved",
                    Email = "unsaved@example.com",
                    NormalizedEmail = "unsaved@example.com",
                    PasswordHash = "unused",
                });

                throw error;
            }));

            Assert.Null(result);
            Assert.Equal(expectedAttempts, attempts);

            // エラーのログに、例外が付く
            var line = Assert.Single(logs, l => l.Level == LogLevel.Error);
            Assert.Same(error, line.Exception);

            // 保存できなかった変更が、FrostDbContext に残っていない
            Assert.Empty(db.ChangeTracker.Entries());
        });
    }

    [Fact]
    public async Task ほかの例外は_やり直さずにそのまま投げる()
    {
        await WithRetry(TimeProvider.System, async (_, retry) =>
        {
            var attempts = 0;
            Task<ServiceResult<int>> Fail()
            {
                attempts++;
                throw new TimeoutException("テスト");
            }

            await Assert.ThrowsAsync<TimeoutException>(() => retry.RunAsync(Fail));
            await Assert.ThrowsAsync<TimeoutException>(() => retry.TryRunAsync(Fail));
            Assert.Equal(2, attempts);
        });
    }

    [Fact]
    public async Task 二重に囲むか_トランザクションの中から呼ぶと_例外になる()
    {
        await WithRetry(TimeProvider.System, async (db, retry) =>
        {
            static Task<ServiceResult<int>> Succeed()
            {
                return Task.FromResult(ServiceResult<int>.Ok(1));
            }

            await Assert.ThrowsAsync<InvalidOperationException>(() => retry.RunAsync(() => retry.RunAsync(Succeed)));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                retry.TryRunAsync(async () => (await retry.TryRunAsync(Succeed))!));

            await using (await db.Database.BeginTransactionAsync())
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => retry.RunAsync(Succeed));
            }

            // 前の処理が終わった後なら、くり返し使える
            Assert.True((await retry.RunAsync(Succeed)).Succeeded);
            Assert.True((await retry.RunAsync(Succeed)).Succeeded);
        });
    }

    /// <summary>時刻を差し替えた ConflictRetry を作り、operation に渡す。</summary>
    private Task WithRetry(TimeProvider time, Func<FrostDbContext, ConflictRetry, Task> operation)
    {
        var logger = core.Services.GetRequiredService<ILogger<ConflictRetry>>();
        return core.Run<FrostDbContext>(db => operation(db, new ConflictRetry(db, time, logger)));
    }

    private Task ChangeBio(Guid id, string bio)
    {
        return core.Run<FrostDbContext>(db => db.Users.Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Bio, bio)));
    }

    private static DbUpdateException Conflict()
    {
        return new DbUpdateConcurrencyException("テストのための競合。");
    }

    private static DbUpdateException LockFailure()
    {
        return new DbUpdateException("テストのためのロックの失敗。",
            new PostgresException("テスト", "ERROR", "ERROR", PostgresErrorCodes.LockNotAvailable));
    }

    /// <summary>Advance を呼んだ分だけ進む時計。</summary>
    private sealed class ManualTime : TimeProvider
    {
        private long ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            return ticks;
        }

        public void Advance(TimeSpan by)
        {
            ticks += by.Ticks;
        }
    }
}
