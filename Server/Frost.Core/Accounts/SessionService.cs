using Frost.Core.Database;
using Frost.Core.Database.Entities;

namespace Frost.Core.Accounts;

/// <summary>
/// ログイン状態（セッション）を確かめる、消す。入口から呼ぶ。処理の中身は SessionLogic にある。
/// セッションを作るのは、ログイン（AccountService.LoginAsync）の中。
/// トークンを要求のどこから読むか（Cookie など）は、入口の側で決める。
/// 設計は login.md にある。
/// </summary>
public class SessionService(FrostDbContext db, SessionLogic sessions)
{
    /// <summary>
    /// トークンのセッションを探す。なければ、または期限が切れていれば null。
    /// 前に延ばしてから一定の時間がたっていれば、期限を延ばし、Extended を true にして返す。
    /// </summary>
    public async Task<(Session? Session, bool Extended)> FindAsync(string? token, CancellationToken ct = default)
    {
        var session = await sessions.FindAsync(token, ct);
        if (session is null)
            return (null, false);
        if (!sessions.NeedsRefresh(session))
            return (session, false);

        bool refreshed;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            refreshed = await sessions.RefreshAsync(session, ct);
            await tx.CommitAsync(CancellationToken.None);
        }
        // 延ばす前にログアウトされていたら、ログインしていないものとして扱う
        return refreshed ? (session, true) : (null, false);
    }

    /// <summary>トークンのセッションを消す。なければ何もしない。</summary>
    public async Task DeleteAsync(string? token, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await sessions.DeleteAsync(token, ct);
        await tx.CommitAsync(CancellationToken.None);
    }
}
