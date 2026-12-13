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
    /// Core の部品を登録する。ログイン状態を要求から読み取る部分（Cookie など）は入口ごとに違うので、入口の側に書く。
    /// </summary>
    public static IServiceCollection AddFrostCore(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Frost")
            ?? throw new InvalidOperationException(
                "接続文字列 ConnectionStrings:Frost がありません。agent/docs/development.md を見てください。");

        services.AddDbContext<FrostDbContext>(o => FrostDbContext.Configure(o, connectionString));

        services.Configure<FrostOptions>(configuration.GetSection(FrostOptions.Section));
        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.Section));
        services.AddTransient<IEmailSender, SmtpEmailSender>();

        // 今の時刻。テストで差し替えられるよう、DateTimeOffset.UtcNow を直接は使わない
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AccountService>();
        services.AddScoped<SessionService>();

        return services;
    }
}
