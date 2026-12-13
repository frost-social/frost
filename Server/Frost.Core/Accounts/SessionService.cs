using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Accounts;

/// <summary>
/// ログイン状態（セッション）を作る、確かめる、消す。設計は agent/docs/account.md の「ログイン状態（セッション）」にある。
/// トークンを要求のどこから読むか（Cookie など）は、入口の側で決める。
/// </summary>
public class SessionService(FrostDbContext db, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);

    /// <summary>セッションを作り、入口が渡すトークンを返す。</summary>
    public async Task<string> CreateAsync(Guid userId, bool persistent, CancellationToken ct = default)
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

    /// <summary>
    /// トークンのセッションを探す。なければ、または期限が切れていれば null。
    /// 前に延ばしてから RefreshInterval がたっていれば、期限を延ばし、Extended を true にして返す。
    /// </summary>
    public async Task<(Session? Session, bool Extended)> FindAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token))
            return (null, false);

        var hash = SecretToken.Hash(token);
        var now = time.GetUtcNow();
        var session = await db.Sessions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.TokenHash == hash && s.ExpiresAt > now, ct);
        if (session is null)
            return (null, false);

        if (now - session.RefreshedAt < RefreshInterval)
            return (session, false);

        session.RefreshedAt = now;
        session.ExpiresAt = now + Lifetime;
        var updated = await db.Sessions.Where(s => s.Id == session.Id).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.RefreshedAt, session.RefreshedAt)
            .SetProperty(x => x.ExpiresAt, session.ExpiresAt), ct);
        // 探してから延ばすまでのあいだにログアウトされると、延ばす行がない。ログインしていないものとして扱う
        return updated > 0 ? (session, true) : (null, false);
    }

    /// <summary>トークンのセッションを消す。なければ何もしない。</summary>
    public async Task DeleteAsync(string? token, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(token))
            return;

        var hash = SecretToken.Hash(token);
        await db.Sessions.Where(s => s.TokenHash == hash).ExecuteDeleteAsync(ct);
    }
}
