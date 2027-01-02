using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Frost.Core.Tests.Database;

/// <summary>
/// 検証で読んだ行をロックし、版を比べる処理（RowLocks）を確かめる。
/// 設計は data-consistency.md にある。
/// </summary>
[Collection(CoreCollection.Name)]
public class RowLocksTests(CoreFixture core)
{
    [Fact]
    public async Task 読んだときから変わっていなければ_ロックする()
    {
        var id = await core.AddUserAsync();

        // ほかの接続は、行をロックする前に開いておく
        // ・ロックした後に開くと、開くのに数秒かかる環境では、待っているあいだに、ロックしている側が IdleInTransactionTimeout で切られる
        await using var adding = await OtherTransaction.BeginAsync(CoreFixture.DatabaseName);
        await using var locking = await OtherTransaction.BeginAsync(CoreFixture.DatabaseName);

        await core.Run<FrostDbContext>(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == id);
            await using var tx = await db.Database.BeginTransactionAsync();
            await RowLocks.LockUserAsync(db, user, CancellationToken.None);

            // ロックしているあいだも、ほかの接続は、users を参照する行を待たずに足せる
            await adding.ExecuteAsync("SET LOCAL lock_timeout = '1s'");
            await adding.ExecuteAsync("INSERT INTO login_lockouts (user_id, failed_count) VALUES ($1, 0)", id);

            // ほかの接続は、同じ行をロックできない
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                locking.ExecuteAsync("SELECT 1 FROM users WHERE id = $1 FOR NO KEY UPDATE NOWAIT", id));

            Assert.Equal(PostgresErrorCodes.LockNotAvailable, error.SqlState);
        });
    }

    [Fact]
    public async Task 読んだ後にほかの要求が行を書き換えていたら_競合の例外になる()
    {
        var id = await core.AddUserAsync();

        await AssertConflict(id, db => db.Users.Where(u => u.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Bio, "changed")));
    }

    [Fact]
    public async Task 読んだ後にほかの要求が行を消していたら_競合の例外になる()
    {
        var id = await core.AddUserAsync();

        await AssertConflict(id, db => db.Users.Where(u => u.Id == id).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task トランザクションの外で呼ぶか_追跡していない行を渡すと_競合とは別の例外になる()
    {
        var id = await core.AddUserAsync();

        await core.Run<FrostDbContext>(async db =>
        {
            var tracked = await db.Users.SingleAsync(u => u.Id == id);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                RowLocks.LockUserAsync(db, tracked, CancellationToken.None));
        });

        await core.Run<FrostDbContext>(async db =>
        {
            var untracked = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
            await using var tx = await db.Database.BeginTransactionAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                RowLocks.LockUserAsync(db, untracked, CancellationToken.None));
        });
    }

    /// <summary>行を読んだ後に、ほかの要求の代わりに change を行い、ロックすると競合の例外になることを確かめる。</summary>
    private async Task AssertConflict(Guid id, Func<FrostDbContext, Task> change)
    {
        await core.Run<FrostDbContext>(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == id);
            await core.Run(change);

            await using var tx = await db.Database.BeginTransactionAsync();
            var error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                RowLocks.LockUserAsync(db, user, CancellationToken.None));

            // メッセージから、どのテーブルのどの行かが分かる
            Assert.Contains("users", error.Message);
            Assert.Contains(id.ToString(), error.Message);
        });
    }
}
