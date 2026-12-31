using Frost.Core.Accounts;

namespace Frost.Web.Bff.Accounts;

/// <summary>
/// セッションのトークンを web に渡す Cookie。
/// 設計は login.md にある。
/// </summary>
public static class SessionCookie
{
    public const string Name = "frost_session";

    public static void Append(HttpContext context, string token, bool persistent)
    {
        context.Response.Cookies.Append(Name, token, Options(context, persistent ? SessionLogic.Lifetime : null));
    }

    public static void Delete(HttpContext context)
    {
        // Append と同じ Path などを付けて消す
        // ・Path が違うと、ブラウザが別の Cookie とみなして消さない
        context.Response.Cookies.Delete(Name, Options(context, null));
    }

    private static CookieOptions Options(HttpContext context, TimeSpan? maxAge)
    {
        var development = context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment();
        return new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,

            // 開発環境では、要求が HTTPS のときだけ Secure にする
            // ・いつも Secure にすると、http で動かしたときに、ブラウザによっては Cookie が使えない
            Secure = !development || context.Request.IsHttps,

            Path = "/",

            // 期限がなければ、ブラウザを閉じると消える
            MaxAge = maxAge,
        };
    }
}
