using Frost.Core.Database;
using Frost.Core.Mail;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Frost.Web.Bff.Tests.Testing;

/// <summary>
/// テストの中で Frost.Web.Bff を動かす。開発中の設定で動かし、次の 2 つだけを差し替える。
/// - データベース: テスト専用のデータベース（TestDatabase）。テストを始めるたびに作り直す
/// - メールの送信: 送らずにためておく（CapturingEmailSender）
/// </summary>
public class FrostAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public CapturingEmailSender Emails { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
        {
            // アプリが登録したデータベースの設定を外し、テスト専用のデータベースにつなぎ直す
            services.RemoveAll<DbContextOptions<FrostDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<FrostDbContext>>();
            services.AddDbContext<FrostDbContext>(o => FrostDbContext.Configure(o, TestDatabase.ConnectionString));

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FrostDbContext>();
        try
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            throw new InvalidOperationException(
                "テスト用のデータベースを用意できません。PostgreSQL を起動してください（agent/docs/development.md の「起動」）。", e);
        }
    }

    Task IAsyncLifetime.DisposeAsync()
    {
        return Task.CompletedTask;
    }
}
