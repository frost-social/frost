using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Frost.Core.Database.Entities;

/// <summary>
/// ログインに続けて失敗した回数と、ログインのロックが解ける時刻（login_lockouts テーブル）。1 人のユーザーに 1 行あり、登録のときに users の行と一緒に作る。
/// users とは別のテーブルにする。回数と時刻は、本人でない人がログインに失敗しても変わる。users に置くと、本人がプロフィールなどを変える更新で、行の版が食い違うことがある。
/// 設計は login.md に、テーブルスキーマは tables.md にある。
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

    /// <summary>ログインのロックが解ける時刻。ロックされていないときは、null か、過ぎた時刻になっている。</summary>
    public DateTimeOffset? LockoutEnd { get; set; }
}
