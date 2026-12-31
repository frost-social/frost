using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Database;

/// <summary>
/// すべてのテーブルで、行の版（PostgreSQL がどの行にも持っている xmin）を比べてから保存する。
/// 行が書き換わるたびに xmin が変わるので、読んでから保存するまでのあいだに、ほかの要求が同じ行を書き換えていれば、
/// 保存が DbUpdateConcurrencyException になる。列を足さずに済む。
/// 自動で版を比べるのは、読んだエンティティを変えて SaveChangesAsync で保存するときだけ。更新しない行の版は、RowLocks で比べる。
/// ExecuteUpdateAsync と ExecuteDeleteAsync では比べないので、確かめた状態を Where の条件に書く。
/// テーブルごとの設定では変えられない。その後に呼ぶ Configure が上書きするため。個別に変えるなら、Configure の中に書く。
/// 設計は data-consistency.md にある。
/// </summary>
public static class RowVersions
{
    public const string PropertyName = "xmin";

    public static void Configure(ModelBuilder b)
    {
        foreach (var entity in b.Model.GetEntityTypes())
        {
            b.Entity(entity.ClrType).Property<uint>(PropertyName).IsRowVersion();
        }
    }
}
