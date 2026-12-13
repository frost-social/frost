using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Frost.Core.Accounts;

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
/// アカウントの登録、メールアドレスの確認、ログインできるかの確かめ。
/// 設計は account.md、email-confirmation.md、login.md にある。
/// </summary>
public class AccountService(
    FrostDbContext db,
    IEmailSender mail,
    IOptions<FrostOptions> options,
    TimeProvider time,
    ILogger<AccountService> logger)
{
    /// <summary>メールの送信を打ち切るまでの時間。メールのサーバーが応えないときに、利用者を待たせ続けないため。</summary>
    private static readonly TimeSpan EmailSendTimeout = TimeSpan.FromSeconds(10);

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

        await SendConfirmationAsync(user, token);
        return AccountResult.Success;
    }

    /// <summary>
    /// メールアドレスを確認する。リンクが正しくないか、期限が切れていれば false。
    /// リンクをもう一度開いても誤りにならないよう、使ったトークンは消さず、期限まで残す。
    /// </summary>
    public async Task<bool> ConfirmEmailAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token))
            return false;

        var hash = SecretToken.Hash(token);
        var now = time.GetUtcNow();
        var confirmation = await db.EmailConfirmations
            .Include(c => c.User)
            .SingleOrDefaultAsync(c => c.TokenHash == hash && c.ExpiresAt > now, ct);
        if (confirmation is null)
            return false;

        confirmation.User.EmailConfirmed = true;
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

        await SendConfirmationAsync(user, token);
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
            || TextUtility.CountCodePoints(password) > AccountRules.PasswordMaxLength)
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

    public async Task<User?> FindUserAsync(Guid id, CancellationToken ct = default)
    {
        return await db.Users.FindAsync([id], ct);
    }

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

    /// <summary>
    /// 確認のメールを送る。送れなくても例外は投げず、ログに残す。登録は済んでいて、後から送り直せるため。
    /// 利用者の接続が切れても送信をやめないよう、要求の CancellationToken は受け取らない。
    /// </summary>
    private async Task SendConfirmationAsync(User user, string token)
    {
        var baseUrl = options.Value.WebBaseUrl.TrimEnd('/');
        var link = $"{baseUrl}/confirm-email?token={token}";

        var body = $"""
            {user.UserName} さん

            Frost へのご登録ありがとうございます。
            次のリンクを開いて、メールアドレスの確認を済ませてください。

            {link}

            このメールに心当たりがない場合は、何もせずに削除してください。
            """;

        using var timeout = new CancellationTokenSource(EmailSendTimeout);
        try
        {
            await mail.SendAsync(user.Email, "メールアドレスの確認", body, timeout.Token);
        }
        catch (Exception e)
        {
            // メールのサーバーが返す誤りの文には、宛先が入ることがある。ログに残さないよう、例外はそのまま渡さず、宛先を伏せる
            logger.LogError("確認のメールを送れませんでした。ユーザー: {UserId}、誤り: {ErrorType} {ErrorMessage}",
                user.Id, e.GetType().Name, e.Message.Replace(user.Email, "(宛先)", StringComparison.OrdinalIgnoreCase));
        }
    }

    private static readonly AccountError DuplicateUserName =
        new("userName", "duplicate", "このユーザー名はすでに使われています。");
    private static readonly AccountError DuplicateEmail =
        new("email", "duplicate", "このメールアドレスはすでに登録されています。");
}
