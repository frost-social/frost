using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Accounts;

/// <summary>
/// セッションを作る、探す、延ばす、消すロジック。入口からは呼ばない。
/// 設計は login.md にある。
/// </summary>
public class SessionLogic(FrostDbContext db, TimeProvider time)
{
    /// <summary>セッションの期限。「ログインしたままにする」を選んだかどうかで変えない。</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    /// <summary>期限を延ばす間隔。前に延ばしてからこの時間がたったときだけ延ばし、要求のたびには書き込まない。</summary>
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
        if (string.IsNullOrEmpty(token)) return null;

        var hash = SecretToken.Hash(token);
        var now = time.GetUtcNow();

        // 見つけたセッションを、FrostDbContext に追跡させない
        // ・RefreshAsync が Session の値を書き換えるので、追跡させると、同じ要求の後の SaveChangesAsync がこの行も古い版で保存しようとして、DbUpdateConcurrencyException になる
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

        if (updated == 0) return false;

        // 渡されたセッションの値も、保存した期限に合わせる
        // ・ExecuteUpdateAsync は、読んだエンティティの値を変えない
        session.RefreshedAt = now;
        session.ExpiresAt = now + Lifetime;
        return true;
    }

    /// <summary>トークンのセッションを消す。なければ何もしない。</summary>
    internal async Task DeleteAsync(string? token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token)) return;

        var hash = SecretToken.Hash(token);
        await db.Sessions.Where(s => s.TokenHash == hash).ExecuteDeleteAsync(ct);
    }
}
