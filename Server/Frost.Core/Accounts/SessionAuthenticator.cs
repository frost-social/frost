using Frost.Core.Database;
using Frost.Core.Database.Entities;

namespace Frost.Core.Accounts;

/// <summary>
/// 要求のトークンから、ログイン状態（セッション）を確かめる。入口が、すべての要求の前に呼ぶ。
/// 利用者がする操作ではないので、サービスとは分けている。処理の中身は SessionLogic にある。
/// セッションを作るのはログイン（AccountService.LoginAsync）、消すのはログアウト（AccountService.LogoutAsync）。
/// トークンを要求のどこから読むか（Cookie など）は、入口の側で決める。
/// 設計は server-architecture.md、login.md にある。
/// </summary>
public class SessionAuthenticator(FrostDbContext db, SessionLogic sessions)
{
    /// <summary>
    /// トークンのセッションを探す。なければ、または期限が切れていれば null。
    /// 前に延ばしてから SessionLogic.RefreshInterval（1 時間）がたっていれば、期限を延ばし、Extended を true にして返す。
    /// ほとんどの要求では何も書き換えないので、延ばすときだけトランザクションをはる。
    /// </summary>
    public async Task<(Session? Session, bool Extended)> AuthenticateAsync(string? token, CancellationToken ct = default)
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
}
