using System.Net.Mail;
using Frost.Core.Common;

namespace Frost.Core.Accounts;

/// <summary>
/// アカウントの入力の決まり（長さ、使える文字、使わせないユーザー名）と、確認のトークンの期限、ログインのロックの回数と時間。長さはすべてコードポイントで数える。
/// 設計は account.md にある。
/// </summary>
public static class AccountRules
{
    public const int UserNameMinLength = 4;
    public const int UserNameMaxLength = 20;
    public const int EmailMaxLength = 254;

    // パスワードの長さ
    // ・文字の種類を混ぜる決まりは作らず、長さを重んじる（NIST の指針）
    // ・上限は、長いパスワードでハッシュの計算に時間をかけさせないため
    public const int PasswordMinLength = 10;
    public const int PasswordMaxLength = 1024;

    public static readonly TimeSpan EmailConfirmationLifetime = TimeSpan.FromHours(24);

    // 続けて 5 回失敗すると、5 分ログインできない
    // ・パスワードを総当たりで試されないようにする
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 使わせないユーザー名。小文字で書く。運営や Frost の画面と取り違えられる名前で、小文字にそろえた名前が完全に同じときだけ、reserved のエラーにする。
    /// 登録のときに止めるのは、ユーザー名を変更できず、後から取り上げにくいため。完全に同じときだけにするのは、含むものまで止めると、関係のない名前も使えなくなるため。
    /// 一覧に名前を足しても、すでに登録されている名前はそのまま使える。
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

    /// <summary>
    /// ユーザー名、メールアドレス、パスワードの長さ、使える文字、メールアドレスの形を確かめ、エラーをすべて返す。重複は確かめない。
    /// Field は入力欄の名前（userName、email、password）。長さのエラーには、上限と下限を Details に付ける。
    /// </summary>
    public static List<ServiceError> Validate(string? userName, string? email, string? password)
    {
        var errors = new List<ServiceError>();

        if (string.IsNullOrWhiteSpace(userName))
        {
            errors.Add(new("required", "User name is required.", "userName"));
        }
        else if (TextUtility.CountCodePoints(userName) is < UserNameMinLength or > UserNameMaxLength)
        {
            errors.Add(new("invalid_length", $"User name must be {UserNameMinLength} to {UserNameMaxLength} characters.",
                "userName", Range(UserNameMinLength, UserNameMaxLength)));
        }
        else if (!userName.All(IsUserNameChar))
        {
            errors.Add(new("invalid_characters", "User name can contain only letters, digits, and underscores.", "userName"));
        }
        else if (ReservedUserNames.Contains(Normalize(userName)))
        {
            errors.Add(new("reserved", "This user name is not available.", "userName"));
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            errors.Add(new("required", "Email address is required.", "email"));
        }
        else if (TextUtility.CountCodePoints(email) > EmailMaxLength)
        {
            errors.Add(new("invalid_length", $"Email address must be at most {EmailMaxLength} characters.",
                "email", new Dictionary<string, object> { ["max"] = EmailMaxLength }));
        }
        else if (!IsEmail(email))
        {
            errors.Add(new("invalid_format", "Email address is not valid.", "email"));
        }

        if (string.IsNullOrEmpty(password))
        {
            errors.Add(new("required", "Password is required.", "password"));
        }
        else if (TextUtility.CountCodePoints(password) is < PasswordMinLength or > PasswordMaxLength)
        {
            errors.Add(new("invalid_length", $"Password must be {PasswordMinLength} to {PasswordMaxLength} characters.",
                "password", Range(PasswordMinLength, PasswordMaxLength)));
        }

        return errors;
    }

    private static Dictionary<string, object> Range(int min, int max)
    {
        return new Dictionary<string, object> { ["min"] = min, ["max"] = max };
    }

    private static bool IsUserNameChar(char c)
    {
        return char.IsAsciiLetterOrDigit(c) || c == '_';
    }

    /// <summary>
    /// 名前付きの形（"名前 &lt;a@example.com&gt;"）などは受け付けず、アドレスだけを受け付ける。
    /// 引用符で囲んで空白を入れた形（"a b"@example.com）も受け付けない。MailAddress だけでは通るので、空白がないことも確かめる。
    /// </summary>
    private static bool IsEmail(string email)
    {
        return MailAddress.TryCreate(email, out var address)
            && address.Address == email
            && !email.Any(char.IsWhiteSpace);
    }
}
