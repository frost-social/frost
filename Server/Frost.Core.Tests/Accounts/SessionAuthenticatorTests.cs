using System.Data.Common;
using Frost.Core.Accounts;
using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Frost.Core.Tests.Accounts;

/// <summary>
/// ログイン状態の確かめ（SessionAuthenticator）とログアウトを、入口を通さずに呼んで確かめる。
/// 設計は login.md にある。
/// </summary>
[Collection(CoreCollection.Name)]
public class SessionAuthenticatorTests(CoreFixture core)
{
    [Fact]
    public async Task 作ったセッションは見つかり_消すと見つからない()
    {
        var (userId, token) = await NewSession(persistent: true);

        var (session, extended) = await Find(token);
        Assert.Equal(userId, session!.UserId);
        Assert.True(session.Persistent);
        Assert.False(extended);

        await core.Run<AccountService>(s => s.LogoutAsync(token));
        Assert.Null((await Find(token)).Session);
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("")]
    [InlineData(null)]
    public async Task 違うトークンでは見つからない(string? token)
    {
        Assert.Equal((null, false), await Find(token));
    }

    [Fact]
    public async Task 期限の切れたセッションは見つからない()
    {
        var (userId, token) = await NewSession(persistent: false);
        await SetSession(userId, s => s.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));

        Assert.Null((await Find(token)).Session);
    }

    [Fact]
    public async Task 前に延ばしてから1時間たっていれば_期限を延ばす()
    {
        var (userId, token) = await NewSession(persistent: false);
        var old = DateTimeOffset.UtcNow.AddHours(-2);
        await SetSession(userId, s => s
            .SetProperty(x => x.RefreshedAt, old)
            .SetProperty(x => x.ExpiresAt, old + SessionLogic.Lifetime));

        var (session, extended) = await Find(token);

        Assert.True(extended);
        Assert.True(session!.ExpiresAt > DateTimeOffset.UtcNow.AddDays(29));
        var saved = await SavedSession(userId);
        Assert.Equal(session.ExpiresAt, saved.ExpiresAt, TimeSpan.FromMilliseconds(1));

        // すぐにもう一度探しても、期限は延ばさない
        // ・延ばしたばかりで、RefreshInterval（1 時間）がたっていない
        Assert.False((await Find(token)).Extended);
    }

    [Fact]
    public async Task 期限を延ばすのと同時にログアウトされたら_ログインしていないものとして扱う()
    {
        var (userId, token) = await NewSession(persistent: false);
        await SetSession(userId, s => s.SetProperty(x => x.RefreshedAt, DateTimeOffset.UtcNow.AddHours(-2)));

        // セッションを探した後、期限を延ばす直前に、ほかの要求がログアウトした状態を作る
        var options = new DbContextOptionsBuilder<FrostDbContext>();
        FrostDbContext.Configure(options, TestDatabase.ConnectionString(CoreFixture.DatabaseName));
        options.AddInterceptors(new BeforeUpdate(() => core.Run<AccountService>(s => s.LogoutAsync(token))));
        await using var db = new FrostDbContext(options.Options);

        var authenticator = new SessionAuthenticator(
            db, new SessionLogic(db, TimeProvider.System), NullLogger<SessionAuthenticator>.Instance);

        var result = await authenticator.AuthenticateAsync(token);

        Assert.Equal((null, false), result);
    }

    [Fact]
    public async Task 期限を延ばすときにロックを待つ上限に達したら_延ばさずに_ログイン中として返す()
    {
        var (userId, token) = await NewSession(persistent: false);
        await SetSession(userId, s => s.SetProperty(x => x.RefreshedAt, DateTimeOffset.UtcNow.AddHours(-2)));
        var before = await SavedSession(userId);

        await using var scope = core.Services.CreateAsyncScope();
        (Session? Session, bool Extended) result = default;
        var logs = await core.Logs.During(async () =>
        {
            await using var other = await OtherTransaction.BeginAsync(CoreFixture.DatabaseName);
            await other.ExecuteAsync("SELECT 1 FROM sessions WHERE user_id = $1 FOR UPDATE", userId);
            result = await scope.ServiceProvider.GetRequiredService<SessionAuthenticator>().AuthenticateAsync(token);
        });

        Assert.Equal(userId, result.Session!.UserId);
        Assert.False(result.Extended);
        Assert.Equal(before.ExpiresAt, result.Session.ExpiresAt);
        Assert.Equal(before.ExpiresAt, (await SavedSession(userId)).ExpiresAt);

        var log = Assert.Single(logs);
        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.Contains(userId.ToString(), log.Message);

        // 期限を延ばせなかった後も、同じ要求の中で、同じ FrostDbContext を使って更新できる
        var db = scope.ServiceProvider.GetRequiredService<FrostDbContext>();
        (await db.Users.SingleAsync(u => u.Id == userId)).Bio = "changed";
        Assert.Equal(1, await db.SaveChangesAsync());

        // ロックが外れた後の要求では、期限を延ばす
        Assert.True((await Find(token)).Extended);
    }

    private Task<(Session? Session, bool Extended)> Find(string? token)
    {
        return core.Run<SessionAuthenticator, (Session?, bool)>(s => s.AuthenticateAsync(token));
    }

    /// <summary>確認済みのユーザーを 1 人保存し、ログインしてセッションを作る。</summary>
    private async Task<(Guid UserId, string Token)> NewSession(bool persistent)
    {
        const string password = "correct horse battery";
        var id = Guid.NewGuid().ToString("N")[..12];
        var userId = await core.Run<FrostDbContext, Guid>(async db =>
        {
            var user = new User
            {
                UserName = $"t_{id}",
                NormalizedUserName = $"t_{id}",
                Email = $"t_{id}@example.com",
                NormalizedEmail = $"t_{id}@example.com",
                PasswordHash = PasswordHasher.Hash(password),
                EmailConfirmed = true,
                CreatedAt = DateTimeOffset.UtcNow,
            };

            db.Users.Add(user);
            db.LoginLockouts.Add(new LoginLockout { User = user });
            await db.SaveChangesAsync();
            return user.Id;
        });

        var login = await core.Run<AccountService, Frost.Core.Common.ServiceResult<string>>(s =>
            s.LoginAsync($"t_{id}", password, persistent));

        return (userId, login.Value);
    }

    private Task<Session> SavedSession(Guid userId)
    {
        return core.Run<FrostDbContext, Session>(db => db.Sessions.SingleAsync(s => s.UserId == userId));
    }

    private Task SetSession(
        Guid userId, Action<Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<Session>> setters)
    {
        return core.Run<FrostDbContext>(async db =>
            Assert.Equal(1, await db.Sessions.Where(s => s.UserId == userId).ExecuteUpdateAsync(setters)));
    }

    /// <summary>データベースを書き換える直前に、渡された操作を行う。</summary>
    private class BeforeUpdate(Func<Task> action) : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            await action();
            return result;
        }
    }
}
