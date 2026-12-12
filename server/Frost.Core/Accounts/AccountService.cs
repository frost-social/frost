using Frost.Core.Data;
using Frost.Core.Mail;
using Frost.Core.Text;
using Frost.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Frost.Core.Accounts;

public class FrostOptions
{
    public const string Section = "Frost";

    /// <summary>web の画面の URL。メールに載せるリンクに使う。例: "http://localhost:5173"</summary>
    public string WebBaseUrl { get; set; } = "";
}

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

/// <summary>
/// アカウントの登録、メールアドレスの確認、ログインできるかの確かめ。設計は agent/docs/account.md にある。
/// </summary>
public class AccountService(
    FrostDbContext db,
    IEmailSender mail,
    IOptions<FrostOptions> options,
    TimeProvider time)
{
    public async Task<AccountResult> RegisterAsync(
        string? userName, string? email, string? password, CancellationToken ct = default)
    {
        userName = userName?.Trim();
        email = email?.Trim();

        // 形の誤りと重複を、入力欄ごとにすべて集めて一度に返す
        var errors = AccountRules.Validate(userName, email, password);
        var normalizedUserName = AccountRules.Normalize(userName ?? "");
        var normalizedEmail = AccountRules.Normalize(email ?? "");

        if (!errors.Any(e => e.Field == "userName")
            && await db.Users.AnyAsync(u => u.NormalizedUserName == normalizedUserName, ct))
            errors.Add(DuplicateUserName);
        if (!errors.Any(e => e.Field == "email")
            && await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, ct))
            errors.Add(DuplicateEmail);
        if (errors.Count > 0)
            return new(errors);

        var now = time.GetUtcNow();
        var user = new User
        {
            UserName = userName!,
            NormalizedUserName = normalizedUserName,
            Email = email!,
            NormalizedEmail = normalizedEmail,
            PasswordHash = PasswordHasher.Hash(password!),
            CreatedAt = now,
        };
        db.Users.Add(user);
        var token = AddConfirmation(user, now);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // 上の確かめと保存のあいだに、同じ名前で登録された
            return new([pg.ConstraintName?.Contains("user_name") == true ? DuplicateUserName : DuplicateEmail]);
        }

        await SendConfirmationAsync(user, token, ct);
        return AccountResult.Success;
    }

    /// <summary>メールアドレスを確認する。リンクが正しくないか、期限が切れていれば false。</summary>
    public async Task<bool> ConfirmEmailAsync(Guid userId, string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token))
            return false;

        var user = await db.Users.FindAsync([userId], ct);
        if (user is null)
            return false;
        if (user.EmailConfirmed)
            return true;

        var hash = SecretToken.Hash(token);
        var now = time.GetUtcNow();
        var found = await db.EmailConfirmations.AnyAsync(
            c => c.UserId == userId && c.TokenHash == hash && c.ExpiresAt > now, ct);
        if (!found)
            return false;

        user.EmailConfirmed = true;
        // 使ったトークンは消す。ほかに送ったトークンも要らなくなるので、まとめて消す
        db.EmailConfirmations.RemoveRange(db.EmailConfirmations.Where(c => c.UserId == userId));
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// 確認のメールを送り直す。前のトークンは消す。アカウントがあるかどうかを明かさないため、結果は返さない。
    /// </summary>
    public async Task ResendConfirmationAsync(string? email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return;

        var normalized = AccountRules.Normalize(email.Trim());
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        if (user is null || user.EmailConfirmed)
            return;

        db.EmailConfirmations.RemoveRange(db.EmailConfirmations.Where(c => c.UserId == user.Id));
        var token = AddConfirmation(user, time.GetUtcNow());
        await db.SaveChangesAsync(ct);

        await SendConfirmationAsync(user, token, ct);
    }

    /// <summary>
    /// ユーザー名かメールアドレス、パスワードで、ログインしてよいかを確かめる。
    /// ユーザーがいるかどうかを、結果でもかかる時間でも明かさない。
    /// パスワードが正しいと分かるまで、メールアドレスを確認したかどうかは明かさない。
    /// </summary>
    public async Task<(CredentialCheck Result, User? User)> CheckCredentialsAsync(
        string? userNameOrEmail, string? password, CancellationToken ct = default)
    {
        // とても長いパスワードでハッシュの計算に時間をかけさせないよう、計算の前に長さを確かめる
        if (string.IsNullOrWhiteSpace(userNameOrEmail) || string.IsNullOrEmpty(password)
            || TextLength.Count(password) > AccountRules.PasswordMaxLength)
            return (CredentialCheck.Failed, null);

        // ユーザー名に @ は使えないので、@ を含めばメールアドレスとして探す
        var key = AccountRules.Normalize(userNameOrEmail.Trim());
        var user = key.Contains('@')
            ? await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == key, ct)
            : await db.Users.SingleOrDefaultAsync(u => u.NormalizedUserName == key, ct);
        if (user is null)
        {
            PasswordHasher.VerifyDummy(password);
            return (CredentialCheck.Failed, null);
        }

        var now = time.GetUtcNow();
        if (user.LockoutEnd > now)
            return (CredentialCheck.LockedOut, null);

        var check = PasswordHasher.Verify(password, user.PasswordHash);
        if (check == PasswordCheck.Failed)
            return await RecordFailedLoginAsync(user, now, ct)
                ? (CredentialCheck.LockedOut, null)
                : (CredentialCheck.Failed, null);

        if (!user.EmailConfirmed)
            return (CredentialCheck.EmailNotConfirmed, null);

        user.FailedLoginCount = 0;
        user.LockoutEnd = null;
        if (check == PasswordCheck.SucceededNeedsRehash)
            user.PasswordHash = PasswordHasher.Hash(password);
        await db.SaveChangesAsync(ct);
        return (CredentialCheck.Succeeded, user);
    }

    public async Task<User?> FindUserAsync(Guid id, CancellationToken ct = default) =>
        await db.Users.FindAsync([id], ct);

    /// <summary>
    /// ログインの失敗を数え、決まりの回数に届いたらロックする。ロックしたら true。
    /// 同時に何度も失敗しても数え漏れないよう、読んで足すのではなく、データベースの中で 1 を足す。
    /// </summary>
    private async Task<bool> RecordFailedLoginAsync(User user, DateTimeOffset now, CancellationToken ct)
    {
        await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.FailedLoginCount, u => u.FailedLoginCount + 1), ct);

        var locked = await db.Users
            .Where(u => u.Id == user.Id && u.FailedLoginCount >= AccountRules.MaxFailedLogins)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.FailedLoginCount, 0)
                .SetProperty(u => u.LockoutEnd, now + AccountRules.LockoutDuration), ct);
        return locked > 0;
    }

    /// <summary>確認のトークンを作り、保存する行を足す。保存はしない。渡すトークンを返す。</summary>
    private string AddConfirmation(User user, DateTimeOffset now)
    {
        var token = SecretToken.Create();
        db.EmailConfirmations.Add(new EmailConfirmation
        {
            User = user,
            TokenHash = SecretToken.Hash(token),
            CreatedAt = now,
            ExpiresAt = now + AccountRules.EmailConfirmationLifetime,
        });
        return token;
    }

    private async Task SendConfirmationAsync(User user, string token, CancellationToken ct)
    {
        var baseUrl = options.Value.WebBaseUrl.TrimEnd('/');
        var link = $"{baseUrl}/confirm-email?userId={user.Id}&token={token}";

        var body = $"""
            {user.UserName} さん

            Frost へのご登録ありがとうございます。
            次のリンクを開いて、メールアドレスの確認を済ませてください。

            {link}

            このメールに心当たりがない場合は、何もせずに削除してください。
            """;

        await mail.SendAsync(user.Email, "メールアドレスの確認", body, ct);
    }

    private static readonly AccountError DuplicateUserName =
        new("userName", "duplicate", "このユーザー名はすでに使われています。");
    private static readonly AccountError DuplicateEmail =
        new("email", "duplicate", "このメールアドレスはすでに登録されています。");
}
