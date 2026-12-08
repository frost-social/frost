using System.Buffers.Text;
using System.Text;
using Frost.Core.Mail;
using Frost.Core.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Frost.Core.Accounts;

public class FrostOptions
{
    public const string Section = "Frost";

    /// <summary>web の画面の URL。メールに載せるリンクに使う。例: "http://localhost:5173"</summary>
    public string WebBaseUrl { get; set; } = "";
}

/// <summary>入力の誤り。Field は入力欄の名前（userName、email、password）。全体に関わるときは空。</summary>
public record AccountError(string Field, string Code, string Message);

public record AccountResult(IReadOnlyList<AccountError> Errors)
{
    public bool Succeeded => Errors.Count == 0;
    public static readonly AccountResult Success = new([]);
}

public enum CredentialCheck
{
    /// <summary>ログインしてよい。</summary>
    Succeeded,
    /// <summary>ユーザーがいないか、パスワードが違う。どちらかは明かさない。</summary>
    Failed,
    /// <summary>続けて失敗したため、しばらくログインできない。</summary>
    LockedOut,
    /// <summary>パスワードは正しいが、メールアドレスの確認が済んでいない。</summary>
    EmailNotConfirmed,
}

/// <summary>アカウントの登録、メールアドレスの確認、ログインできるかの確かめ。</summary>
public class AccountService(
    UserManager<User> users,
    IEmailSender mail,
    IOptions<FrostOptions> options)
{
    public async Task<AccountResult> RegisterAsync(
        string? userName, string? email, string? password, CancellationToken ct = default)
    {
        var missing = new List<AccountError>();
        if (string.IsNullOrWhiteSpace(userName))
            missing.Add(new("userName", "Required", "ユーザー名を入れてください。"));
        if (string.IsNullOrWhiteSpace(email))
            missing.Add(new("email", "Required", "メールアドレスを入れてください。"));
        if (string.IsNullOrEmpty(password))
            missing.Add(new("password", "Required", "パスワードを入れてください。"));
        if (missing.Count > 0)
            return new(missing);

        var user = new User { UserName = userName!.Trim(), Email = email!.Trim() };
        var result = await users.CreateAsync(user, password!);
        if (!result.Succeeded)
            return new(result.Errors.Select(ToAccountError).ToList());

        await SendConfirmationAsync(user, ct);
        return AccountResult.Success;
    }

    /// <summary>メールアドレスを確認する。リンクが正しくなければ false。</summary>
    public async Task<bool> ConfirmEmailAsync(Guid userId, string? token)
    {
        if (string.IsNullOrEmpty(token))
            return false;

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
            return false;
        if (user.EmailConfirmed)
            return true;

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token));
        }
        catch (FormatException)
        {
            return false;
        }

        var result = await users.ConfirmEmailAsync(user, decoded);
        return result.Succeeded;
    }

    /// <summary>
    /// 確認のメールを送り直す。アカウントがあるかどうかを明かさないため、結果は返さない。
    /// </summary>
    public async Task ResendConfirmationAsync(string? email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return;

        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null || user.EmailConfirmed)
            return;

        await SendConfirmationAsync(user, ct);
    }

    /// <summary>
    /// ユーザー名かメールアドレス、パスワードで、ログインしてよいかを確かめる。
    /// パスワードが正しいと分かるまで、メールアドレスを確認したかどうかは明かさない。
    /// </summary>
    public async Task<(CredentialCheck Result, User? User)> CheckCredentialsAsync(
        string? userNameOrEmail, string? password)
    {
        if (string.IsNullOrWhiteSpace(userNameOrEmail) || string.IsNullOrEmpty(password))
            return (CredentialCheck.Failed, null);

        // ユーザー名に @ は使えないので、@ を含めばメールアドレスとして探す
        var key = userNameOrEmail.Trim();
        var user = key.Contains('@')
            ? await users.FindByEmailAsync(key)
            : await users.FindByNameAsync(key);
        if (user is null)
            return (CredentialCheck.Failed, null);

        if (await users.IsLockedOutAsync(user))
            return (CredentialCheck.LockedOut, null);

        if (!await users.CheckPasswordAsync(user, password))
        {
            await users.AccessFailedAsync(user);
            return await users.IsLockedOutAsync(user)
                ? (CredentialCheck.LockedOut, null)
                : (CredentialCheck.Failed, null);
        }

        if (!user.EmailConfirmed)
            return (CredentialCheck.EmailNotConfirmed, null);

        await users.ResetAccessFailedCountAsync(user);
        return (CredentialCheck.Succeeded, user);
    }

    private async Task SendConfirmationAsync(User user, CancellationToken ct)
    {
        var token = await users.GenerateEmailConfirmationTokenAsync(user);
        var encoded = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token));
        var baseUrl = options.Value.WebBaseUrl.TrimEnd('/');
        var link = $"{baseUrl}/confirm-email?userId={user.Id}&token={encoded}";

        var body = $"""
            {user.UserName} さん

            Frost へのご登録ありがとうございます。
            次のリンクを開いて、メールアドレスの確認を済ませてください。

            {link}

            このメールに心当たりがない場合は、何もせずに削除してください。
            """;

        await mail.SendAsync(user.Email!, "メールアドレスの確認", body, ct);
    }

    private static AccountError ToAccountError(IdentityError e)
    {
        var field =
            e.Code.Contains("UserName") ? "userName" :
            e.Code.Contains("Email") ? "email" :
            e.Code.StartsWith("Password") ? "password" :
            "";
        return new(field, e.Code, e.Description);
    }
}
