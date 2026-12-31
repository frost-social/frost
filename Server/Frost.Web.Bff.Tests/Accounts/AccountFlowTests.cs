using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Frost.Core.Database;
using Frost.Web.Bff.Tests.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Frost.Web.Bff.Tests.Accounts;

/// <summary>
/// アカウントの API を HTTP で呼び、入口にしかないこと（API と処理のつながり、状態コード、Cookie、ログインの要る API）を確かめる。
/// 処理の中身は、Frost.Core.Tests で、サービスを直接呼んで確かめる。
/// テストどうしがぶつからないよう、テストごとに別のユーザーを作る。
/// 設計は account.md、email-confirmation.md、login.md にある。
/// </summary>
[Collection(BffCollection.Name)]
public class AccountFlowTests(FrostAppFactory factory)
{
    private const string Password = "correct horse battery";

    [Fact]
    public async Task 登録して確認したあと_ログインし_自分の情報を取り_ログアウトできる()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();

        var register = await Register(client, userName, email);
        Assert.Equal(HttpStatusCode.NoContent, register.StatusCode);

        var resend = await client.PostAsJsonAsync("/web/account/resend-confirmation", new { email });
        Assert.Equal(HttpStatusCode.NoContent, resend.StatusCode);

        var token = factory.Emails.ConfirmationToken(email);
        var confirm = await client.PostAsJsonAsync("/web/account/confirm-email", new { token });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);

        // ログインする前は、自分の情報を取れない
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/web/account/me")).StatusCode);

        var login = await Login(client, userName);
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
    public async Task ログインしていなければ_ログアウトも_401になる()
    {
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/web/account/logout", null)).StatusCode);
    }

    [Fact]
    public async Task 登録の入力のエラーは_400で_errors_の一覧にすべて並べる()
    {
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/web/account/register",
            new { userName = NewUser().UserName, email = "not-an-email", password = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(400, body.GetProperty("status").GetInt32());

        var errors = body.GetProperty("errors").EnumerateArray().ToList();
        Assert.Equal(2, errors.Count);

        var email = errors.Single(e => e.GetProperty("field").GetString() == "email");
        Assert.Equal("invalid_format", email.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(email.GetProperty("message").GetString()));
        Assert.False(email.TryGetProperty("details", out _));

        var password = errors.Single(e => e.GetProperty("field").GetString() == "password");
        Assert.Equal("invalid_length", password.GetProperty("code").GetString());
        Assert.Equal(10, password.GetProperty("details").GetProperty("min").GetInt32());
        Assert.Equal(1024, password.GetProperty("details").GetProperty("max").GetInt32());
    }

    [Fact]
    public async Task 確認とログインのエラーは_code_ごとの状態コードで返す()
    {
        var client = factory.CreateClient();
        var (userName, email) = NewUser();
        await Register(client, userName, email);

        await AssertProblem(await client.PostAsJsonAsync("/web/account/confirm-email", new { token = "wrong" }),
            HttpStatusCode.BadRequest, "invalid_token");

        await AssertProblem(await Login(client, userName), HttpStatusCode.Forbidden, "email_not_confirmed");

        for (var i = 1; i <= 4; i++)
        {
            await AssertProblem(await LoginWith(client, userName, "wrong password!"), HttpStatusCode.Unauthorized, "invalid_credentials");
        }

        await AssertProblem(await LoginWith(client, userName, "wrong password!"), HttpStatusCode.TooManyRequests, "locked_out");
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

        // Cookie を消さずに持っていても使えない
        // ・ログアウトしたときに、サーバーのセッションが消えている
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
        var token = factory.Emails.ConfirmationToken(email);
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

    /// <summary>最後に期限を延ばした時刻を、2 時間前に書き換える。次の要求で、期限が延びる。</summary>
    private async Task MakeSessionOld(string userName)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FrostDbContext>();
        var updated = await db.Sessions.Where(s => s.User.UserName == userName)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RefreshedAt, DateTimeOffset.UtcNow.AddHours(-2)));

        Assert.Equal(1, updated);
    }

    /// <summary>状態コードと、errors に code のエラーが 1 つだけあることを確かめる。そのエラーに message があり、field がないことも確かめる。</summary>
    private static async Task AssertProblem(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var error = Assert.Single(body.GetProperty("errors").EnumerateArray().ToList());
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(error.GetProperty("message").GetString()));
        Assert.False(error.TryGetProperty("field", out _));
    }
}
