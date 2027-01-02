using Frost.Core.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Frost.Core.Database;

/// <summary>
/// テーブルスキーマの置き場所:
/// 列はエンティティのクラスに属性で、インデックスは Indexes.cs に、
/// 属性で書けないそのほかの設定はテーブルごとの設定ファイル（IEntityTypeConfiguration）に書く。
/// テーブルの名前は、ここにあるプロパティの名前を snake_case にしたものになる（Users は users）。
/// </summary>
public class FrostDbContext(DbContextOptions<FrostDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<EmailConfirmation> EmailConfirmations => Set<EmailConfirmation>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<LoginLockout> LoginLockouts => Set<LoginLockout>();

    /// <summary>
    /// ロックが外れるのを待つ時間の上限。待つたびに 0 から数える。上限を過ぎると、待っている側の命令がエラーになる。
    /// 行をロックしている時間は、ふだん 10 ミリ秒もない。上限まで待っても外れなければ、異常とみなせる。
    /// PostgreSQL は、デッドロックを約 1 秒で見つける。上限をそれより短くすると、デッドロックを見つける前に時間切れになる。
    /// </summary>
    public static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// トランザクションの途中で、次の命令が来ないまま待つ時間の上限。過ぎたら、PostgreSQL が接続を切る。
    /// 行のロックを持ったまま次の命令を送らない処理を先に打ち切り、待っている側の更新を通すため、LockTimeout より短くする。
    /// </summary>
    public static readonly TimeSpan IdleInTransactionTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// 接続の設定。アプリとテストで同じ設定を使うため、ここにまとめる。
    /// idleInTransactionTimeout を false にするのは、開発環境だけ。デバッガーで止めているあいだに、接続が切れないようにするため。
    /// </summary>
    public static void Configure(DbContextOptionsBuilder options, string connectionString, bool idleInTransactionTimeout = true)
    {
        // 待つ時間の上限は、接続を始めるときに PostgreSQL へ渡す（-c 設定名=値）
        var cs = new NpgsqlConnectionStringBuilder(connectionString);
        var settings = $"-c lock_timeout={LockTimeout.TotalMilliseconds}";
        if (idleInTransactionTimeout)
        {
            settings += $" -c idle_in_transaction_session_timeout={IdleInTransactionTimeout.TotalMilliseconds}";
        }

        cs.Options = string.IsNullOrEmpty(cs.Options) ? settings : $"{cs.Options} {settings}";

        options
            .UseNpgsql(cs.ConnectionString)
            .UseSnakeCaseNamingConvention();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.ApplyConfigurationsFromAssembly(typeof(FrostDbContext).Assembly);

        // Indexes、ForeignKeys、RowVersions は、テーブルごとの設定（ApplyConfigurationsFromAssembly）の後に呼ぶ
        // ・先に呼ぶと、テーブルごとの設定で上書きできてしまう
        Indexes.Configure(builder);
        ForeignKeys.Configure(builder);
        RowVersions.Configure(builder);
    }
}
