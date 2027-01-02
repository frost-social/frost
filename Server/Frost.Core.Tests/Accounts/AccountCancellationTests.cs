using Frost.Core.Accounts;
using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Tests.Accounts;

/// <summary>
/// アカウントの処理の途中で CancellationToken を取り消したときの動きを、処理ごとに確かめる。
/// - 命令を送る直前に取り消すと、どの命令でも処理が止まり、何も保存されない。CancellationToken を渡し忘れた命令があれば、ここで気づける
/// - 確定する直前に取り消しても、確定は止まらず、最後まで終わる
/// 設計は data-consistency.md、email-confirmation.md にある。
/// </summary>
[Collection(CoreCollection.Name)]
public class AccountCancellationTests(CoreFixture core)
{
    private const string Password = "correct horse battery";

    [Fact]
    public async Task 登録を途中で取り消すと_何も保存されず_メールも送らない()
    {
        await AssertStopsAtEveryCommand(
            arrange: () => Task.FromResult(NewUser()),
            (user, ct) => Register(user, ct),
            async user =>
            {
                Assert.False(await core.Run<FrostDbContext, bool>(db => db.Users.AnyAsync(u => u.UserName == user.Name)));
                Assert.Equal(0, core.Emails.CountTo(user.Email));
            });
    }

    [Fact]
    public async Task 登録を確定する直前に取り消しても_登録は済み_メールも送る()
    {
        var user = NewUser();

        await core.Cancellation.CancelBeforeCommit(ct => Register(user, ct));

        Assert.NotNull(await Saved(user));
        Assert.Equal(1, core.Emails.CountTo(user.Email));
    }

    [Fact]
    public async Task メールアドレスの確認を途中で取り消すと_確認済みにならない()
    {
        await AssertStopsAtEveryCommand(Registered, Confirm, async user =>
            Assert.False((await Saved(user)).EmailConfirmed));
    }

    [Fact]
    public async Task メールアドレスの確認を確定する直前に取り消しても_確認済みになる()
    {
        var user = await Registered();

        await core.Cancellation.CancelBeforeCommit(ct => Confirm(user, ct));

        Assert.True((await Saved(user)).EmailConfirmed);
    }

    [Fact]
    public async Task 送り直しを途中で取り消すと_メールを送らず_前のトークンが残る()
    {
        await AssertStopsAtEveryCommand(Registered, Resend, async user =>
        {
            Assert.Equal(1, core.Emails.CountTo(user.Email));
            await Confirm(user);
        });
    }

    [Fact]
    public async Task 送り直しを確定する直前に取り消しても_メールを送り_新しいトークンを使える()
    {
        var user = await Registered();

        await core.Cancellation.CancelBeforeCommit(ct => Resend(user, ct));

        Assert.Equal(2, core.Emails.CountTo(user.Email));
        await Confirm(user);
    }

