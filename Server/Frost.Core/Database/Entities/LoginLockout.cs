using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Frost.Core.Database.Entities;

/// <summary>
/// ログインに続けて失敗した回数と、ログインのロックが解ける時刻（login_lockouts テーブル）。1 人のユーザーに 1 行で、登録のときに users と一緒に作る。
/// 本人でない人がログインに失敗しても書き換わるので、users とは別のテーブルにする。本人がプロフィールなどを変える更新で、行の版の食い違いが起きないようにするため。
/// 設計は login.md にある。
/// </summary>
public class LoginLockout
{
    /// <summary>主キーで、users への外部キーでもある。</summary>
    [Key]
    public Guid UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public User User { get; set; } = null!;

    /// <summary>続けて失敗した回数。ロックしたときと、ログインに成功したときに 0 に戻す。</summary>
    public int FailedCount { get; set; }

    /// <summary>ロックが解ける時刻。ロックしていなければ null。</summary>
    public DateTimeOffset? LockoutEnd { get; set; }
}
