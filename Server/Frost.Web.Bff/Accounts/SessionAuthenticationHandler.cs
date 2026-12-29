using System.Security.Claims;
using System.Text.Encodings.Web;
using Frost.Core.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Frost.Web.Bff.Accounts;

/// <summary>
/// Cookie（frost_session）のトークンで、ログイン中のユーザーを確かめる。
/// セッションそのものは Frost.Core の SessionAuthenticator が扱い、ここでは Cookie を読み、期限が延びたら渡し直すことだけをする。
/// ASP.NET Core の認証ハンドラー（AuthenticationHandler）として組み込むので、RequireAuthorization がそのまま使える。
/// 設計は login.md にある。
/// </summary>
public class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    SessionAuthenticator sessions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "FrostSession";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = Request.Cookies[SessionCookie.Name];
        if (string.IsNullOrEmpty(token))
        {
            return AuthenticateResult.NoResult();
        }

        var (session, extended) = await sessions.AuthenticateAsync(token, Context.RequestAborted);
        if (session is null) return AuthenticateResult.NoResult();

        // セッションの期限に合わせて、Cookie の期限も延ばす。トークンは変えない
        // ・渡し直さないと、毎日使っていても、Cookie がログインから 30 日で消える
        if (extended && session.Persistent)
        {
            SessionCookie.Append(Context, token, persistent: true);
        }

        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, session.UserId.ToString())],
            SchemeName);

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
