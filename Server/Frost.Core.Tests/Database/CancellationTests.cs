using System.Diagnostics;
using Frost.Core.Database;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Tests.Database;

/// <summary>
/// CancellationToken を取り消すと、PostgreSQL で動いている命令も止まるかを、命令の種類ごとに確かめる。
/// 命令が動いている状態は、ほかの接続のロックを待たせて作る。
/// ロックを待つ上限（FrostDbContext.LockTimeout の 5 秒）で止まったのではないことを、かかった時間と例外の種類で見分ける。
/// </summary>
[Collection(CoreCollection.Name)]
public class CancellationTests(CoreFixture core)
{
    [Fact]
    public async Task 検索を取り消せる()
    {
        await AssertStopsWaiting("LOCK TABLE users IN ACCESS EXCLUSIVE MODE", (db, _, ct) =>
            db.Users.AnyAsync(ct));
    }

    [Fact]
    public async Task まとめて書き換える更新を取り消せる()
    {
        await AssertStopsWaiting("LOCK TABLE users IN SHARE MODE", (db, userId, ct) =>
            db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Bio, "changed"), ct));
    }

    [Fact]
    public async Task まとめて消す削除を取り消せる()
    {
        await AssertStopsWaiting("LOCK TABLE users IN SHARE MODE", (db, userId, ct) =>
            db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(ct));
    }

    [Fact]
    public async Task エンティティの保存を取り消せる()
    {
        await AssertStopsWaiting("LOCK TABLE users IN SHARE MODE", async (db, userId, ct) =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
            user.Bio = "changed";
            await db.SaveChangesAsync(ct);
        });
    }

    [Fact]
    public async Task 行のロックを取り消せる()
    {
        await AssertStopsWaiting("LOCK TABLE users IN EXCLUSIVE MODE", async (db, userId, ct) =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == userId, ct);
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await RowLocks.LockUserAsync(db, user, ct);
        });
    }

    [Fact]
    public async Task 計算に時間のかかる命令を取り消せる()
    {
        using var source = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var watch = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => core.Run<FrostDbContext>(db =>
            db.Database.ExecuteSqlAsync($"SELECT pg_sleep(10)", source.Token)));

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task はじめから取り消されていれば_命令を実行しない()
    {
        var userId = await core.AddUserAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => core.Run<FrostDbContext>(db =>
            db.Users.Where(u => u.Id == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Bio, "changed"), new CancellationToken(canceled: true))));

        Assert.Null(await core.Run<FrostDbContext, string?>(db =>
            db.Users.Where(u => u.Id == userId).Select(u => u.Bio).SingleAsync()));
    }

    /// <summary>
    /// ほかの接続が lockTable でロックしているあいだに operation を始め、待ち始めたら取り消す。
    /// すぐに止まること、PostgreSQL の側でも待っている命令がなくなること、行が変わらないこと、同じ FrostDbContext をその後も使えることを確かめる。
    /// </summary>
    private async Task AssertStopsWaiting(string lockTable, Func<FrostDbContext, Guid, CancellationToken, Task> operation)
    {
        var userId = await core.AddUserAsync();
        await core.Run<FrostDbContext>(async db =>
        {
            using var source = new CancellationTokenSource();
            await using (var other = await OtherTransaction.BeginAsync(CoreFixture.DatabaseName))
            {
                await other.ExecuteAsync(lockTable);
                var running = operation(db, userId, source.Token);
                await other.WaitUntilBlockingAsync();

                var watch = Stopwatch.StartNew();
                await source.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);

                Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(2));
                await other.WaitUntilNotBlockingAsync();
            }

            var saved = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
            Assert.Null(saved.Bio);
        });
    }
}
