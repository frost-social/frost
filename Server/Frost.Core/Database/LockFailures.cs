using Npgsql;

namespace Frost.Core.Database;

/// <summary>
/// 例外が、ロックの失敗かどうかを見分ける。
/// ロックの失敗は、ロックを待つ上限（FrostDbContext.LockTimeout）に達したことと、デッドロックで取り消されたこと。
/// 行の版が違ったこと（DbUpdateConcurrencyException）は含まない。
/// 設計は data-consistency.md にある。
/// </summary>
internal static class LockFailures
{
    internal static bool IsLockFailure(Exception exception)
    {
        // いちばん中の例外を見る
        // ・EF Core が、PostgresException を別の例外（DbUpdateException など）で包むことがある
        return exception.GetBaseException() is PostgresException
        {
            SqlState: PostgresErrorCodes.LockNotAvailable or PostgresErrorCodes.DeadlockDetected,
        };
    }
}
