using System.Net;
using System.Net.Http.Json;
using Frost.Core.Tests.Testing;
using Frost.Web.Bff.Tests.Testing;

namespace Frost.Web.Bff.Tests.Accounts;

/// <summary>
/// 要求の途中で利用者の接続が切れたら、データベースで待っている命令も止まるかを、API ごとに確かめる。
/// 入口が、要求の CancellationToken をサービスに渡し忘れると、命令はロックを待つ上限（5 秒）まで残る。
/// 設計は server-architecture.md にある。
/// </summary>
[Collection(BffCollection.Name)]
public class RequestAbortedTests(FrostAppFactory factory)
{
    private const string Password = "correct horse battery";

    [Theory]
    [InlineData("register", "users")]
    [InlineData("confirm-email", "email_confirmations")]
    [InlineData("resend-confirmation", "users")]
    [InlineData("login", "users")]
    public async Task ログインの要らない_API_は_接続が切れると命令も止まる(string api, string table)
    {
        // どの API も、検索がロックを待つところで止まるので、本文は形が合っていればよい
        var body = new
        {
            userName = "aborted_user",
            email = "aborted_user@example.com",
            password = Password,
            token = "token",
            userNameOrEmail = "aborted_user",
            rememberMe = false,
        };

        await AssertStops($"LOCK TABLE {table} IN ACCESS EXCLUSIVE MODE", (client, ct) =>
            client.PostAsJsonAsync($"/web/account/{api}", body, ct), factory.CreateClient());
    }

    [Fact]
    public async Task ログイン状態を確かめているときに_接続が切れると命令も止まる()
    {
        await AssertStops("LOCK TABLE sessions IN ACCESS EXCLUSIVE MODE", (client, ct) =>
            client.GetAsync("/web/account/me", ct), await LoggedInClient());
    }

    [Fact]
    public async Task 自分の情報を取るときに_接続が切れると命令も止まる()
    {
        // ログイン状態は sessions だけで確かめるので、users をロックすると、その後の検索で待つ
        await AssertStops("LOCK TABLE users IN ACCESS EXCLUSIVE MODE", (client, ct) =>
            client.GetAsync("/web/account/me", ct), await LoggedInClient());
    }

    [Fact]
    public async Task ログアウトするときに_接続が切れると命令も止まる()
    {
        // 検索は通し、削除だけを待たせる
        await AssertStops("LOCK TABLE sessions IN SHARE MODE", (client, ct) =>
            client.PostAsync("/web/account/logout", null, ct), await LoggedInClient());
    }

    /// <summary>ほかの接続が lockTable でロックしているあいだに要求を送り、待ち始めたら接続を切る。命令がすぐに止まることを確かめる。</summary>
    private static async Task AssertStops(
        string lockTable, Func<HttpClient, CancellationToken, Task<HttpResponseMessage>> send, HttpClient client)
    {
        using var source = new CancellationTokenSource();
        await using var other = await OtherTransaction.BeginAsync(FrostAppFactory.DatabaseName);
        await other.ExecuteAsync(lockTable);

        var running = send(client, source.Token);
        await other.WaitUntilBlockingAsync();
        await source.CancelAsync();

        // 命令が止まったことを、要求が終わるのを待つ前に確かめる
        // ・テスト用のサーバーでは、接続を切っても、サーバーの処理が終わるまで running は終わらない
        // ・先に running を待つと、ロックを待つ上限に達して終わったときも、命令が止まったように見える
        await other.WaitUntilNotBlockingAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }

    /// <summary>登録してログインまで済ませた、Cookie を持つ HttpClient を作る。</summary>
    private async Task<HttpClient> LoggedInClient()
    {
        var client = factory.CreateClient();
        var id = Guid.NewGuid().ToString("N")[..12];
        var (userName, email) = ($"t_{id}", $"t_{id}@example.com");

        await Post("register", new { userName, email, password = Password });
        await Post("confirm-email", new { token = factory.Emails.ConfirmationToken(email) });
        await Post("login", new { userNameOrEmail = userName, password = Password, rememberMe = false });
        return client;

        async Task Post(string api, object body)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync($"/web/account/{api}", body)).StatusCode);
        }
    }
}
