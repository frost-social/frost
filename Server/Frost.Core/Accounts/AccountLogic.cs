using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Frost.Core.Accounts;

/// <summary>登録の検証を通った入力。パスワードは、ハッシュにしてある。</summary>
internal record RegisterInput(
    string UserName, string NormalizedUserName, string Email, string NormalizedEmail, string PasswordHash);

/// <summary>登録して保存したユーザーと、確認のメールで渡すトークン。</summary>
internal record Registered(User User, string Token);

/// <summary>ログインの検証を通ったユーザー。NewPasswordHash は、ハッシュを作り直したときだけ入る。</summary>
internal record LoginValidation(User User, string? NewPasswordHash);

/// <summary>
/// アカウントの登録、メールアドレスの確認、ログインの、検証と更新を書くロジック。入口からは呼ばない。
/// 設計は account.md、email-confirmation.md、login.md にある。
/// </summary>
public class AccountLogic(
    FrostDbContext db,
    IEmailSender mail,
    IOptions<FrostOptions> options,
    TimeProvider time,
    ILogger<AccountLogic> logger)
{
    /// <summary>メールの送信を打ち切るまでの時間。打ち切らないと、メールのサーバーが応えないときに、利用者を待たせ続けてしまう。</summary>
    private static readonly TimeSpan EmailSendTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// 登録の入力を確かめ、すべての入力欄のエラーを集めて返す。確かめるのは、入力の決まり（AccountRules.Validate）に合うかと、重複していないか。
    /// エラーがなければ、パスワードのハッシュも作る。ハッシュの計算には時間がかかるので、トランザクションの外で済ませる。
    /// </summary>
    internal async Task<ServiceResult<RegisterInput>> ValidateRegisterAsync(
        string? userName, string? email, string? password, CancellationToken ct)
    {
        // ユーザー名とメールアドレスは、前後の空白を取り除く
        // ・パスワードは、入力のまま扱う
        userName = userName?.Trim();
        email = email?.Trim();

        var errors = AccountRules.Validate(userName, email, password);
        var normalizedUserName = AccountRules.Normalize(userName ?? "");
        var normalizedEmail = AccountRules.Normalize(email ?? "");

        // ユーザー名とメールアドレスの重複を調べる
        // ・決まりに合わない入力値は、その時点で無効とし、重複は調べない
        if (!errors.Any(e => e.Field == "userName"))
        {
            var isDuplicated = await db.Users.AnyAsync(u => u.NormalizedUserName == normalizedUserName, ct);
            if (isDuplicated) errors.Add(DuplicateUserName);
        }

        if (!errors.Any(e => e.Field == "email"))
        {
            var isDuplicated = await db.Users.AnyAsync(u => u.NormalizedEmail == normalizedEmail, ct);
            if (isDuplicated) errors.Add(DuplicateEmail);
        }

        if (errors.Count > 0)
        {
            return ServiceResult<RegisterInput>.Failed(errors);
        }

        return ServiceResult<RegisterInput>.Ok(new RegisterInput(
            userName!, normalizedUserName, email!, normalizedEmail, PasswordHasher.Hash(password!)));
    }

    /// <summary>
    /// ユーザーと確認のトークンを保存し、ユーザーと、メールで渡すトークンを返す。
    /// 検証と保存のあいだに、ほかの要求が同じユーザー名かメールアドレスで登録していたら、検証と同じ duplicate のエラーを返す。
    /// </summary>
    internal async Task<ServiceResult<Registered>> RegisterAsync(
        RegisterInput input, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var user = new User
        {
            UserName = input.UserName,
            NormalizedUserName = input.NormalizedUserName,
            Email = input.Email,
            NormalizedEmail = input.NormalizedEmail,
            PasswordHash = input.PasswordHash,
            CreatedAt = now,
        };

        db.Users.Add(user);

        // login_lockouts の行は、登録のときに users の行と一緒に作る
        // ・最初の失敗のときに作ると、同時に失敗した 2 つの要求が同じ行を作ろうとして、主キーの重複でエラーになる
        db.LoginLockouts.Add(new LoginLockout { User = user });
        var token = AddConfirmation(user, now);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // どちらの重複かを、違反した一意のインデックスの名前で見分ける
            return ServiceResult<Registered>.Failed(
                pg.ConstraintName?.Contains("user_name") == true ? DuplicateUserName : DuplicateEmail);
        }

        return ServiceResult<Registered>.Ok(new Registered(user, token));
    }

    /// <summary>トークンに当たる email_confirmations の行を探す。行がないときと、期限が切れているときは、invalid_token を返す。</summary>
    internal async Task<ServiceResult<EmailConfirmation>> ValidateConfirmEmailAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token))
        {
            return ServiceResult<EmailConfirmation>.Failed(InvalidToken);
        }

        var hash = SecretToken.Hash(token);
        var now = time.GetUtcNow();
        var confirmation = await db.EmailConfirmations
            .SingleOrDefaultAsync(c => c.TokenHash == hash && c.ExpiresAt > now, ct);

        return confirmation is null
            ? ServiceResult<EmailConfirmation>.Failed(InvalidToken)
            : ServiceResult<EmailConfirmation>.Ok(confirmation);
    }

    /// <summary>
    /// メールアドレスを確認済みにする。検証の後に、送り直しでトークンが消されていたら、invalid_token を返す。
    /// 使ったトークンは消さず、期限まで残す。消すと、同じリンクをもう一度開いたときに、エラーになってしまう。
    /// 行の版は比べずに、ExecuteUpdateAsync で更新する。版を比べると、同じリンクを同時に開いたときに、片方が競合してしまう。
    /// </summary>
    internal async Task<ServiceResult> ConfirmEmailAsync(EmailConfirmation confirmation, CancellationToken ct)
    {
        var updated = await db.Users
            .Where(u => u.Id == confirmation.UserId && db.EmailConfirmations.Any(c => c.Id == confirmation.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, true), ct);

        return updated > 0 ? ServiceResult.Success : ServiceResult.Failed(InvalidToken);
    }

    /// <summary>
    /// 確認のメールを送り直す相手を探す。
    /// 相手がいないときと、もう確認済みのときは、エラーにせずに null を返す。
    /// </summary>
    internal async Task<User?> FindUnconfirmedUserAsync(string? email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;

        var normalized = AccountRules.Normalize(email.Trim());
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized, ct);
        return user is null || user.EmailConfirmed ? null : user;
    }

    /// <summary>
    /// 前の確認のトークンを消し、新しいものを保存して、メールで渡すトークンを返す。
    /// 送り直す相手がいなければ、何もせずに null を返す。
    /// 検証してから呼ぶまでのあいだに users の行が変わっていたら（メールアドレスの確認が済んだときなど）、DbUpdateConcurrencyException を投げる。
    /// トランザクションの中で、ほかの更新より先に呼ぶ。
    /// </summary>
    internal async Task<string?> ReplaceConfirmationAsync(User? user, CancellationToken ct)
    {
        if (user is null) return null;

        // 最初に users の行をロックし、検証で読んだときから変わっていないことを確かめる
        // ・ロックしないと、同時に送り直されたときに、前のトークンの削除と新しいトークンの追加が入れ違うことがある
        await RowLocks.LockUserAsync(db, user, ct);

        await db.EmailConfirmations.Where(c => c.UserId == user.Id).ExecuteDeleteAsync(ct);
        var token = AddConfirmation(user, time.GetUtcNow());
        await db.SaveChangesAsync(ct);

        return token;
    }

    /// <summary>
    /// ユーザー名かメールアドレス、パスワードで、ログインしてよいかを確かめる。
    /// パスワードが違えば、失敗の回数を数えてから（RecordFailedLoginAsync）、検証を通らない結果を返す。データベースを更新するのは、このときだけ。
    /// ユーザーがいないときも、ハッシュの計算をする。email_not_confirmed は、パスワードが正しいときだけ返す。
    /// </summary>
    internal async Task<ServiceResult<LoginValidation>> ValidateLoginAsync(
        string? userNameOrEmail, string? password, CancellationToken ct)
    {
        // ハッシュの計算の前に、パスワードの長さを確かめる
        if (string.IsNullOrWhiteSpace(userNameOrEmail)
            || string.IsNullOrEmpty(password)
            || TextUtility.CountCodePoints(password) > AccountRules.PasswordMaxLength)
        {
            return ServiceResult<LoginValidation>.Failed(InvalidCredentials);
        }

        // @ が含まれていれば、メールアドレスとして探す
        // ・ユーザー名に @ は使えない
        var key = AccountRules.Normalize(userNameOrEmail.Trim());
        User? user;
        if (key.Contains('@'))
        {
            user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == key, ct);
        }
        else
        {
            user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedUserName == key, ct);
        }

        if (user is null)
        {
            PasswordHasher.VerifyDummy(password);
            return ServiceResult<LoginValidation>.Failed(InvalidCredentials);
        }

        // ログインがロックされているかを、パスワードより先に確かめる
        var lockoutEnd = await db.LoginLockouts
            .Where(f => f.UserId == user.Id)
            .Select(f => f.LockoutEnd)
            .SingleOrDefaultAsync(ct);

        if (lockoutEnd > time.GetUtcNow())
        {
            return ServiceResult<LoginValidation>.Failed(LockedOut);
        }

        var check = PasswordHasher.Verify(password, user.PasswordHash);
        if (check == PasswordCheck.Failed)
        {
            return ServiceResult<LoginValidation>.Failed(await RecordFailedLoginAsync(user, ct));
        }

        if (!user.EmailConfirmed)
        {
            return ServiceResult<LoginValidation>.Failed(EmailNotConfirmed);
        }

        var newHash = check == PasswordCheck.SucceededNeedsRehash ? PasswordHasher.Hash(password) : null;
        return ServiceResult<LoginValidation>.Ok(new LoginValidation(user, newHash));
    }

    /// <summary>
    /// ログインに成功したことを保存する。ログインの失敗の回数を 0 に戻し、検証でパスワードのハッシュを作り直していれば、そのハッシュに書き換える。
    /// 検証の後に、ほかの要求のログインの失敗でロックされていたら、何も書き換えずに locked_out を返す。
    /// 検証してから呼ぶまでのあいだに users の行が変わっていたら、DbUpdateConcurrencyException を投げる。
    /// トランザクションの中で、ほかの更新より先に呼ぶ。
    /// </summary>
    internal async Task<ServiceResult> RecordLoginAsync(LoginValidation login, CancellationToken ct)
    {
        var user = login.User;

        // 最初に users の行をロックし、検証で読んだときから変わっていないことを確かめる
        // ・login_lockouts を先に更新すると、users を先にロックする処理とのあいだで、デッドロックになることがある
        // ・sessions に行を足すだけでも、外部キーを確かめるために users の行がロックされる
        await RowLocks.LockUserAsync(db, user, ct);

        // ログインの失敗の回数を 0 に戻す。ログインがロックされているときは戻さない
        // ・ログインがロックされているかは、行の版を比べずに、Where の条件で確かめる
        // ・login_lockouts の行は、ほかの人がログインに失敗しただけでも変わる。版を比べると、ログインがロックされていないときにも競合してしまう
        var now = time.GetUtcNow();
        var reset = await db.LoginLockouts
            .Where(f => f.UserId == user.Id && (f.LockoutEnd == null || f.LockoutEnd <= now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(f => f.FailedCount, 0)
                .SetProperty(f => f.LockoutEnd, (DateTimeOffset?)null), ct);

        if (reset == 0) return ServiceResult.Failed(LockedOut);

        if (login.NewPasswordHash is not null)
        {
            user.PasswordHash = login.NewPasswordHash;
            await db.SaveChangesAsync(ct);
        }

        return ServiceResult.Success;
    }

    /// <summary>
    /// ログインの失敗を数え、MaxFailedLogins（5 回）に届いたら、ログインをロックする。
    /// ロックしたときは locked_out を、ロックしていないときは invalid_credentials を返す。
    /// ロックされていないことを検証で確かめた後に、ほかの要求のログインの失敗でロックされていたら、数えずに locked_out を返す。
    /// 回数を足す更新と、ロックする更新は、1 つの SQL で書く。このメソッドはトランザクションの外で動くので、分けて書くと、片方だけが保存されることがある。
    /// 1 を足す計算は、データベースの中で行う。読んだ回数に 1 を足して保存すると、同時に失敗したときに、数え漏れることがある。
    /// </summary>
    private async Task<ServiceError> RecordFailedLoginAsync(User user, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var lockUntil = now + AccountRules.LockoutDuration;
        var max = AccountRules.MaxFailedLogins;

        // ロックしたときだけ、回数を 0 に戻す
        // ・書き換えた後の回数が 0 なら、この失敗でロックしたと分かる
        var counts = await db.Database.SqlQuery<int>($"""
            UPDATE login_lockouts
            SET failed_count = CASE WHEN failed_count + 1 >= {max} THEN 0 ELSE failed_count + 1 END,
                lockout_end = CASE WHEN failed_count + 1 >= {max} THEN {lockUntil} ELSE lockout_end END
            WHERE user_id = {user.Id} AND (lockout_end IS NULL OR lockout_end <= {now})
            RETURNING failed_count AS "Value"
            """).ToListAsync(ct);

        return counts.Count == 0 || counts[0] == 0 ? LockedOut : InvalidCredentials;
    }

    internal async Task<User?> FindUserAsync(Guid id, CancellationToken ct)
    {
        return await db.Users.FindAsync([id], ct);
    }

    /// <summary>
    /// トークンを保存し直せていれば、確認のメールを送る。
    /// replaced には、トークンを保存し直した結果を渡す。null のときは保存できていないので、メールを送らずに、ユーザーの id をログに残す。
    /// replaced の値（トークン）が null のときは、送り直す相手がいないので、何もしない。
    /// </summary>
    internal async Task SendReplacedConfirmationAsync(User? user, ServiceResult<string?>? replaced)
    {
        if (replaced is null)
        {
            // 保存できなかった理由は、ConflictRetry がログに出している
            // ・相手を探しているあいだに失敗したときは、送る相手がまだ分からないので、id は空になる
            logger.LogError("確認のメールを送り直せませんでした。ユーザー: {UserId}", user?.Id);
            return;
        }

        await SendConfirmationAsync(user, replaced.Value);
    }

    /// <summary>
    /// 確認のメールを送る。送れなくても例外は投げず、ログに残す。登録は済んでいて、後から送り直せるため。
    /// 送る相手かトークンが null なら、何もしない。
    /// 要求の CancellationToken は受け取らない。受け取ると、利用者の接続が切れたときに、送信も止まってしまう。
    /// トランザクションを確定した後に呼ぶ。確定する前に送ると、確定に失敗したときに、送ったメールを取り消せない。
    /// </summary>
    internal async Task SendConfirmationAsync(User? user, string? token)
    {
        if (user is null || token is null) return;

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
            // 例外をそのままロガーに渡さず、例外の型と、宛先を伏せたメッセージだけをログに残す
            logger.LogError("確認のメールを送れませんでした。ユーザー: {UserId}、エラー: {ErrorType} {ErrorMessage}",
                user.Id, e.GetType().Name, e.Message.Replace(user.Email, "(宛先)", StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>確認のトークンを作り、その行を FrostDbContext に足して、メールで渡すトークンを返す。SaveChangesAsync は、呼ぶ側で行う。</summary>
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

    private static readonly ServiceError DuplicateUserName =
        new("duplicate", "This user name is already taken.", "userName");
    private static readonly ServiceError DuplicateEmail =
        new("duplicate", "This email address is already registered.", "email");
    private static readonly ServiceError InvalidToken =
        new("invalid_token", "The link is invalid or has expired.");

    // ユーザーがいないときも、パスワードが違うときも、同じエラーにする
    private static readonly ServiceError InvalidCredentials =
        new("invalid_credentials", "The user name, email address, or password is incorrect.");
    private static readonly ServiceError LockedOut =
        new("locked_out", "Too many failed login attempts. Try again later.");
    private static readonly ServiceError EmailNotConfirmed =
        new("email_not_confirmed", "Your email address has not been confirmed. Open the link in the email we sent you.");
}
