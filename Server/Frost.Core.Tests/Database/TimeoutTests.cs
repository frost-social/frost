using System.Diagnostics;
using Frost.Core.Database;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Frost.Core.Tests.Database;

/// <summary>
/// データベースを待つ時間の上限（FrostDbContext.Configure）が、アプリと同じ設定で効くかを確かめる。
/// 実際に時間切れになるまで待つので、2 つのテストで 10 秒ほどかかる。
/// </summary>
[Collection(CoreCollection.Name)]
public class TimeoutTests(CoreFixture core)
{
    [Fact]
    public async Task ほかの接続がロックした行は_5秒ほど待ってエラーになる()
    {
        var userName = await NewUser();

        // ほかの要求が、行をロックしたまま、トランザクションを確定しない状態を作る
        await using var other = new NpgsqlConnection(TestDatabase.ConnectionString(CoreFixture.DatabaseName));
        await other.OpenAsync();
        await using var otherTx = await other.BeginTransactionAsync();
        await using (var lockCommand = new NpgsqlCommand("SELECT 1 FROM users WHERE user_name = $1 FOR UPDATE", other, otherTx))
        {
            lockCommand.Parameters.AddWithValue(userName);
            await lockCommand.ExecuteNonQueryAsync();
        }

        var watch = Stopwatch.StartNew();
        var error = await Assert.ThrowsAnyAsync<Exception>(() => core.Run<FrostDbContext>(db =>
            db.Users.Where(u => u.UserName == userName)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Bio, "changed"))));

        // 例外の中までたどり、PostgresException を探す
        // ・EF Core が別の例外で包むことがある
        var postgres = error;
        while (postgres is not null and not PostgresException)
        {
            postgres = postgres.InnerException;
        }

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, (postgres as PostgresException)?.SqlState);
        Assert.True(LockFailures.IsLockFailure(error));
        Assert.InRange(watch.Elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task トランザクションの途中で3秒ほど何も送らなければ_接続が切られる()
    {
        // 上限を付けない開発環境の設定と並べて、同じだけ待つ
        // ・切られるのが上限のためだと分かるようにする
        var limited = WaitInTransaction(idleInTransactionTimeout: true);
        var unlimited = WaitInTransaction(idleInTransactionTimeout: false);

        await Assert.ThrowsAnyAsync<NpgsqlException>(() => limited);
        await unlimited;
    }

    /// <summary>トランザクションを始め、上限より長く何も送らずに待ってから、次の命令を送る。</summary>
    private static async Task WaitInTransaction(bool idleInTransactionTimeout)
    {
        var options = new DbContextOptionsBuilder<FrostDbContext>();
        FrostDbContext.Configure(options, TestDatabase.ConnectionString(CoreFixture.DatabaseName), idleInTransactionTimeout);
        await using var db = new FrostDbContext(options.Options);

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT 1");
        await Task.Delay(FrostDbContext.IdleInTransactionTimeout + TimeSpan.FromSeconds(2));
        await db.Database.ExecuteSqlAsync($"SELECT 1");
    }

    private Task<string> NewUser()
    {
        return core.Run<FrostDbContext, string>(async db =>
        {
            var id = Guid.NewGuid().ToString("N")[..12];
            db.Users.Add(new Core.Database.Entities.User
            {
                UserName = $"t_{id}",
                NormalizedUserName = $"t_{id}",
                Email = $"t_{id}@example.com",
                NormalizedEmail = $"t_{id}@example.com",
                PasswordHash = "unused",
                CreatedAt = DateTimeOffset.UtcNow,
            });

            await db.SaveChangesAsync();
            return $"t_{id}";
        });
    }
}
