using System.Security.Claims;
using Frost.Core.Accounts;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frost.Web.Bff.Accounts;

public record RegisterRequest(string? UserName, string? Email, string? Password);
public record ConfirmEmailRequest(Guid UserId, string? Token);
public record ResendConfirmationRequest(string? Email);
public record LoginRequest(string? UserNameOrEmail, string? Password, bool RememberMe);
public record MeResponse(Guid Id, string UserName, string? DisplayName, string? Bio);

/// <summary>
/// アカウントの入口。処理の中身は Frost.Core の AccountService にある。
/// API の一覧は agent/docs/account.md にある。
/// </summary>
public static class AccountEndpoints
{
    public static void MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/web/account").WithTags("Account");

        group.MapPost("/register", Register);
        group.MapPost("/confirm-email", ConfirmEmail);
        group.MapPost("/resend-confirmation", ResendConfirmation);
        group.MapPost("/login", Login);
        group.MapPost("/logout", Logout).RequireAuthorization();
        group.MapGet("/me", Me).RequireAuthorization();
    }

    private static async Task<Results<NoContent, ValidationProblem>> Register(
        RegisterRequest req, AccountService accounts, CancellationToken ct)
    {
        var result = await accounts.RegisterAsync(req.UserName, req.Email, req.Password, ct);
        if (result.Succeeded)
            return TypedResults.NoContent();

        var errors = result.Errors
            .GroupBy(e => e.Field)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray());
        return TypedResults.ValidationProblem(errors, title: "入力の内容を確かめてください。");
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ConfirmEmail(
        ConfirmEmailRequest req, AccountService accounts, CancellationToken ct)
    {
        return await accounts.ConfirmEmailAsync(req.UserId, req.Token, ct)
            ? TypedResults.NoContent()
            : Problem(StatusCodes.Status400BadRequest, "invalid_token", "リンクが正しくないか、期限が切れています。");
    }

    private static async Task<NoContent> ResendConfirmation(
        ResendConfirmationRequest req, AccountService accounts, CancellationToken ct)
    {
        // アカウントがあるかどうかを明かさないため、いつも成功を返す
        await accounts.ResendConfirmationAsync(req.Email, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Login(
        LoginRequest req, AccountService accounts, SessionService sessions, HttpContext http, CancellationToken ct)
    {
        var (result, user) = await accounts.CheckCredentialsAsync(req.UserNameOrEmail, req.Password, ct);
        switch (result)
        {
            case CredentialCheck.Succeeded:
                var token = await sessions.CreateAsync(user!.Id, ct);
                SessionCookie.Append(http, token, persistent: req.RememberMe);
                return TypedResults.NoContent();
            case CredentialCheck.LockedOut:
                return Problem(StatusCodes.Status429TooManyRequests, "locked_out",
                    "続けて失敗したため、しばらくログインできません。時間をおいてやり直してください。");
            case CredentialCheck.EmailNotConfirmed:
                return Problem(StatusCodes.Status403Forbidden, "email_not_confirmed",
                    "メールアドレスの確認が済んでいません。届いたメールのリンクを開いてください。");
            default:
                return Problem(StatusCodes.Status401Unauthorized, "invalid_credentials",
                    "ユーザー名、メールアドレス、またはパスワードが違います。");
        }
    }

    private static async Task<NoContent> Logout(SessionService sessions, HttpContext http, CancellationToken ct)
    {
        await sessions.DeleteAsync(http.Request.Cookies[SessionCookie.Name], ct);
        SessionCookie.Delete(http);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<MeResponse>, UnauthorizedHttpResult>> Me(
        ClaimsPrincipal principal, AccountService accounts, CancellationToken ct)
    {
        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = Guid.TryParse(id, out var userId) ? await accounts.FindUserAsync(userId, ct) : null;
        if (user is null)
            return TypedResults.Unauthorized();
        return TypedResults.Ok(new MeResponse(user.Id, user.UserName, user.DisplayName, user.Bio));
    }

    /// <summary>画面が誤りの種類で表示を変えられるよう、code を付けて返す。</summary>
    private static ProblemHttpResult Problem(int status, string code, string title)
    {
        return TypedResults.Problem(
            statusCode: status,
            title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });
    }
}
