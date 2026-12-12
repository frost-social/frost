using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace Frost.Core.Users;

/// <summary>
/// アカウント（users テーブル）。ログインに関わる列（UserName、Email、PasswordHash など）は、
/// ASP.NET Core Identity の <see cref="IdentityUser{TKey}"/> から受け継ぐ。
/// テーブルの名前は Data/IdentityTables.cs、インデックスは Data/Indexes.cs にある。
/// </summary>
public class User : IdentityUser<Guid>
{
    public const int DisplayNameMaxLength = 32;
    public const int BioMaxLength = 500;

    public User()
    {
        // id は UUID v7。推測しにくく、時刻順に並ぶ
        Id = Guid.CreateVersion7();
    }

    /// <summary>表示名。未設定のときはユーザー名を表示する。</summary>
    [MaxLength(DisplayNameMaxLength)]
    public string? DisplayName { get; set; }

    /// <summary>自己紹介。</summary>
    [MaxLength(BioMaxLength)]
    public string? Bio { get; set; }
}
