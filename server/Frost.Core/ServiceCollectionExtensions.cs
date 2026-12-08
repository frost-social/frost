using Frost.Core.Accounts;
using Frost.Core.Data;
using Frost.Core.Mail;
using Frost.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Frost.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Core の部品を登録する。ログイン状態の持ち方（Cookie など）は入口ごとに違うので、
    /// 返した <see cref="IdentityBuilder"/> に入口の側で足す。
    /// 確認のメールのトークンを作る部品（AddDefaultTokenProviders）は ASP.NET Core に含まれるため、
    /// これも入口の側で足す。
    /// </summary>
    public static IdentityBuilder AddFrostCore(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Frost")
            ?? throw new InvalidOperationException(
                "接続文字列 ConnectionStrings:Frost がありません。agent/docs/development.md を見てください。");

        services.AddDbContext<FrostDbContext>(o => FrostDbContext.Configure(o, connectionString));

        services.Configure<FrostOptions>(configuration.GetSection(FrostOptions.Section));
        services.Configure<SmtpOptions>(configuration.GetSection(SmtpOptions.Section));
        services.AddTransient<IEmailSender, SmtpEmailSender>();
        services.AddScoped<AccountService>();

        return services
            .AddIdentityCore<User>(AccountRules.Configure)
            .AddErrorDescriber<FrostIdentityErrorDescriber>()
            .AddUserValidator<UserNameLengthValidator>()
            .AddPasswordValidator<PasswordLengthValidator>()
            .AddEntityFrameworkStores<FrostDbContext>();
    }
}