    [Fact]
    public async Task ログインを途中で取り消すと_セッションを作らず_失敗の回数もハッシュも変えない()
    {
        // 失敗の回数を 0 に戻す更新と、ハッシュを作り直す更新も行われる状態にしておく
        var oldHash = PasswordHasher.Hash(Password, iterations: 1000);
        await AssertStopsAtEveryCommand(
            arrange: async () =>
            {
                var user = await Confirmed();
                await LoginWithWrongPassword(user);
                await core.Run<FrostDbContext>(db => db.Users.Where(u => u.UserName == user.Name)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.PasswordHash, oldHash)));

                return user;
            },
            Login,
            async user =>
            {
                Assert.Equal(0, await SessionCount(user));
                Assert.Equal(1, await FailedCount(user));
                Assert.Equal(oldHash, (await Saved(user)).PasswordHash);
            });
    }

    [Fact]
    public async Task ログインを確定する直前に取り消しても_セッションが作られる()
    {
        var user = await Confirmed();

        await core.Cancellation.CancelBeforeCommit(ct => Login(user, ct));

        Assert.Equal(1, await SessionCount(user));
    }

    [Fact]
    public async Task ログインの失敗を数える前に取り消すと_数えない()
    {
        await AssertStopsAtEveryCommand(Confirmed, LoginWithWrongPassword, async user =>
            Assert.Equal(0, await FailedCount(user)));
    }

    [Fact]
    public async Task ログアウトを途中で取り消すと_セッションが残る()
    {
        await AssertStopsAtEveryCommand(LoggedIn, Logout, async session =>
            Assert.Equal(1, await SessionCount(session.User)));
    }

    [Fact]
    public async Task ログアウトを確定する直前に取り消しても_セッションが消える()
    {
        var session = await LoggedIn();

        await core.Cancellation.CancelBeforeCommit(ct => Logout(session, ct));

        Assert.Equal(0, await SessionCount(session.User));
    }

    [Fact]
    public async Task ユーザーの検索を取り消せる()
    {
        await AssertStopsAtEveryCommand(
            core.AddUserAsync,
            (id, ct) => core.Run<AccountService>(s => s.FindUserAsync(id, ct)),
            _ => Task.CompletedTask);
    }

    [Fact]
    public async Task セッションの期限の延長を途中で取り消すと_期限は延びない()
    {
        await AssertStopsAtEveryCommand(LoggedInLongAgo, Authenticate, async session =>
            Assert.True(await NeedsRefresh(session.User)));
    }

    [Fact]
    public async Task セッションの期限の延長を確定する直前に取り消しても_期限が延びる()
    {
        var session = await LoggedInLongAgo();

        await core.Cancellation.CancelBeforeCommit(ct => Authenticate(session, ct));

        Assert.False(await NeedsRefresh(session.User));
    }

    private record TestUser(string Name, string Email);

    private record TestSession(TestUser User, string Token);

    /// <summary>
    /// operation が送る命令を 1 番目から順に 1 つずつ選び、その直前で取り消す。命令がなくなるまで、arrange からくり返す。
    /// 取り消すたびに、処理が止まることと、何も保存されていないこと（assertUnchanged）を確かめる。
    /// </summary>
    private async Task AssertStopsAtEveryCommand<T>(
        Func<Task<T>> arrange, Func<T, CancellationToken, Task> operation, Func<T, Task> assertUnchanged)
    {
        for (var number = 1; ; number++)
        {
            var target = await arrange();
            var canceled = await core.Cancellation.CancelBeforeCommand(number, ct => operation(target, ct));
            if (!canceled)
            {
                Assert.True(number > 1, "命令を 1 つも送らなかった");
                return;
            }

            await assertUnchanged(target);
        }
    }

    private static TestUser NewUser()
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        return new TestUser($"t_{id}", $"t_{id}@example.com");
    }

    private async Task<TestUser> Registered()
    {
        var user = NewUser();
        await Register(user);
        return user;
    }

    private async Task<TestUser> Confirmed()
    {
        var user = await Registered();
        await Confirm(user);
        return user;
    }

    private async Task<TestSession> LoggedIn()
    {
        var user = await Confirmed();
        return new TestSession(user, await Login(user));
    }

    /// <summary>ログインした後、最後に期限を延ばした時刻を 2 時間前に書き換える。次に確かめるときに、期限が延びる。</summary>
    private async Task<TestSession> LoggedInLongAgo()
    {
        var session = await LoggedIn();
        await core.Run<FrostDbContext>(db => db.Sessions.Where(s => s.User.UserName == session.User.Name)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RefreshedAt, DateTimeOffset.UtcNow.AddHours(-2))));

        return session;
    }

    private async Task Register(TestUser user, CancellationToken ct = default)
    {
        var result = await core.Run<AccountService, ServiceResult>(s => s.RegisterAsync(user.Name, user.Email, Password, ct));
        Assert.True(result.Succeeded);
    }

    /// <summary>いちばん新しい確認のメールのトークンで、メールアドレスを確認する。</summary>
    private async Task Confirm(TestUser user, CancellationToken ct = default)
    {
        var token = core.Emails.ConfirmationToken(user.Email);
        Assert.True((await core.Run<AccountService, ServiceResult>(s => s.ConfirmEmailAsync(token, ct))).Succeeded);
    }

    private async Task Resend(TestUser user, CancellationToken ct)
    {
        Assert.True((await core.Run<AccountService, ServiceResult>(s => s.ResendConfirmationAsync(user.Email, ct))).Succeeded);
    }

    private Task<string> Login(TestUser user, CancellationToken ct = default)
    {
        return core.Run<AccountService, string>(async s =>
            (await s.LoginAsync(user.Name, Password, persistent: false, ct)).Value);
    }

    private async Task LoginWithWrongPassword(TestUser user, CancellationToken ct = default)
    {
        var result = await core.Run<AccountService, ServiceResult<string>>(s =>
            s.LoginAsync(user.Name, "wrong password!", persistent: false, ct));

        Assert.Equal("invalid_credentials", Assert.Single(result.Errors).Code);
    }

    private Task Logout(TestSession session, CancellationToken ct)
    {
        return core.Run<AccountService>(s => s.LogoutAsync(session.Token, ct));
    }

    private async Task Authenticate(TestSession session, CancellationToken ct)
    {
        var (_, extended) = await core.Run<SessionAuthenticator, (Session?, bool)>(s => s.AuthenticateAsync(session.Token, ct));
        Assert.True(extended);
    }

    private Task<User> Saved(TestUser user)
    {
        return core.Run<FrostDbContext, User>(db => db.Users.SingleAsync(u => u.UserName == user.Name));
    }

    private Task<int> SessionCount(TestUser user)
    {
        return core.Run<FrostDbContext, int>(db => db.Sessions.CountAsync(s => s.User.UserName == user.Name));
    }

    private Task<int> FailedCount(TestUser user)
    {
        return core.Run<FrostDbContext, int>(db =>
            db.LoginLockouts.Where(f => f.User.UserName == user.Name).Select(f => f.FailedCount).SingleAsync());
    }

    private Task<bool> NeedsRefresh(TestUser user)
    {
        var limit = DateTimeOffset.UtcNow - SessionLogic.RefreshInterval;
        return core.Run<FrostDbContext, bool>(db =>
            db.Sessions.AnyAsync(s => s.User.UserName == user.Name && s.RefreshedAt <= limit));
    }
}
