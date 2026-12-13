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
