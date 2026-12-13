using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Database;

/// <summary>
/// すべての外部キーを、カスケード削除にしない（ON DELETE RESTRICT）。
/// 親の行を消すと、知らないうちに子の行までまとめて消えることを防ぐため。
/// 親を消すときは、子の行を先に、処理の中で明示的に消す。
/// テーブルごとの [DeleteBehavior] 属性や設定より後に当てるので、例外は作れない。
/// </summary>
public static class ForeignKeys
{
    public static void Configure(ModelBuilder b)
    {
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }
}
