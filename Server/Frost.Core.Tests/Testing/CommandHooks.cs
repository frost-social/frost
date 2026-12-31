using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Frost.Core.Tests.Testing;

/// <summary>
/// 決めた文字列を含む命令を、データベースに送る前に、失敗させるか、ほかの操作を割り込ませる。
/// operation の中（AsyncLocal で、同じ非同期の流れ）だけで効くので、並べて動くほかのテストには影響しない。
/// </summary>
public class CommandHooks : DbCommandInterceptor
{
    private readonly AsyncLocal<(string Text, Func<Task> Action)?> hook = new();

    /// <summary>operation の中で、text を含む命令を失敗させる。途中で失敗したときの動きを確かめるため。</summary>
    public Task FailDuring(string text, Func<Task> operation)
    {
        return InterruptDuring(text, Fail, operation);

        Task Fail()
        {
            throw new InvalidOperationException($"テストのため、{text} を含む命令を失敗させた。");
        }
    }

    /// <summary>
    /// operation の中で、text を含む命令を送る前に、毎回 interrupt を行う。
    /// 検証と更新のあいだに、ほかの要求が割り込んだ状態を作るため。interrupt では、text を含む命令を送らない。
    /// </summary>
    public async Task InterruptDuring(string text, Func<Task> interrupt, Func<Task> operation)
    {
        hook.Value = (text, interrupt);
        try
        {
            await operation();
        }
        finally
        {
            hook.Value = null;
        }
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    {
        await RunHook(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
    {
        await RunHook(command);
        return result;
    }

    private async Task RunHook(DbCommand command)
    {
        if (hook.Value is { } h && command.CommandText.Contains(h.Text, StringComparison.Ordinal))
        {
            await h.Action();
        }
    }
}
