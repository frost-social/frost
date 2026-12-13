using System.ComponentModel.DataAnnotations;
using Frost.Core.Accounts;

namespace Frost.Core.Database.Entities;

/// <summary>
/// アカウント（users テーブル）。設計は agent/docs/account.md にある。インデックスは Database/Indexes.cs にある。
/// </summary>
public class User
{
    public const int DisplayNameMaxLength = 32;
    public const int BioMaxLength = 500;

    /// <summary>UUID v7。推測しにくく、時刻順に並ぶ。</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>入力のままのユーザー名。画面に出す。</summary>
    [MaxLength(AccountRules.UserNameMaxLength)]
    public required string UserName { get; set; }

    /// <summary>小文字にそろえたユーザー名。重複の確かめと検索に使う。</summary>
    [MaxLength(AccountRules.UserNameMaxLength)]
    public required string NormalizedUserName { get; set; }

    /// <summary>入力のままのメールアドレス。メールの送り先に使う。</summary>
    [MaxLength(AccountRules.EmailMaxLength)]
    public required string Email { get; set; }

    /// <summary>小文字にそろえたメールアドレス。重複の確かめと検索に使う。</summary>
    [MaxLength(AccountRules.EmailMaxLength)]
    public required string NormalizedEmail { get; set; }

    public bool EmailConfirmed { get; set; }

    /// <summary>パスワードのハッシュ。形は PasswordHasher にある。</summary>
    [MaxLength(200)]
    public required string PasswordHash { get; set; }

    /// <summary>ログインに続けて失敗した回数。ロックしたときと、ログインに成功したときに 0 に戻す。</summary>
    public int FailedLoginCount { get; set; }

    /// <summary>ロックが解ける時刻。ロックしていなければ null。</summary>
    public DateTimeOffset? LockoutEnd { get; set; }

    /// <summary>表示名。未設定のときはユーザー名を表示する。</summary>
    [MaxLength(DisplayNameMaxLength)]
    public string? DisplayName { get; set; }

    /// <summary>自己紹介。</summary>
    [MaxLength(BioMaxLength)]
    public string? Bio { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
