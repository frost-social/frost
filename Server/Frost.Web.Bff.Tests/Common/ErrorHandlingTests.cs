using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Frost.Core.Database;
using Frost.Web.Bff.Tests.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Frost.Web.Bff.Tests.Common;

/// <summary>
/// サービスの結果が返らないエラーも、errors の一覧の形で返るかを確かめる。
/// 設計は server-architecture.md にある。
/// </summary>
[Collection(BffCollection.Name)]
public class ErrorHandlingTests(FrostAppFactory factory)
{
    [Fact]
    public async Task ログインの要る_API_をログインせずに呼ぶと_401_の_unauthenticated()
    {
        var response = await factory.CreateClient().GetAsync("/web/account/me");

        await AssertError(response, HttpStatusCode.Unauthorized, "unauthenticated");
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    public async Task 要求の_JSON_が壊れていると_400_の_invalid_request(string body)
    {
        var response = await factory.CreateClient().PostAsync("/web/account/register",
            new StringContent(body, Encoding.UTF8, "application/json"));

        await AssertError(response, HttpStatusCode.BadRequest, "invalid_request");
    }

    [Fact]
    public async Task ない_URL_を呼ぶと_404_の_not_found()
    {
        var response = await factory.CreateClient().GetAsync("/web/no-such-api");

        await AssertError(response, HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task 予期しない例外は_500_の_internal_error_で_例外の中身を返さない()
    {
        // データベースにつながらない設定にして、例外を起こす
        var client = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<FrostDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<FrostDbContext>>();
            services.AddDbContext<FrostDbContext>(o =>
                FrostDbContext.Configure(o, "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2"));
        })).CreateClient();

        var response = await client.PostAsJsonAsync("/web/account/login",
            new { userNameOrEmail = "frost_user", password = "correct horse battery", rememberMe = false });

        var text = await AssertError(response, HttpStatusCode.InternalServerError, "internal_error");
        Assert.DoesNotContain("127.0.0.1", text);
        Assert.DoesNotContain("Exception", text);
    }

    [Fact]
    public async Task 競合し続けたら_500_の_internal_error_で_エラーとしてログに出す()
    {
        var user = await RegisterConfirmed();

        // 何度やり直しても、保存の途中で、行の版が違ったことにする
        var errors = new ErrorLogs();
        var client = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddLogging(l => l.AddProvider(errors));
            services.ConfigureDbContext<FrostDbContext>(o => o.AddInterceptors(new ConflictOn("INSERT INTO sessions")));
        })).CreateClient();

        var response = await client.PostAsJsonAsync("/web/account/login",
            new { userNameOrEmail = user, password = Password, rememberMe = false });

        await AssertError(response, HttpStatusCode.InternalServerError, "internal_error");
        Assert.Single(errors.Exceptions, e => e is DbUpdateConcurrencyException);
    }

    private const string Password = "correct horse battery";

    /// <summary>確認まで済ませたユーザーを作り、ユーザー名を返す。</summary>
    private async Task<string> RegisterConfirmed()
    {
        var client = factory.CreateClient();
        var id = Guid.NewGuid().ToString("N")[..12];
        var (userName, email) = ($"t_{id}", $"t_{id}@example.com");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/web/account/register",
            new { userName, email, password = Password })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/web/account/confirm-email",
            new { token = factory.Emails.ConfirmationToken(email) })).StatusCode);

        return userName;
    }

    /// <summary>決めた文字列を含む命令を、行の版が違ったときと同じ例外にする。</summary>
    private class ConflictOn(string text) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            if (command.CommandText.Contains(text, StringComparison.Ordinal))
            {
                throw new DbUpdateConcurrencyException("テストのための競合。");
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>例外の付いた、エラーのログの例外をためておく。</summary>
    private sealed class ErrorLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<Exception> Exceptions { get; } = new();

        public ILogger CreateLogger(string categoryName)
        {
            return this;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel level)
        {
            return level >= LogLevel.Error;
        }

        public void Log<TState>(
            LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level) && exception is not null) Exceptions.Enqueue(exception);
        }

        public void Dispose()
        {
        }
    }

    /// <summary>状態コードと、errors に code のエラーが 1 つだけあることを確かめ、返事の本文を返す。</summary>
    private static async Task<string> AssertError(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var text = await response.Content.ReadAsStringAsync();
        var error = Assert.Single(JsonDocument.Parse(text).RootElement.GetProperty("errors").EnumerateArray().ToList());
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(error.GetProperty("message").GetString()));

        return text;
    }
}
