using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Frost.Core.Database;
using Frost.Core.Tests.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Frost.Core.Tests.Database;

/// <summary>
/// 起動するときの準備（DatabaseWarmup）が、データベースを検索し、失敗しても例外を投げないかを確かめる。
/// 答えが返らないときのテストは、上限まで実際に待つので、5 秒ほどかかる。
/// </summary>
[Collection(CoreCollection.Name)]
public class DatabaseWarmupTests(CoreFixture core)
{
    [Fact]
    public async Task データベースを1回検索し_ログに何も出さない()
    {
        var count = 0;
        var logs = await core.Logs.During(() => core.Commands.InterruptDuring("users", Count, Warmup));

        Assert.Equal(1, count);
        Assert.Empty(logs);

        Task Count()
        {
            count++;
            return Task.CompletedTask;
        }

        Task Warmup()
        {
            return core.Services.GetRequiredService<DatabaseWarmup>().RunAsync();
        }
    }

    [Fact]
    public async Task データベースにつながらなければ_警告のログに残して終わる()
    {
        var (log, _) = await RunWith("Host=127.0.0.1;Port=1;Database=none;Username=none");

        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.IsType<SocketException>(log.Exception?.GetBaseException());
    }

    [Fact]
    public async Task テーブルがなければ_警告のログに残して終わる()
    {
        // postgres は、PostgreSQL にはじめからあるデータベースで、Frost のテーブルはない
        var (log, _) = await RunWith(TestDatabase.ConnectionString("postgres"));

        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.Equal(PostgresErrorCodes.UndefinedTable, Assert.IsType<PostgresException>(log.Exception).SqlState);
    }

    [Fact]
    public async Task つながるのに答えが返らなければ_5秒ほどで待つのをやめる()
    {
        // 接続は受け付けるが、何も返さない相手を作る
        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;

        var (log, elapsed) = await RunWith($"Host=127.0.0.1;Port={port};Database=none;Username=none");

        Assert.Equal(LogLevel.Warning, log.Level);
        Assert.IsType<TimeoutException>(log.Exception);
        Assert.InRange(elapsed, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(10));
    }

    /// <summary>接続先を変えて準備を行い、出たログと、かかった時間を返す。ログが 1 つでなければ、テストを失敗にする。</summary>
    private static async Task<(CapturingLogs.Line Log, TimeSpan Elapsed)> RunWith(string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Frost"] = connectionString })
            .Build();

        var logs = new CapturingLogs();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(logs));
        services.AddFrostCore(configuration);
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var warmup = provider.GetRequiredService<DatabaseWarmup>();
        var watch = Stopwatch.StartNew();
        var lines = await logs.During(warmup.RunAsync);
        return (Assert.Single(lines), watch.Elapsed);
    }
}
