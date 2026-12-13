using Frost.Core.Accounts;
using Frost.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Data;

/// <summary>
/// テーブルの定義の置き場所（agent/docs/policy.md の「データベースの扱い」を見る）:
/// 列はエンティティのクラスに属性で、インデックスは Indexes.cs に、
/// 属性で書けないそのほかの設定はテーブルごとの設定ファイル（IEntityTypeConfiguration）に書く。
/// テーブルの名前は、ここにあるプロパティの名前を snake_case にしたものになる（Users は users）。
/// </summary>
public class FrostDbContext(DbContextOptions<FrostDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<EmailConfirmation> EmailConfirmations => Set<EmailConfirmation>();
    public DbSet<Session> Sessions => Set<Session>();

    /// <summary>
    /// 接続の設定。アプリとテスト（schema.sql の書き出し）で同じ設定を使うため、ここにまとめる。
    /// </summary>
    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        options
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.ApplyConfigurationsFromAssembly(typeof(FrostDbContext).Assembly);
        Indexes.Configure(builder);
        ForeignKeys.Configure(builder);
    }
}
