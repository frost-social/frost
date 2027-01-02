using Frost.Core.Accounts;
using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Frost.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Frost.Core のサービス、共通の仕組み、ロジック、設定、メールの送信を登録する。ログイン状態を要求から読み取る部分（Cookie など）は入口ごとに違うので、入口の側に書く。
    /// </summary>
    public static IServiceCollection AddFrostCore(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Frost")
            ?? throw new InvalidOperationException(
                "接続文字列 ConnectionStrings:Frost がありません。docs/running.md を見てください。");

        var frost = configuration.GetSection(FrostOptions.Section).Get<FrostOptions>() ?? new FrostOptions();
        services.AddDbContext<FrostDbContext>(o =>
            FrostDbContext.Configure(o, connectionString, idleInTransactionTimeout: !frost.DisableIdleInTransactionTimeout));

        services.Configure<FrostOptions>(configuration.GetSection(FrostOptions.Section));
        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.Section));
        services.AddTransient<IEmailSender, SmtpEmailSender>();

        // 今の時刻は TimeProvider から読み、DateTimeOffset.UtcNow は直接使わない
        // ・テストで時刻を差し替えられるようにする
        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<DatabaseWarmup>();
        services.AddScoped<ConflictRetry>();
        services.AddScoped<AccountService>();
        services.AddScoped<SessionAuthenticator>();
        services.AddScoped<AccountLogic>();
        services.AddScoped<SessionLogic>();

        return services;
    }
}
