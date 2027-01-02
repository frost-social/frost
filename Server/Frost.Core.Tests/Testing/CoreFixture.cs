using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Frost.Core.Tests.Testing;

/// <summary>
/// データベースを使うテストのクラスには [Collection(CoreCollection.Name)] を付け、1 つの CoreFixture を共に使う。
/// クラスごとに作ると、同じデータベースを同時に作り直してしまうため。
/// </summary>
[CollectionDefinition(Name)]
public class CoreCollection : ICollectionFixture<CoreFixture>
{
    public const string Name = "Core";
}

/// <summary>
/// Frost.Core のサービスを、入口を通さずに呼ぶためのクラス。アプリと同じく AddFrostCore で組み立て、次の 2 つだけを差し替える。
/// - データベース: テスト専用のデータベース。テストを始めるたびに作り直す
/// - メールの送信: 送らずにためておく（CapturingEmailSender）
/// 1 つの要求と同じく、1 回の操作ごとに DI のスコープを作り、その中のサービスを使う。
/// </summary>
public class CoreFixture : IAsyncLifetime
{
    public const string DatabaseName = "frost_test_core";

    public CapturingEmailSender Emails { get; } = new();

    /// <summary>データベースへの命令を、わざと失敗させたり、命令の前にほかの操作を割り込ませたりする。</summary>
    public CommandHooks Commands { get; } = new();

    /// <summary>決めた時点で、CancellationToken を取り消す。</summary>
    public CancellationHooks Cancellation { get; } = new();

    /// <summary>Frost.Core が出した、警告とエラーのログ。</summary>
    public CapturingLogs Logs { get; } = new();

    public ServiceProvider Services { get; }

    public CoreFixture()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Frost"] = TestDatabase.ConnectionString(DatabaseName),
                ["Frost:WebBaseUrl"] = "http://localhost:5173",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(Logs));
        services.AddFrostCore(configuration);

        services.ConfigureDbContext<FrostDbContext>(o => o.AddInterceptors(Commands, Cancellation));
        services.RemoveAll<IEmailSender>();
        services.AddSingleton<IEmailSender>(Emails);

        Services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    /// <summary>1 つの要求の代わりに、新しい Scope を作り、その中の T で操作する。</summary>
    public async Task<TResult> Run<T, TResult>(Func<T, Task<TResult>> operation) where T : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        return await operation(scope.ServiceProvider.GetRequiredService<T>());
    }

    /// <summary>1 つの要求の代わりに、新しい Scope を作り、その中の T で操作する。</summary>
    public async Task Run<T>(Func<T, Task> operation) where T : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        await operation(scope.ServiceProvider.GetRequiredService<T>());
    }

    /// <summary>ユーザーを、login_lockouts の行を付けずに 1 人保存し、id を返す。ログインはできない。</summary>
    public Task<Guid> AddUserAsync()
    {
        return Run<FrostDbContext, Guid>(async db =>
        {
            var name = $"t_{Guid.NewGuid().ToString("N")[..12]}";
            var user = new User
            {
                UserName = name,
                NormalizedUserName = name,
                Email = $"{name}@example.com",
                NormalizedEmail = $"{name}@example.com",
                PasswordHash = "unused",
                CreatedAt = DateTimeOffset.UtcNow,
            };

            db.Users.Add(user);
            await db.SaveChangesAsync();
            return user.Id;
        });
    }

    public async Task InitializeAsync()
    {
        await Run<FrostDbContext>(TestDatabase.RecreateAsync);
    }

    public async Task DisposeAsync()
    {
        await Services.DisposeAsync();
    }
}
