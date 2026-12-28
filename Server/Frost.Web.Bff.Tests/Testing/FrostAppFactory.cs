using Frost.Core.Database;
using Frost.Core.Mail;
using Frost.Core.Tests.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frost.Web.Bff.Tests.Testing;

/// <summary>
/// テストのクラスには [Collection(BffCollection.Name)] を付け、1 つの FrostAppFactory を共に使う。
/// クラスごとに作ると、同じデータベースを同時に作り直してしまうため。
/// </summary>
[CollectionDefinition(Name)]
public class BffCollection : ICollectionFixture<FrostAppFactory>
{
    public const string Name = "Bff";
}

/// <summary>
/// テストの中で Frost.Web.Bff を動かす。Development の設定で動かし、次の 2 つだけを差し替える。
/// - データベース: テスト専用のデータベース（TestDatabase）。テストを始めるたびに作り直す
/// - メールの送信: 送らずにためておく（CapturingEmailSender）
/// </summary>
public class FrostAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string DatabaseName = "frost_test_bff";

    public CapturingEmailSender Emails { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
        {
            // アプリが登録したデータベースの設定を外し、テスト専用のデータベースにつなぎ直す
            services.RemoveAll<DbContextOptions<FrostDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<FrostDbContext>>();
            services.AddDbContext<FrostDbContext>(o => FrostDbContext.Configure(o, TestDatabase.ConnectionString(DatabaseName)));

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        await TestDatabase.RecreateAsync(scope.ServiceProvider.GetRequiredService<FrostDbContext>());
    }

    Task IAsyncLifetime.DisposeAsync()
    {
        return Task.CompletedTask;
    }
}
