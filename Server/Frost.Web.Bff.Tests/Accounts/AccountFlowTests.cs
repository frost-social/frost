using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Frost.Core.Accounts;
using Frost.Core.Database;
using Frost.Web.Bff.Tests.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Frost.Web.Bff.Tests.Accounts;

/// <summary>
/// アカウントの API を、登録からログアウトまで、HTTP で呼んで確かめる。
/// テストどうしがぶつからないよう、テストごとに別のユーザーを作る。
/// 設計は account.md、email-confirmation.md、login.md にある。
/// </summary>
public partial class AccountFlowTests(FrostAppFactory factory) : IClassFixture<FrostAppFactory>
{
    private const string Password = "correct horse battery";

    [Fact]
    public async Task 登録して確認したあと_ログインし_自分の情報を取り_ログアウトできる()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();

        var register = await Register(client, userName, email);
        Assert.Equal(HttpStatusCode.NoContent, register.StatusCode);

        // 確認する前は、パスワードが正しくてもログインできない
        var beforeConfirm = await Login(client, userName);
        await AssertProblem(beforeConfirm, HttpStatusCode.Forbidden, "email_not_confirmed");

        var token = ConfirmationToken(email);
        var confirm = await client.PostAsJsonAsync("/web/account/confirm-email", new { token });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);

        // ログインする前は、自分の情報を取れない
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/web/account/me")).StatusCode);

        // メールアドレスでもログインできる
        var login = await Login(client, email);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), c => c.StartsWith("frost_session="));

        var me = await client.GetAsync("/web/account/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(userName, body.GetProperty("userName").GetString());
        Assert.True(Guid.TryParse(body.GetProperty("id").GetString(), out _));

        var logout = await client.PostAsync("/web/account/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/web/account/me")).StatusCode);
    }

    [Fact]
    public async Task 同じユーザー名では登録できない()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        Assert.Equal(HttpStatusCode.NoContent, (await Register(client, userName, email)).StatusCode);

        var again = await Register(client, userName, "other_" + email);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task 入力が誤っていると_入力欄ごとの誤りを返す()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/web/account/register",
            new { userName = NewUser().UserName, email = "user@example.com", password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("errors").TryGetProperty("password", out _));
    }

    [Fact]
    public async Task 誤りのある入力欄が複数あれば_すべてを一度に返す()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        Assert.Equal(HttpStatusCode.NoContent, (await Register(client, userName, email)).StatusCode);

        // ユーザー名は重複、メールアドレスは形の誤り、パスワードは短い
        var response = await client.PostAsJsonAsync("/web/account/register",
            new { userName = userName.ToUpperInvariant(), email = "not-an-email", password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("userName", out _));
        Assert.True(errors.TryGetProperty("email", out _));
        Assert.True(errors.TryGetProperty("password", out _));
    }

    [Fact]
    public async Task 大文字と小文字が違うだけのメールアドレスでは登録できない()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        Assert.Equal(HttpStatusCode.NoContent, (await Register(client, userName, email)).StatusCode);

        var again = await Register(client, NewUser().UserName, email.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        var errors = (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("email", out _));
    }

    [Fact]
    public async Task 続けて5回失敗すると_正しいパスワードでもログインできない()
    {
        var client = factory.CreateClient();
        var (userName, email) = await RegisterConfirmed(client);

        for (var i = 1; i <= 4; i++)
            await AssertProblem(await LoginWith(client, userName, "wrong password!"), HttpStatusCode.Unauthorized, "invalid_credentials");
        await AssertProblem(await LoginWith(client, userName, "wrong password!"), HttpStatusCode.TooManyRequests, "locked_out");

        await AssertProblem(await Login(client, email), HttpStatusCode.TooManyRequests, "locked_out");
    }

    [Fact]
    public async Task ログアウトしたセッションの_Cookie_は使えない()
    {
        var client = factory.CreateClient(new() { HandleCookies = false });
        var (userName, _) = await RegisterConfirmed(client);

        var login = await Login(client, userName);
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("frost_session=")).Split(';')[0];

        Assert.Equal(HttpStatusCode.OK, (await SendWithCookie(client, HttpMethod.Get, "/web/account/me", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendWithCookie(client, HttpMethod.Post, "/web/account/logout", cookie)).StatusCode);

        // Cookie を消さずに持っていても、サーバーのセッションが消えているので使えない
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendWithCookie(client, HttpMethod.Get, "/web/account/me", cookie)).StatusCode);
    }

    [Fact]
    public async Task ログインしたままにしないときは_Cookie_に期限を付けない()
    {
        var client = factory.CreateClient(new() { HandleCookies = false });
        var (userName, _) = await RegisterConfirmed(client);

        var session = await client.PostAsJsonAsync("/web/account/login",
            new { userNameOrEmail = userName, password = Password, rememberMe = false });
        var remembered = await client.PostAsJsonAsync("/web/account/login",
            new { userNameOrEmail = userName, password = Password, rememberMe = true });

        var sessionCookie = session.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("frost_session="));
        var rememberedCookie = remembered.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("frost_session="));
        Assert.DoesNotContain("max-age", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=2592000", rememberedCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", rememberedCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", rememberedCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task セッションの期限が延びたら_ログインしたままのときだけ_Cookie_も渡し直す(bool rememberMe)
    {
        var client = factory.CreateClient(new() { HandleCookies = false });
        var (userName, _) = await RegisterConfirmed(client);
        var login = await client.PostAsJsonAsync("/web/account/login",
            new { userNameOrEmail = userName, password = Password, rememberMe });
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("frost_session=")).Split(';')[0];

        // 延ばしてから 1 時間たっていなければ、渡し直さない
        var soon = await SendWithCookie(client, HttpMethod.Get, "/web/account/me", cookie);
        Assert.Equal(HttpStatusCode.OK, soon.StatusCode);
        Assert.False(soon.Headers.Contains("Set-Cookie"));

        await MakeSessionOld(userName);
        var later = await SendWithCookie(client, HttpMethod.Get, "/web/account/me", cookie);

        Assert.Equal(HttpStatusCode.OK, later.StatusCode);
        Assert.Equal(rememberMe, later.Headers.Contains("Set-Cookie"));
        if (rememberMe)
        {
            var renewed = later.Headers.GetValues("Set-Cookie").Single();
            Assert.StartsWith(cookie + ";", renewed);
            Assert.Contains("max-age=2592000", renewed, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task 期限の延びる要求でログアウトしても_Cookie_は消える()
    {
        var client = factory.CreateClient(new() { HandleCookies = false });
        var (userName, _) = await RegisterConfirmed(client);
        var login = await client.PostAsJsonAsync("/web/account/login",
            new { userNameOrEmail = userName, password = Password, rememberMe = true });
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("frost_session=")).Split(';')[0];
        await MakeSessionOld(userName);

        var logout = await SendWithCookie(client, HttpMethod.Post, "/web/account/logout", cookie);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.StartsWith("frost_session=;", logout.Headers.GetValues("Set-Cookie").Last());
    }

    [Fact]
    public async Task 期限を延ばすのと同時にログアウトされたら_ログインしていないものとして扱う()
    {
        var client = factory.CreateClient(new() { HandleCookies = false });
        var (userName, _) = await RegisterConfirmed(client);
        var login = await Login(client, userName);
        var token = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("frost_session="))
            .Split(';')[0]["frost_session=".Length..];
        await MakeSessionOld(userName);

        // セッションを探した後、期限を延ばす直前に、ほかの要求がログアウトした状態を作る
        var options = new DbContextOptionsBuilder<FrostDbContext>();
        FrostDbContext.Configure(options, TestDatabase.ConnectionString);
        options.AddInterceptors(new LogoutBeforeUpdate(client, $"frost_session={token}"));
        await using var db = new FrostDbContext(options.Options);

        var (session, extended) = await new SessionService(db, TimeProvider.System).FindAsync(token);

        Assert.Null(session);
        Assert.False(extended);
    }

    [Fact]
    public async Task メールを送れなくても登録は成功し_後から送り直せる()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        factory.Emails.SetFailing(email, true);

        Assert.Equal(HttpStatusCode.NoContent, (await Register(client, userName, email)).StatusCode);
        Assert.Null(factory.Emails.LatestTo(email));
        // 送り直しも失敗を伝えない。アカウントがあることが分かってしまうため
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/web/account/resend-confirmation", new { email })).StatusCode);

        factory.Emails.SetFailing(email, false);
        await client.PostAsJsonAsync("/web/account/resend-confirmation", new { email });
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/web/account/confirm-email", new { token = ConfirmationToken(email) })).StatusCode);
    }

    [Fact]
    public async Task 送り直したら_前のトークンは使えない()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        await Register(client, userName, email);
        var oldToken = ConfirmationToken(email);

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/web/account/resend-confirmation", new { email })).StatusCode);
        var newToken = ConfirmationToken(email);
        Assert.NotEqual(oldToken, newToken);

        await AssertProblem(
            await client.PostAsJsonAsync("/web/account/confirm-email", new { token = oldToken }),
            HttpStatusCode.BadRequest, "invalid_token");
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/web/account/confirm-email", new { token = newToken })).StatusCode);
    }

    [Fact]
    public async Task 確認のリンクは_期限までなら_もう一度開いても誤りにならない()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        await Register(client, userName, email);
        var token = ConfirmationToken(email);

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/web/account/confirm-email", new { token })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/web/account/confirm-email", new { token })).StatusCode);
    }

    [Fact]
    public async Task 期限の切れたトークンではメールアドレスを確認できない()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        await Register(client, userName, email);
        var token = ConfirmationToken(email);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FrostDbContext>();
            await db.EmailConfirmations.Where(c => c.User.Email == email)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }

        await AssertProblem(
            await client.PostAsJsonAsync("/web/account/confirm-email", new { token }),
            HttpStatusCode.BadRequest, "invalid_token");
        await AssertProblem(await Login(client, userName), HttpStatusCode.Forbidden, "email_not_confirmed");
    }

    [Fact]
    public async Task 違うトークンではメールアドレスを確認できない()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        await Register(client, userName, email);

        var confirm = await client.PostAsJsonAsync("/web/account/confirm-email", new { token = "wrong" });

        await AssertProblem(confirm, HttpStatusCode.BadRequest, "invalid_token");
    }

    [Fact]
    public async Task 違うパスワードではログインできない()
    {
        var client = factory.CreateClient();
        var (userName, _) = await RegisterConfirmed(client);

        var login = await LoginWith(client, userName, "wrong password!");

        await AssertProblem(login, HttpStatusCode.Unauthorized, "invalid_credentials");
    }

    private static (string UserName, string Email) NewUser()
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        return ($"t_{id}", $"t_{id}@example.com");
    }

    private static Task<HttpResponseMessage> Register(HttpClient client, string userName, string email)
    {
        return client.PostAsJsonAsync("/web/account/register", new { userName, email, password = Password });
    }

    private static Task<HttpResponseMessage> Login(HttpClient client, string userNameOrEmail)
    {
        return LoginWith(client, userNameOrEmail, Password);
    }

    private static Task<HttpResponseMessage> LoginWith(HttpClient client, string userNameOrEmail, string password)
    {
        return client.PostAsJsonAsync("/web/account/login", new { userNameOrEmail, password, rememberMe = false });
    }

    /// <summary>登録して、メールアドレスの確認まで済ませる。</summary>
    private async Task<(string UserName, string Email)> RegisterConfirmed(HttpClient client)
    {
        var (userName, email) = NewUser();
        Assert.Equal(HttpStatusCode.NoContent, (await Register(client, userName, email)).StatusCode);
        var token = ConfirmationToken(email);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/web/account/confirm-email", new { token })).StatusCode);
        return (userName, email);
    }

    private static Task<HttpResponseMessage> SendWithCookie(HttpClient client, HttpMethod method, string path, string cookie)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", cookie);
        return client.SendAsync(request);
    }

    /// <summary>期限を前に延ばしてから 2 時間たったことにする。</summary>
    private async Task MakeSessionOld(string userName)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FrostDbContext>();
        var updated = await db.Sessions.Where(s => s.User.UserName == userName)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RefreshedAt, DateTimeOffset.UtcNow.AddHours(-2)));
        Assert.Equal(1, updated);
    }

    /// <summary>データベースを書き換える直前に、ログアウトの API を呼ぶ。</summary>
    private class LogoutBeforeUpdate(HttpClient client, string cookie) : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            var logout = await SendWithCookie(client, HttpMethod.Post, "/web/account/logout", cookie);
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
            return result;
        }
    }

    /// <summary>確認のメールに載ったリンクから、トークンを取り出す。</summary>
    private string ConfirmationToken(string email)
    {
        var mail = factory.Emails.LatestTo(email) ?? throw new Xunit.Sdk.XunitException($"{email} に確認のメールが送られていない");
        var link = ConfirmLinkPattern().Match(mail.Body);
        Assert.True(link.Success, "確認のメールに、確認のリンクがない");

        var query = QueryHelpers.ParseQuery(new Uri(link.Value).Query);
        return query["token"].ToString();
    }

    private static async Task AssertProblem(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, body.GetProperty("code").GetString());
    }

    [GeneratedRegex(@"https?://\S+/confirm-email\?\S+")]
    private static partial Regex ConfirmLinkPattern();
}
