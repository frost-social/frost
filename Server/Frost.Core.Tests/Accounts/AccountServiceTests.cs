using Frost.Core.Accounts;
using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Frost.Core.Tests.Accounts;

/// <summary>
/// アカウントの処理（AccountService）を、入口を通さずに呼んで確かめる。
/// テストどうしでユーザー名やメールアドレスが重複しないよう、テストごとに別のユーザーを作る。
/// 設計は account.md、email-confirmation.md、login.md にある。
/// </summary>
[Collection(CoreCollection.Name)]
public class AccountServiceTests(CoreFixture core)
{
    private const string Password = "correct horse battery";

    [Fact]
    public async Task 登録して確認したあと_ユーザー名でもメールアドレスでもログインできる()
    {
        var (userName, email) = NewUser();
        Assert.True((await Register(userName, email)).Succeeded);

        // 確認する前は、パスワードが正しくてもログインできない
        AssertError(await Login(userName, Password), "email_not_confirmed");

        Assert.True((await Confirm(core.Emails.ConfirmationToken(email))).Succeeded);

        var byName = await Login(userName, Password);
        Assert.True(byName.Succeeded);
        var session = await core.Run<SessionAuthenticator, (Session? Session, bool)>(s => s.AuthenticateAsync(byName.Value));
        Assert.Equal(userName, (await core.Run<AccountService, User?>(s => s.FindUserAsync(session.Session!.UserId)))!.UserName);
        Assert.True((await Login(email.ToUpperInvariant(), Password)).Succeeded);
    }

    [Fact]
    public async Task ログインの途中でセッションを保存できなければ_失敗の回数も戻さない()
    {
        var (userName, _) = await RegisterConfirmed();
        AssertError(await Login(userName, "wrong password!"), "invalid_credentials");

        await core.Commands.FailDuring("INSERT INTO sessions", async () =>
            await Assert.ThrowsAsync<DbUpdateException>(() => Login(userName, Password)));

        var user = await core.Run<FrostDbContext, User>(db => db.Users.SingleAsync(u => u.UserName == userName));
        var lockouts = await core.Run<FrostDbContext, LoginLockout>(db => db.LoginLockouts.SingleAsync(f => f.UserId == user.Id));
        Assert.Equal(1, lockouts.FailedCount);
        Assert.False(await core.Run<FrostDbContext, bool>(db => db.Sessions.AnyAsync(s => s.UserId == user.Id)));
    }

    [Fact]
    public async Task 検証の後にパスワードが変わったら_前のパスワードではログインできない()
    {
        var (userName, _) = await RegisterConfirmed();

        // パスワードを確かめてから users の行をロックするまでのあいだに、ほかの要求がパスワードを変えた状態を作る
        var changed = false;
        async Task ChangePassword()
        {
            if (changed) return;

            changed = true;
            await SetUser(userName, s => s.SetProperty(u => u.PasswordHash, PasswordHasher.Hash("new password 1234")));
        }

        ServiceResult<string>? result = null;
        await core.Commands.InterruptDuring("FOR NO KEY UPDATE", ChangePassword, async () =>
            result = await Login(userName, Password));

        Assert.True(changed);
        AssertError(result!, "invalid_credentials");
        Assert.False(await core.Run<FrostDbContext, bool>(db => db.Sessions.AnyAsync(s => s.User.UserName == userName)));
    }

