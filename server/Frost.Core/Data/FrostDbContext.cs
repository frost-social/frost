using Frost.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Data;

/// <summary>
/// 表の定義の置き場所（agent/docs/policy.md の「データベースの扱い」を見る）:
/// 列はエンティティのクラスに属性で、インデックスは Indexes.cs に、
/// 属性で書けないそのほかの設定は表ごとの設定ファイル（IEntityTypeConfiguration）に書く。
/// </summary>
public class FrostDbContext(DbContextOptions<FrostDbContext> options)
    : IdentityDbContext<User, IdentityRole<Guid>, Guid>(options)
{
    /// <summary>
    /// 接続の設定。アプリとテスト（schema.sql の書き出し）で同じ設定を使うため、ここにまとめる。
    /// </summary>
    public static void Configure(DbContextOptionsBuilder options, string connectionString) => options
        .UseNpgsql(connectionString)
        .UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        IdentityTables.Configure(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(FrostDbContext).Assembly);
        Indexes.Configure(builder);
        ForeignKeys.Configure(builder);
    }
}
