using Frost.Core.Database;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Frost.Core.Tests.Database;

/// <summary>
/// 今あるデータを写すマイグレーション（SplitLoginLockouts）を確かめる。1 つ前のマイグレーションまで適用したデータベースにデータを入れ、そこに適用する。
/// ほかのテストとは別のデータベース（frost_test_core_migration）を使う。同じものを使うと、ほかのテストの途中で、テーブルの定義が古いものに戻ってしまう。
/// </summary>
public class MigrationTests
{
    private const string DatabaseName = "frost_test_core_migration";

    [Fact]
    public async Task ログインの失敗の回数とロックの時刻を_login_lockouts_に写し_戻すときは_users_に写し戻す()
    {
        var options = new DbContextOptionsBuilder<FrostDbContext>();
        FrostDbContext.Configure(options, TestDatabase.ConnectionString(DatabaseName));
        await using var db = new FrostDbContext(options.Options);
        var migrator = db.GetService<IMigrator>();

        await db.Database.EnsureDeletedAsync();
        await migrator.MigrateAsync("AddSessionPersistent");

        var lockedUntil = new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO users (id, user_name, normalized_user_name, email, normalized_email, email_confirmed,
                password_hash, failed_login_count, lockout_end, created_at)
            VALUES ('00000000-0000-0000-0000-000000000001', 'locked', 'locked', 'locked@example.com', 'locked@example.com',
                    true, 'unused', 0, {lockedUntil}, now()),
                   ('00000000-0000-0000-0000-000000000002', 'counted', 'counted', 'counted@example.com', 'counted@example.com',
                    true, 'unused', 3, NULL, now())
            """);

        await migrator.MigrateAsync("SplitLoginLockouts");

        var lockouts = await db.LoginLockouts.AsNoTracking().OrderBy(f => f.UserId).ToListAsync();
        Assert.Equal(2, lockouts.Count);
        Assert.Equal((0, lockedUntil), (lockouts[0].FailedCount, lockouts[0].LockoutEnd!.Value));
        Assert.Equal((3, (DateTimeOffset?)null), (lockouts[1].FailedCount, lockouts[1].LockoutEnd));

        await migrator.MigrateAsync("AddSessionPersistent");

        var counts = await db.Database
            .SqlQuery<int>($"SELECT failed_login_count AS \"Value\" FROM users ORDER BY id")
            .ToListAsync();

        Assert.Equal([0, 3], counts);

        await db.Database.EnsureDeletedAsync();
    }
}