    [Fact]
    public async Task 前の回数のハッシュで同時にログインしても_すべて成功する()
    {
        var (userName, _) = await RegisterConfirmed();
        await SetUser(userName, s => s.SetProperty(u => u.PasswordHash, PasswordHasher.Hash(Password, iterations: 1000)));

        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Login(userName, Password)));

        Assert.All(results, r => Assert.True(r.Succeeded));
        var user = await core.Run<FrostDbContext, User>(db => db.Users.SingleAsync(u => u.UserName == userName));
        Assert.Equal(PasswordCheck.Succeeded, PasswordHasher.Verify(Password, user.PasswordHash));
    }

    [Fact]
    public async Task ログインは_最初にusersの行をロックする()
    {
        var (userName, _) = await RegisterConfirmed();

        await AssertLocksUserFirst(userName, "UPDATE login_lockouts SET failed_count = 0", async () =>
            Assert.True((await Login(userName, Password)).Succeeded));
    }

    [Fact]
    public async Task 大文字と小文字が違うだけのユーザー名では登録できない()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);

        var again = await Register(userName.ToUpperInvariant(), "other_" + email);

        var error = Assert.Single(again.Errors);
        Assert.Equal(("userName", "duplicate"), (error.Field, error.Code));
    }

    [Fact]
    public async Task 大文字と小文字が違うだけのメールアドレスでは登録できない()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);

        var again = await Register(NewUser().UserName, email.ToUpperInvariant());

        var error = Assert.Single(again.Errors);
        Assert.Equal(("email", "duplicate"), (error.Field, error.Code));
    }

    [Fact]
    public async Task エラーのある入力欄が複数あれば_重複も含めてすべてを一度に返す()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);

        // ユーザー名は duplicate、メールアドレスは invalid_format、パスワードは invalid_length
        var result = await core.Run<AccountService, ServiceResult>(s =>
            s.RegisterAsync(userName, "not-an-email", "short"));

        Assert.Equivalent(
            new[] { ("userName", "duplicate"), ("email", "invalid_format"), ("password", "invalid_length") },
            result.Errors.Select(e => (e.Field, e.Code)), strict: true);
    }

    [Fact]
    public async Task 違うパスワードではログインできず_続けて5回失敗すると_正しいパスワードでもログインできない()
    {
        var (userName, email) = await RegisterConfirmed();

        for (var i = 1; i <= 4; i++)
        {
            AssertError(await Login(userName, "wrong password!"), "invalid_credentials");
        }

        AssertError(await Login(userName, "wrong password!"), "locked_out");

        AssertError(await Login(email, Password), "locked_out");
    }

    [Fact]
    public async Task 同時に何度も失敗しても_数え漏れず_5回目でロックする()
    {
        var (userName, _) = await RegisterConfirmed();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Login(userName, "wrong password!")));

        // 4 回目までは数えるだけ。5 回目でロックし、その後は locked_out を返す
        Assert.Equal(4, results.Count(r => r.Errors.Single().Code == "invalid_credentials"));
        Assert.Equal(4, results.Count(r => r.Errors.Single().Code == "locked_out"));
        var lockout = await core.Run<FrostDbContext, LoginLockout>(db =>
            db.LoginLockouts.SingleAsync(f => f.User.UserName == userName));

        Assert.Equal(0, lockout.FailedCount);
        Assert.True(lockout.LockoutEnd > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task いないユーザーでは_パスワードが違うときと同じ結果になる()
    {
        AssertError(await Login(NewUser().UserName, Password), "invalid_credentials");
    }

    [Fact]
    public async Task メールを送れなくても登録は成功し_後から送り直せる()
    {
        var (userName, email) = NewUser();
        core.Emails.SetFailing(email, true);

        Assert.True((await Register(userName, email)).Succeeded);
        Assert.Null(core.Emails.LatestTo(email));

        // 送り直しでメールを送れなくても、成功を返す
        await Resend(email);

        core.Emails.SetFailing(email, false);
        await Resend(email);
        Assert.True((await Confirm(core.Emails.ConfirmationToken(email))).Succeeded);
    }

    [Fact]
    public async Task 送り直したら_前のトークンは使えない()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);
        var oldToken = core.Emails.ConfirmationToken(email);

        await Resend(email);
        var newToken = core.Emails.ConfirmationToken(email);

        Assert.NotEqual(oldToken, newToken);
        AssertError(await Confirm(oldToken), "invalid_token");
        Assert.True((await Confirm(newToken)).Succeeded);
    }

    [Fact]
    public async Task 同時に送り直しても_すべて終わり_最後に送ったトークンだけが残る()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Resend(email)));

        var remaining = await core.Run<FrostDbContext, int>(db =>
            db.EmailConfirmations.CountAsync(c => c.User.NormalizedEmail == email));

        Assert.Equal(1, remaining);
        Assert.True((await Confirm(core.Emails.ConfirmationToken(email))).Succeeded);
    }

    [Fact]
    public async Task 送り直しの検証の後に確認が済んだら_何も送らない()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);
        var token = core.Emails.ConfirmationToken(email);

        // 送り直す相手を探してから users の行をロックするまでのあいだに、メールアドレスの確認が済んだ状態を作る
        await core.Commands.InterruptDuring("FOR NO KEY UPDATE",
            async () => Assert.True((await Confirm(token)).Succeeded),
            () => Resend(email));

        Assert.Equal(1, core.Emails.CountTo(email));
        Assert.True((await Login(userName, Password)).Succeeded);
    }

    [Fact]
    public async Task 送り直しをやり直しても_メールは1通だけ送る()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);

        // 1 回目と 2 回目は、ロックする直前に、ほかの要求が users の行を書き換える
        var changes = 0;
        await core.Commands.InterruptDuring("FOR NO KEY UPDATE", async () =>
        {
            changes++;
            if (changes <= 2) await SetUser(userName, s => s.SetProperty(u => u.Bio, $"changed {changes}"));
        }, () => Resend(email));

        Assert.Equal(3, changes);
        Assert.Equal(2, core.Emails.CountTo(email));
        Assert.True((await Confirm(core.Emails.ConfirmationToken(email))).Succeeded);
    }

    [Fact]
    public async Task 送り直しで競合し続けたら_メールを送らずに成功を返し_前のトークンが残る()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);

        var changes = 0;
        await AssertResendGivesUp(userName, email, resend => core.Commands.InterruptDuring("FOR NO KEY UPDATE",
            () => SetUser(userName, s => s.SetProperty(u => u.Bio, $"changed {changes++}")), resend));

        Assert.Equal(ConflictRetry.MaxAttempts, changes);
    }

    [Fact]
    public async Task 送り直しでロックを待つ上限に達したら_メールを送らずに成功を返し_前のトークンが残る()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);

        await AssertResendGivesUp(userName, email, async resend =>
        {
            await using var other = await OtherTransaction.BeginAsync(CoreFixture.DatabaseName);
            await other.ExecuteAsync("SELECT 1 FROM users WHERE user_name = $1 FOR UPDATE", userName);
            await resend();
        });
    }

    [Fact]
    public async Task 送り直しは_最初にusersの行をロックする()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);

        await AssertLocksUserFirst(userName, "UPDATE email_confirmations SET expires_at = expires_at", () => Resend(email));
    }

    [Fact]
    public async Task 確認済みや_いないアドレスに送り直しても_何も送らない()
    {
        var (_, email) = await RegisterConfirmed();
        var before = core.Emails.LatestTo(email);

        await Resend(email);
        await Resend(NewUser().Email);

        Assert.Same(before, core.Emails.LatestTo(email));
    }

    [Fact]
    public async Task 確認のリンクは_期限までなら_もう一度開いてもエラーにならない()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);
        var token = core.Emails.ConfirmationToken(email);

        Assert.True((await Confirm(token)).Succeeded);
        Assert.True((await Confirm(token)).Succeeded);
    }

    [Fact]
    public async Task 同じリンクを同時に開いても_すべて成功する()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);
        var token = core.Emails.ConfirmationToken(email);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Confirm(token)));

        Assert.All(results, r => Assert.True(r.Succeeded));
        Assert.True((await Login(userName, Password)).Succeeded);
    }

    [Fact]
    public async Task 期限の切れたトークンではメールアドレスを確認できない()
    {
        var (userName, email) = NewUser();
        await Register(userName, email);
        var token = core.Emails.ConfirmationToken(email);

        await core.Run<FrostDbContext>(db => db.EmailConfirmations.Where(c => c.User.Email == email)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))));

        AssertError(await Confirm(token), "invalid_token");
        AssertError(await Login(userName, Password), "email_not_confirmed");
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("")]
    [InlineData(null)]
    public async Task 違うトークンではメールアドレスを確認できない(string? token)
    {
        AssertError(await Confirm(token), "invalid_token");
    }

    private static (string UserName, string Email) NewUser()
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        return ($"t_{id}", $"t_{id}@example.com");
    }

    private Task<ServiceResult> Register(string userName, string email)
    {
        return core.Run<AccountService, ServiceResult>(s => s.RegisterAsync(userName, email, Password));
    }

    private Task<ServiceResult> Confirm(string? token)
    {
        return core.Run<AccountService, ServiceResult>(s => s.ConfirmEmailAsync(token));
    }

    private Task Resend(string email)
    {
        return core.Run<AccountService>(async s => Assert.True((await s.ResendConfirmationAsync(email)).Succeeded));
    }

    private Task<ServiceResult<string>> Login(string userNameOrEmail, string password)
    {
        return core.Run<AccountService, ServiceResult<string>>(s =>
            s.LoginAsync(userNameOrEmail, password, persistent: false));
    }

    private Task SetUser(
        string userName, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<User>> setters)
    {
        return core.Run<FrostDbContext>(async db =>
            Assert.Equal(1, await db.Users.Where(u => u.UserName == userName).ExecuteUpdateAsync(setters)));
    }

    /// <summary>
    /// 更新できない状態（arrange で作る）でメールを送り直し、成功が返ること、メールを送らないこと、前のトークンが残ることを確かめる。
    /// 成功が返るので、失敗したことは結果からは分からない。そのため、エラーのログにユーザーの id が残ることも確かめる。
    /// </summary>
    private async Task AssertResendGivesUp(string userName, string email, Func<Func<Task>, Task> arrange)
    {
        var token = core.Emails.ConfirmationToken(email);
        var user = await core.Run<FrostDbContext, User>(db => db.Users.SingleAsync(u => u.UserName == userName));

        var logs = await core.Logs.During(() => arrange(() => Resend(email)));

        Assert.Contains(logs, l => l.Level == LogLevel.Error && l.Message.Contains(user.Id.ToString()));
        Assert.Equal(1, core.Emails.CountTo(email));
        Assert.True((await Confirm(token)).Succeeded);
    }

    /// <summary>
    /// operation が、ほかの行より先に users の行をロックすることを確かめる。
    /// 先に、別の接続で users の行をロックしておく。operation がそのロックを待ち始めたら、別の接続のほうで、同じユーザーのほかの行を更新する（updateChild）。
    /// operation がほかの行を先にロックしていると、互いに待ち合ってデッドロックになり、どちらかが失敗する。
    /// 失敗しても成功を返す処理もあるので、警告とエラーのログが出ていないことも確かめる。
    /// </summary>
    private async Task AssertLocksUserFirst(string userName, string updateChild, Func<Task> operation)
    {
        await using var other = await OtherTransaction.BeginAsync(CoreFixture.DatabaseName);
        await other.ExecuteAsync("SELECT 1 FROM users WHERE user_name = $1 FOR UPDATE", userName);

        var running = core.Logs.During(operation);
        await other.WaitUntilBlockingAsync();
        await other.ExecuteAsync(
            $"{updateChild} WHERE user_id = (SELECT id FROM users WHERE user_name = $1)", userName);

        await other.CommitAsync();
        Assert.Empty(await running);
    }

    /// <summary>検証を通らず、エラーがその code の 1 つだけであることを確かめる。</summary>
    private static void AssertError(ServiceResult result, string code)
    {
        Assert.False(result.Succeeded);
        Assert.Equal(code, Assert.Single(result.Errors).Code);
    }

    /// <summary>登録して、メールアドレスの確認まで済ませる。</summary>
    private async Task<(string UserName, string Email)> RegisterConfirmed()
    {
        var (userName, email) = NewUser();
        Assert.True((await Register(userName, email)).Succeeded);
        Assert.True((await Confirm(core.Emails.ConfirmationToken(email))).Succeeded);
        return (userName, email);
    }
}
