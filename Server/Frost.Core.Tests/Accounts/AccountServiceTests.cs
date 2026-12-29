using Frost.Core.Accounts;
using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;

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

        await core.Failures.During("INSERT INTO sessions", async () =>
            await Assert.ThrowsAsync<DbUpdateException>(() => Login(userName, Password)));

        var user = await core.Run<FrostDbContext, User>(db => db.Users.SingleAsync(u => u.UserName == userName));
        var lockouts = await core.Run<FrostDbContext, LoginLockout>(db => db.LoginLockouts.SingleAsync(f => f.UserId == user.Id));
        Assert.Equal(1, lockouts.FailedCount);
        Assert.False(await core.Run<FrostDbContext, bool>(db => db.Sessions.AnyAsync(s => s.UserId == user.Id)));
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
        // ・送れなかったことを伝えると、アカウントがあることが分かってしまう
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
