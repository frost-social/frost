using System.Diagnostics;
using Npgsql;

namespace Frost.Core.Tests.Testing;

/// <summary>
/// ほかの要求の代わりに、別の接続でトランザクションを始めて SQL を送る。行をロックしたままにしたり、決めた時点で確定したりするのに使う。
/// CommitAsync を呼ばずに破棄すると、更新は取り消され、ロックも外れる。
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

    public static async Task<OtherTransaction> BeginAsync()
    {
        var connection = new NpgsqlConnection(TestDatabase.ConnectionString(CoreFixture.DatabaseName));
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
    public async Task WaitUntilBlockingAsync()
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            await using var command = NewCommand(
                "SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE pg_backend_pid() = ANY (pg_blocking_pids(pid)))");

            if (await command.ExecuteScalarAsync() is true) return;

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "ほかの接続が、ロックを待ち始めない");
            await Task.Delay(10);
        }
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
