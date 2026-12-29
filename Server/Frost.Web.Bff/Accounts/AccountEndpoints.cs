using System.Security.Claims;
using Frost.Core.Accounts;
using Frost.Web.Bff.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frost.Web.Bff.Accounts;

public record RegisterRequest(string? UserName, string? Email, string? Password);
public record ConfirmEmailRequest(string? Token);
public record ResendConfirmationRequest(string? Email);
public record LoginRequest(string? UserNameOrEmail, string? Password, bool RememberMe);
public record MeResponse(Guid Id, string UserName, string? DisplayName, string? Bio);

/// <summary>
/// アカウントの入口。処理の中身は Frost.Core の AccountService にある。
/// エラーは ErrorResponse で、Problem Details の errors の一覧にして返す。
/// 設計は account.md、email-confirmation.md、login.md にある。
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

    private static async Task<Results<NoContent, ProblemHttpResult>> Register(
        RegisterRequest req, AccountService accounts, CancellationToken ct)
    {
        var result = await accounts.RegisterAsync(req.UserName, req.Email, req.Password, ct);
        return result.Succeeded ? TypedResults.NoContent() : ErrorResponse.From(result);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ConfirmEmail(
        ConfirmEmailRequest req, AccountService accounts, CancellationToken ct)
    {
        var result = await accounts.ConfirmEmailAsync(req.Token, ct);
        return result.Succeeded ? TypedResults.NoContent() : ErrorResponse.From(result);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ResendConfirmation(
        ResendConfirmationRequest req, AccountService accounts, CancellationToken ct)
    {
        var result = await accounts.ResendConfirmationAsync(req.Email, ct);
        return result.Succeeded ? TypedResults.NoContent() : ErrorResponse.From(result);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Login(
        LoginRequest req, AccountService accounts, HttpContext http, CancellationToken ct)
    {
        var result = await accounts.LoginAsync(req.UserNameOrEmail, req.Password, req.RememberMe, ct);
        if (!result.Succeeded) return ErrorResponse.From(result);

        SessionCookie.Append(http, result.Value, persistent: req.RememberMe);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> Logout(AccountService accounts, HttpContext http, CancellationToken ct)
    {
        await accounts.LogoutAsync(http.Request.Cookies[SessionCookie.Name], ct);
        SessionCookie.Delete(http);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<MeResponse>, ProblemHttpResult>> Me(
        ClaimsPrincipal principal, AccountService accounts, CancellationToken ct)
    {
        var id = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        var user = Guid.TryParse(id, out var userId) ? await accounts.FindUserAsync(userId, ct) : null;

        // セッションはあるが、ユーザーがもういないときも、ログインしていないものとして扱う
        if (user is null)
        {
            return ErrorResponse.Create(StatusCodes.Status401Unauthorized, [ErrorHandling.Unauthenticated]);
        }

        return TypedResults.Ok(new MeResponse(user.Id, user.UserName, user.DisplayName, user.Bio));
    }
}
