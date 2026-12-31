using Npgsql;

namespace Frost.Core.Database;

/// <summary>
/// 例外が、ロックの失敗によるものかを見分ける。
/// ロックの失敗とは、ロックを待つ上限（FrostDbContext.LockTimeout）に達したことと、デッドロックで取り消されたこと。
/// 行の版が違ったこと（DbUpdateConcurrencyException）は、ロックの失敗に含めない。
/// 設計は data-consistency.md にある。
/// </summary>
internal static class LockFailures
{
    internal static bool IsLockFailure(Exception exception)
    {
        // 別の例外に包まれているときは、いちばん中の例外を見る
        // ・EF Core は、PostgresException を DbUpdateException などで包むことがある
        return exception.GetBaseException() is PostgresException
        {
            SqlState: PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected,
        };
    }
}
