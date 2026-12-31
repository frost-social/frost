using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Database;

/// <summary>
/// すべての外部キーを、カスケード削除にしない（ON DELETE RESTRICT）。
/// カスケード削除にすると、親の行を 1 つ消すだけで、多くの子の行がまとめて消える。データベースに大きな負荷がかかるので、これを避ける。
/// 親の行を消す処理では、先に子の行を消すコードを書く。
/// [DeleteBehavior] 属性やテーブルごとの設定では変えられない。その後に呼ぶ Configure が上書きするため。個別に変えるなら、Configure の中に書く。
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
