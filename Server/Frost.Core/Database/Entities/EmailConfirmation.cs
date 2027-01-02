namespace Frost.Core.Database.Entities;

/// <summary>
/// メールアドレスの確認のトークン（email_confirmations テーブル）。
/// トークンそのものは保存せず、SHA-256 のハッシュだけを保存する（SecretToken）。
/// 設計は email-confirmation.md に、テーブルスキーマは tables.md にある。
/// </summary>
public class EmailConfirmation
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }
    public User User { get; set; } = null!;

    public required byte[] TokenHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
