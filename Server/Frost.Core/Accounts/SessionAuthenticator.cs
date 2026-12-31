using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Microsoft.Extensions.Logging;

namespace Frost.Core.Accounts;

/// <summary>
/// 要求のトークンから、ログイン状態（セッション）を確かめる、要求ごとの共通の仕組み。
/// 利用者がする操作ではないので、サービスとは分けている。処理の中身は SessionLogic にある。
/// トークンを要求のどこから読むか（Cookie など）は、入口の側で決める。
/// 設計は server-architecture.md、login.md にある。
/// </summary>
public class SessionAuthenticator(FrostDbContext db, SessionLogic sessions, ILogger<SessionAuthenticator> logger)
{
    /// <summary>
    /// トークンのセッションを探す。ないときと、期限が切れているときは、null を返す。
    /// 前に延ばしてから SessionLogic.RefreshInterval（1 時間）がたっていれば、期限を延ばし、Extended を true にして返す。
    /// ロックを待つ上限に達したときと、デッドロックで取り消されたときは、期限を延ばさずに、Extended を false にして返す。
    /// ほとんどの要求では何も書き換えないので、延ばすときだけトランザクションをはる。
    /// </summary>
    public async Task<(Session? Session, bool Extended)> AuthenticateAsync(string? token, CancellationToken ct = default)
    {
        var session = await sessions.FindAsync(token, ct);
        if (session is null) return (null, false);
        if (!sessions.NeedsRefresh(session)) return (session, false);

        bool refreshed;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            refreshed = await sessions.RefreshAsync(session, ct);

            // 確定には、要求の CancellationToken を渡さない
            // ・確定の途中で利用者の接続が切れても、確定を止めない
            await tx.CommitAsync(CancellationToken.None);
        }
        catch (Exception e) when (LockFailures.IsLockFailure(e))
        {
            // 期限を延ばせなくても、ログイン中として返す
            // ・セッションが期限内であることは、もう確かめてある。期限は、次の要求でまた延ばそうとする
            // ・この後も、同じ要求の中で、同じ FrostDbContext を使ってよい。期限を延ばす処理は行を追跡しないので、保存できなかった変更が残らない
            logger.LogWarning(e, "セッションの期限を延ばせませんでした。ユーザー: {UserId}", session.UserId);
            return (session, false);
        }

        // 延ばす前にログアウトされていたら、ログインしていないものとして扱う
        return refreshed ? (session, true) : (null, false);
    }
}
