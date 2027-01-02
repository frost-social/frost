namespace Frost.Core.Database.Entities;

/// <summary>
/// ログイン状態（sessions テーブル）。ログインするたびに 1 行できる。
/// トークンそのものは保存せず、SHA-256 のハッシュだけを保存する（SecretToken）。
/// 設計は login.md に、テーブルスキーマは tables.md にある。
/// </summary>
public class Session
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public required byte[] TokenHash { get; set; }

    /// <summary>
    /// 「ログインしたままにする」を選んだか。期限を延ばすときに、Cookie も渡し直すかを決めるのに使う。
    /// ブラウザは、Cookie の期限を送ってこない。そのため、Cookie に期限を付けたかどうかを、サーバーで保存しておく。
    /// </summary>
    public bool Persistent { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>最後に期限を延ばした時刻。この時刻から SessionLogic.RefreshInterval（1 時間）がたったときだけ、期限を延ばす。</summary>
    public DateTimeOffset RefreshedAt { get; set; }
}
