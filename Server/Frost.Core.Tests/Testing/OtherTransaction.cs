using System.Diagnostics;
using Npgsql;

namespace Frost.Core.Tests.Testing;

/// <summary>
/// ほかの要求の代わりに、別の接続でトランザクションを始めて SQL を送る。行をロックしたままにしたり、決めた時点で確定したりするのに使う。
/// CommitAsync を呼ばずに破棄すると、更新は取り消され、ロックも外れる。
/// Frost.Web.Bff.Tests でも、このファイルをそのまま使う。
/// </summary>
public sealed class OtherTransaction : IAsyncDisposable
{
    private readonly NpgsqlConnection connection;
    private readonly NpgsqlTransaction transaction;

    private OtherTransaction(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        this.connection = connection;
        this.transaction = transaction;
    }

    public static async Task<OtherTransaction> BeginAsync(string database)
    {
        var connection = new NpgsqlConnection(TestDatabase.ConnectionString(database));
        await connection.OpenAsync();
        return new OtherTransaction(connection, await connection.BeginTransactionAsync());
    }

    /// <summary>SQL を 1 つ送る。値は、$1 から順に渡す。</summary>
    public async Task ExecuteAsync(string sql, params object[] values)
    {
        await using var command = NewCommand(sql, values);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>ほかの接続が、この接続のロックを待ち始めるまで待つ。</summary>
    public Task WaitUntilBlockingAsync()
    {
        return WaitUntilAsync(blocking: true, TimeSpan.FromSeconds(10), "ほかの接続が、ロックを待ち始めない");
    }

    /// <summary>
    /// ほかの接続が、この接続のロックを待つのをやめるまで待つ。
    /// 待つのは 2 秒まで。ロックを待つ上限（5 秒）に達してやめたときは、間に合わずに、テストを失敗にする。
    /// </summary>
    public Task WaitUntilNotBlockingAsync()
    {
        return WaitUntilAsync(blocking: false, TimeSpan.FromSeconds(2), "ほかの接続が、ロックを待つのをやめない");
    }

    public Task CommitAsync()
    {
        return transaction.CommitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        await connection.DisposeAsync();
    }

    private async Task WaitUntilAsync(bool blocking, TimeSpan limit, string message)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            await using var command = NewCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE pg_backend_pid() = ANY (pg_blocking_pids(pid)))");

            if (await command.ExecuteScalarAsync() is bool current && current == blocking) return;

            Assert.True(watch.Elapsed < limit, message);
            await Task.Delay(10);
        }
    }

    private NpgsqlCommand NewCommand(string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var value in values)
        {
            command.Parameters.AddWithValue(value);
        }

        return command;
    }
}
