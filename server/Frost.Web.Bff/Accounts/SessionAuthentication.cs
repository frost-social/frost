using System.Security.Claims;
using System.Text.Encodings.Web;
using Frost.Core.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Frost.Web.Bff.Accounts;

/// <summary>
/// Cookie（frost_session）のトークンで、ログイン中のユーザーを確かめる。
/// セッションそのものは Frost.Core の SessionService が扱い、ここでは Cookie を読むことだけをする。
/// ASP.NET Core の認証の部品として組み込むので、RequireAuthorization がそのまま使える。
/// </summary>
public class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    SessionService sessions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "FrostSession";

    /// <summary>セッションの id を入れる claim の名前。</summary>
    public const string SessionIdClaim = "sid";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = Request.Cookies[SessionCookie.Name];
        if (string.IsNullOrEmpty(token))
            return AuthenticateResult.NoResult();

        var session = await sessions.FindAsync(token, Context.RequestAborted);
        if (session is null)
            return AuthenticateResult.NoResult();

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, session.UserId.ToString()),
                new Claim(SessionIdClaim, session.Id.ToString()),
            ],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}

/// <summary>
/// セッションのトークンを web に渡す Cookie。決まりは agent/docs/account.md の「安全のための決まり」にある。
/// </summary>
public static class SessionCookie
{
    public const string Name = "frost_session";

    public static void Append(HttpContext context, string token, bool persistent)
    {
        context.Response.Cookies.Append(Name, token, Options(context, persistent ? SessionService.Lifetime : null));
    }

    public static void Delete(HttpContext context)
    {
        context.Response.Cookies.Delete(Name, Options(context, null));
    }

    private static CookieOptions Options(HttpContext context, TimeSpan? maxAge)
    {
        var development = context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment();
        return new CookieOptions
        {
            HttpOnly = true,
            // ほかのサイトから送られた要求には Cookie を付けない。CSRF を防ぐため
            SameSite = SameSiteMode.Strict,
            // 本番では HTTPS のときだけ送る。開発中は http でも動かせるよう、要求に合わせる
            Secure = !development || context.Request.IsHttps,
            Path = "/",
            // 期限がなければ、ブラウザを閉じると消える
            MaxAge = maxAge,
        };
    }
}
