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
        context.Response.Cookies.Delete(Name, Options(context, null));
    }

    private static CookieOptions Options(HttpContext context, TimeSpan? maxAge)
    {
        var development = context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment();
        return new CookieOptions
        {
            HttpOnly = true,
            // ほかのサイトから送られた要求には Cookie を付けない
            // ・CSRF を防ぐ
            SameSite = SameSiteMode.Strict,
            // 本番では HTTPS のときだけ送る。開発中は要求に合わせる
            // ・開発中は http でも動かせるようにする
            Secure = !development || context.Request.IsHttps,
            Path = "/",
            // 期限がなければ、ブラウザを閉じると消える
            MaxAge = maxAge,
        };
    }
}
