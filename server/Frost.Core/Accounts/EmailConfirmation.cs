using Frost.Core.Users;

namespace Frost.Core.Accounts;

/// <summary>
/// メールアドレスの確認のトークン（email_confirmations テーブル）。
/// トークンそのものは保存せず、SHA-256 のハッシュだけを保存する（SecretToken）。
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
