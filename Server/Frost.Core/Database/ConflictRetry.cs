using System.Runtime.CompilerServices;
using Frost.Core.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Frost.Core.Database;

/// <summary>
/// 検証から確定までの処理を受け取り、競合したら、検証からやり直す。
/// 競合は、検証で読んだ行を、更新するまでのあいだに、ほかの要求が書き換えていて、行の版が違ったこと（DbUpdateConcurrencyException）。
/// 行の版を比べるサービスのメソッドで、全体を 1 回だけ囲む。渡す処理には、次の決まりがある。
/// - 使う行は、処理の中で読む。外で読んだ行は、やり直すときに追跡から外れる
/// - メールの送信のような取り消せないことは、処理の外で行う。やり直すと、2 回行ってしまう
/// 設計は data-consistency.md にある。
/// </summary>
public class ConflictRetry(FrostDbContext db, TimeProvider time, ILogger<ConflictRetry> logger)
{
    /// <summary>最初の 1 回を含めて、処理を行う回数の上限。速いのに競合し続けるときに、負荷をかけ続けないため。</summary>
    internal const int MaxAttempts = 10;

    /// <summary>
    /// 競合したときに、始めてからこの時間がたっていたら、やり直さない。データベースが遅いときに、利用者を長く待たせないため。
    /// 動いている途中の処理は止めないので、この時間を過ぎても、その回が成功すれば成功を返す。
    /// </summary>
    internal static readonly TimeSpan MaxElapsed = TimeSpan.FromSeconds(5);

    private bool running;

    /// <summary>
    /// 競合しなくなるまで action を行い、その結果を返す。
    /// MaxAttempts か MaxElapsed に達したら、やり直しをやめ、競合の例外をそのまま投げる。ほかの例外は、やり直さずに投げる。
    /// operation は、ログに出すための、呼んだメソッドの名前。渡さなくても自動で入る。
    /// </summary>
    internal async Task<ServiceResult<T>> RunAsync<T>(
        Func<Task<ServiceResult<T>>> action, [CallerMemberName] string operation = "")
    {
        // トランザクションの中から呼ぶことと、二重に囲むことを、例外にする
        // ・どちらも、取り消す範囲とやり直す範囲がずれる
        // ・検証の途中で二重に囲むと、まだトランザクションがないので、running も見る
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

                // 追跡している行を忘れさせ、検証で読み直す
                // ・忘れさせないと、一度読んだ行は、読み直しても前の値のまま返る
                // ・保存できなかった変更も残り、次の SaveChangesAsync で保存しようとする
                db.ChangeTracker.Clear();
            }
        }
        finally
        {
            running = false;
        }
    }

    /// <summary>
    /// RunAsync と同じように行う。ただし、やり直しをやめたときと、ロックの失敗（LockFailures）のときは、例外を投げずにログに残し、null を返す。
    /// どちらのときも、更新はすべて取り消されている。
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
            // ・保存できなかった変更が残っていると、同じ要求の後の SaveChangesAsync で保存しようとする
            db.ChangeTracker.Clear();
            return null;
        }
    }
}
