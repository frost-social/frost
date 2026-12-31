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

    // メールアドレスの長さの上限
    // ・メールの規格（RFC 5321）に合わせる。規格の上限は、前後の < と > を含めて 256 文字なので、アドレスだけでは 254 文字になる
    public const int EmailMaxLength = 254;

    public const int PasswordMinLength = 10;
    public const int PasswordMaxLength = 1024;

    public static readonly TimeSpan EmailConfirmationLifetime = TimeSpan.FromHours(24);

    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 使わせないユーザー名。運営や Frost の画面と取り違えられる名前を、小文字で並べる。
    /// 登録のときに止める。ユーザー名は変更できないので、登録された後では取り上げにくい。
    /// reserved のエラーにするのは、小文字にそろえたユーザー名が、一覧の名前と完全に同じときだけ。一覧の名前を含むものまで止めると、関係のない名前も使えなくなる。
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

    /// <summary>小文字にそろえる。ユーザー名とメールアドレスで、大文字と小文字を区別しないために使う。</summary>
    public static string Normalize(string value)
    {
        return value.ToLowerInvariant();
    }

    /// <summary>
    /// ユーザー名、メールアドレス、パスワードが、入力の決まり（長さ、使える文字、メールアドレスの形など）に合うかを確かめ、エラーをすべて返す。重複は確かめない。
    /// エラーの Field には、入力欄の名前（userName、email、password）を入れる。
    /// 長さのエラーでは、Details に下限（min）と上限（max）を入れる。メールアドレスには下限がないので、上限だけを入れる。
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
    /// メールアドレスの形かを確かめる。次の 2 つは、MailAddress では読めるが、受け付けない。
    /// - 名前付きの形（"名前 &lt;a@example.com&gt;"）。読み取ったアドレスが、入力と同じかを確かめて除く
    /// - 引用符で囲んで空白を入れた形（"a b"@example.com）。空白がないことを確かめて除く
    /// </summary>
    private static bool IsEmail(string email)
    {
        return MailAddress.TryCreate(email, out var address)
            && address.Address == email
            && !email.Any(char.IsWhiteSpace);
    }
}
