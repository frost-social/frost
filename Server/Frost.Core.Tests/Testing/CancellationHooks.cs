using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Frost.Core.Tests.Testing;

/// <summary>
/// 決めた時点で CancellationToken を取り消す。処理の途中で利用者の接続が切れた状態を作るのに使う。
/// 効くのは、渡した operation の中だけ。AsyncLocal で見分けるので、同時に動くほかのテストには影響しない。
/// </summary>
public class CancellationHooks : DbCommandInterceptor, IDbTransactionInterceptor
{
    private readonly AsyncLocal<State?> current = new();

    /// <summary>
    /// operation の中で、number 番目（1 から数える）の命令を送る直前に取り消す。
    /// 命令が number 個より少なくて、取り消さずに終わったら、false を返す。
    /// 取り消したときは、OperationCanceledException になることと、その後に命令が 1 つも実行されないことを確かめて、true を返す。
    /// </summary>
    public async Task<bool> CancelBeforeCommand(int number, Func<CancellationToken, Task> operation)
    {
        using var source = new CancellationTokenSource();
        var state = new State(source) { CancelBefore = number };
        var error = await Record.ExceptionAsync(() => Run(state, operation));

        if (!source.IsCancellationRequested)
        {
            Assert.Null(error);
            return false;
        }

        Assert.True(state.ExecutedAfterCancel is null, $"{number} 番目の命令の直前で取り消したのに、実行された: {state.ExecutedAfterCancel}");
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        return true;
    }

    /// <summary>operation の中で、トランザクションを確定する直前に取り消す。確定しないまま終わったら、テストを失敗にする。</summary>
    public async Task CancelBeforeCommit(Func<CancellationToken, Task> operation)
    {
        using var source = new CancellationTokenSource();
        await Run(new State(source) { CancelsAtCommit = true }, operation);
        Assert.True(source.IsCancellationRequested, "トランザクションを確定しなかった");
    }

    private async Task Run(State state, Func<CancellationToken, Task> operation)
    {
        current.Value = state;
        try
        {
            await operation(state.Source.Token);
        }
        finally
        {
            current.Value = null;
        }
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    {
        current.Value?.Executing();
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        current.Value?.Executing();
        return ValueTask.FromResult(result);
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken ct = default)
    {
        current.Value?.Executed(command);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken ct = default)
    {
        current.Value?.Executed(command);
        return ValueTask.FromResult(result);
    }

    public ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken ct = default)
    {
        if (current.Value is { CancelsAtCommit: true } state) state.Source.Cancel();
        return ValueTask.FromResult(result);
    }

    private sealed class State(CancellationTokenSource source)
    {
        private int count;

        public CancellationTokenSource Source => source;

        public int CancelBefore { get; init; }

        public bool CancelsAtCommit { get; init; }

        /// <summary>取り消した後に実行された、最初の命令の SQL。なければ null。</summary>
        public string? ExecutedAfterCancel { get; private set; }

        public void Executing()
        {
            count++;
            if (count == CancelBefore) source.Cancel();
        }

        public void Executed(DbCommand command)
        {
            if (CancelBefore > 0 && source.IsCancellationRequested) ExecutedAfterCancel ??= command.CommandText;
        }
    }
}
