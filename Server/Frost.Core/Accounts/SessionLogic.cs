using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Accounts;

/// <summary>
/// ログイン状態（セッション）の処理の中身。入口からは呼ばず、サービスから呼ぶ。
/// 設計は login.md にある。
/// </summary>
public class SessionLogic(FrostDbContext db, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);

    /// <summary>セッションを作って保存し、入口が渡すトークンを返す。</summary>
    internal async Task<string> CreateAsync(Guid userId, bool persistent, CancellationToken ct)
    {
        var token = SecretToken.Create();
        var now = time.GetUtcNow();
        db.Sessions.Add(new Session
        {
            UserId = userId,
            TokenHash = SecretToken.Hash(token),
            Persistent = persistent,
            CreatedAt = now,
            RefreshedAt = now,
            ExpiresAt = now + Lifetime,
        });
        await db.SaveChangesAsync(ct);
        return token;
    }

    /// <summary>トークンのセッションを探す。なければ、または期限が切れていれば null。</summary>
    internal async Task<Session?> FindAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token))
            return null;

        var hash = SecretToken.Hash(token);
        var now = time.GetUtcNow();
        return await db.Sessions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.TokenHash == hash && s.ExpiresAt > now, ct);
    }

    /// <summary>前に延ばしてから RefreshInterval がたっていれば true。毎回は書き込まないため。</summary>
    internal bool NeedsRefresh(Session session)
    {
        return time.GetUtcNow() - session.RefreshedAt >= RefreshInterval;
    }

    /// <summary>
    /// セッションの期限を延ばす。延ばせたら true。
    /// 探してから延ばすまでのあいだにログアウトされていると、延ばす行がないので false。
    /// </summary>
    internal async Task<bool> RefreshAsync(Session session, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var updated = await db.Sessions.Where(s => s.Id == session.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.RefreshedAt, now)
            .SetProperty(x => x.ExpiresAt, now + Lifetime), ct);
        if (updated == 0)
            return false;

        session.RefreshedAt = now;
        session.ExpiresAt = now + Lifetime;
        return true;
    }

    /// <summary>トークンのセッションを消す。なければ何もしない。</summary>
    internal async Task DeleteAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token))
            return;

        var hash = SecretToken.Hash(token);
        await db.Sessions.Where(s => s.TokenHash == hash).ExecuteDeleteAsync(ct);
    }
}
