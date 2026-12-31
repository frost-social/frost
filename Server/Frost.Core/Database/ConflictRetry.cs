using System.Runtime.CompilerServices;
using Frost.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Frost.Core.Database;

/// <summary>
/// 検証から確定までの処理を受け取って行い、競合したら検証からやり直す。
/// 競合とは、検証で読んだ行を、更新する前にほかの要求が書き換えていて、行の版が違ったこと（DbUpdateConcurrencyException）。
/// 行の版を比べるサービスのメソッドで、検証から確定までを 1 回だけ囲む。渡す処理では、次のことを守る。
/// - 使う行は、渡す処理の中で読む。外で読んだ行は、やり直すときに追跡から外れてしまう
/// - メールの送信のように取り消せないことは、渡す処理の外で行う。中で行うと、やり直したときに 2 回行ってしまう
/// 設計は data-consistency.md にある。
/// </summary>
public class ConflictRetry(FrostDbContext db, TimeProvider time, ILogger<ConflictRetry> logger)
{
    /// <summary>処理を行う回数の上限。最初の 1 回も数える。すぐに終わる処理が競合し続けたときに、負荷をかけ続けないため。</summary>
    internal const int MaxAttempts = 10;

    /// <summary>
    /// 始めてからこの時間がたった後に競合したら、もうやり直さない。データベースが遅いときに、利用者を長く待たせないため。
    /// 時間を見るのは、競合したときだけ。途中の処理は止めないので、この時間を過ぎていても、成功すれば成功を返す。
    /// </summary>
    internal static readonly TimeSpan MaxElapsed = TimeSpan.FromSeconds(5);

    private bool running;

    /// <summary>
    /// action を行い、その結果を返す。競合したら、競合しなくなるまでやり直す。
    /// MaxAttempts か MaxElapsed に達したら、やり直しをやめて、競合の例外をそのまま投げる。ほかの例外が出たときは、やり直さずにそのまま投げる。
    /// operation は、ログに出すメソッドの名前。渡さなければ、RunAsync を呼んだメソッドの名前が自動で入る。
    /// </summary>
    internal async Task<ServiceResult<T>> RunAsync<T>(
        Func<Task<ServiceResult<T>>> action, [CallerMemberName] string operation = "")
    {
        // トランザクションの中から呼ばれたときと、二重に囲まれたときは、例外にする
        // ・どちらも、取り消す範囲とやり直す範囲がずれてしまう
        // ・検証の途中で二重に囲まれたときは、まだトランザクションがない。それにも気づけるよう、running も見る
        if (running || db.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("ConflictRetry は、トランザクションの外で、全体を 1 回だけ囲む。");
        }

        running = true;
        try
        {
            var start = time.GetTimestamp();
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await action();
                }
                catch (DbUpdateConcurrencyException e)
                {
                    var elapsed = time.GetElapsedTime(start);
                    var givesUp = attempt >= MaxAttempts || elapsed >= MaxElapsed;

                    logger.LogWarning(
                        "競合しました。処理: {Operation}、{Attempt} 回目、始めてから {ElapsedMilliseconds} ミリ秒、次: {Next}、理由: {Reason}",
                        operation, attempt, (long)elapsed.TotalMilliseconds, givesUp ? "やめる" : "やり直す", e.Message);

                    if (givesUp) throw;
                }

                // 追跡している行を忘れさせ、次の検証で読み直せるようにする
                // ・忘れさせないと、行を読み直しても、前に読んだ値が返る
                // ・忘れさせないと、保存できなかった変更も残り、次の SaveChangesAsync で保存しようとする
                db.ChangeTracker.Clear();
            }
        }
        finally
        {
            running = false;
        }
    }

    /// <summary>
    /// RunAsync と同じように処理を行う。ただし、やり直しをやめたときと、ロックの失敗（LockFailures）のときは、例外を投げない。ログに残して、null を返す。
    /// null を返したときは、更新はすべて取り消されている。
    /// </summary>
    internal async Task<ServiceResult<T>?> TryRunAsync<T>(
        Func<Task<ServiceResult<T>>> action, [CallerMemberName] string operation = "")
    {
        try
        {
            return await RunAsync(action, operation);
        }
        catch (Exception e) when (e is DbUpdateConcurrencyException || LockFailures.IsLockFailure(e))
        {
            logger.LogError(e, "更新できませんでした。処理: {Operation}", operation);

            // 追跡している行を忘れさせる
            // ・忘れさせないと、保存できなかった変更を、同じ要求の後の SaveChangesAsync で保存しようとする
            db.ChangeTracker.Clear();
            return null;
        }
    }
}
