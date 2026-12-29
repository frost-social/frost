using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Database;

/// <summary>
/// すべての外部キーを、カスケード削除にしない（ON DELETE RESTRICT）。
/// 負荷を抑えるため。カスケード削除だと、親の行を 1 つ消すだけで、多くの子の行がまとめて消え、データベースに重い処理がかかる。
/// 親を消すときは、子の行を先に、処理の中で明示的に消す。
/// テーブルごとの [DeleteBehavior] 属性や設定より後に設定するので、テーブルごとに変えることはできない。
/// </summary>
public static class ForeignKeys
{
    public static void Configure(ModelBuilder b)
    {
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }
}
