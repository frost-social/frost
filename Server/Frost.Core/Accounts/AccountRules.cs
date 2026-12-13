using System.Net.Mail;
using Frost.Core.Common;

namespace Frost.Core.Accounts;

/// <summary>入力の誤り。Field は入力欄の名前（userName、email、password）。</summary>
public record AccountError(string Field, string Code, string Message);

/// <summary>
/// アカウントの決まり。設計は agent/docs/account.md にある。長さはすべてコードポイントで数える。
/// </summary>
public static class AccountRules
{
    public const int UserNameMinLength = 4;
    public const int UserNameMaxLength = 20;
    public const int EmailMaxLength = 254;
    public const int PasswordMinLength = 10;
    public const int PasswordMaxLength = 1024;

    public static readonly TimeSpan EmailConfirmationLifetime = TimeSpan.FromHours(24);

    // 続けて 5 回失敗すると、5 分ログインできない
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 使わせないユーザー名。小文字で書く。運営や Frost の画面と取り違えられる名前で、完全に同じときだけ断る。
    /// 足しても、すでに登録されている名前はそのまま使える。
    /// </summary>
    private static readonly HashSet<string> ReservedUserNames =
    [
        // 運営と取り違えるもの
        "admin", "administrator", "moderator", "staff", "official", "support", "help", "info", "contact", "security",
        "system", "root", "webmaster", "postmaster", "abuse", "noreply", "no_reply",
        "frost", "frost_official", "frost_support",
        // 画面の URL と取り違えるもの
        "home", "login", "logout", "register", "settings", "search", "about", "terms", "privacy", "notifications",
    ];

    /// <summary>大文字と小文字を区別しないため、小文字にそろえる。</summary>
    public static string Normalize(string value)
    {
        return value.ToLowerInvariant();
    }

    /// <summary>ユーザー名、メールアドレス、パスワードの形を確かめ、誤りをすべて返す。重複は確かめない。</summary>
    public static List<AccountError> Validate(string? userName, string? email, string? password)
    {
        var errors = new List<AccountError>();

        if (string.IsNullOrWhiteSpace(userName))
            errors.Add(new("userName", "required", "ユーザー名を入れてください。"));
        else if (TextUtility.CountCodePoints(userName) is < UserNameMinLength or > UserNameMaxLength)
            errors.Add(new("userName", "invalid_length",
                $"ユーザー名は {UserNameMinLength}〜{UserNameMaxLength} 文字にしてください。"));
        else if (!userName.All(IsUserNameChar))
            errors.Add(new("userName", "invalid_characters", "ユーザー名に使えるのは、英数字と _ だけです。"));
        else if (ReservedUserNames.Contains(Normalize(userName)))
            errors.Add(new("userName", "reserved", "このユーザー名は使えません。"));

        if (string.IsNullOrWhiteSpace(email))
            errors.Add(new("email", "required", "メールアドレスを入れてください。"));
        else if (TextUtility.CountCodePoints(email) > EmailMaxLength)
            errors.Add(new("email", "invalid_length", $"メールアドレスは {EmailMaxLength} 文字までにしてください。"));
        else if (!IsEmail(email))
            errors.Add(new("email", "invalid_format", "メールアドレスの形が正しくありません。"));

        if (string.IsNullOrEmpty(password))
            errors.Add(new("password", "required", "パスワードを入れてください。"));
        else if (TextUtility.CountCodePoints(password) is < PasswordMinLength or > PasswordMaxLength)
            errors.Add(new("password", "invalid_length",
                $"パスワードは {PasswordMinLength}〜{PasswordMaxLength} 文字にしてください。"));

        return errors;
    }

    private static bool IsUserNameChar(char c)
    {
        return char.IsAsciiLetterOrDigit(c) || c == '_';
    }

    /// <summary>名前付きの形（"名前 &lt;a@example.com&gt;"）などは受け付けず、アドレスだけを受け付ける。</summary>
    private static bool IsEmail(string email)
    {
        return MailAddress.TryCreate(email, out var address) && address.Address == email && !email.Any(char.IsWhiteSpace);
    }
}
