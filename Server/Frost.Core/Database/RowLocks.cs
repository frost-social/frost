using Frost.Core.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Frost.Core.Database;

/// <summary>
/// 検証で読んだ行をロックし、読んだときから行の版（xmin）が変わっていないことを確かめる。
/// ある行の値を確かめて、ほかの行を更新するときに使う。更新する行そのものの版は、SaveChangesAsync が比べる。
/// トランザクションの中で、ほかの更新より先に呼ぶ。
/// 渡す行は、追跡しているエンティティにする。AsNoTracking で読むと、読んだときの版が残らないため。
/// 設計は data-consistency.md にある。
/// </summary>
internal static class RowLocks
{
    /// <summary>
    /// users の行を、FOR NO KEY UPDATE でロックする。この種類のロックなら、users を参照する行（sessions など）を足すだけの処理は待たされない。
    /// 読んだときから行が変わっているか、行が消えていれば、DbUpdateConcurrencyException を投げる。
    /// </summary>
    internal static async Task LockUserAsync(FrostDbContext db, User user, CancellationToken ct)
    {
        // トランザクションがなければ、例外にする
        // ・トランザクションがなくても SQL は成功するが、ロックはすぐに外れてしまう。例外にしないと、呼び方の間違いに気づけない
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("行のロックは、トランザクションの中で行う。");
        }

        var entry = db.Entry(user);
        if (entry.State == EntityState.Detached)
        {
            throw new InvalidOperationException("行の版を比べるには、同じ FrostDbContext で読んで追跡しているエンティティを渡す。");
        }

        // 版は、xid の型を指定して渡す
        // ・uint のまま渡すと bigint として扱われ、xmin と比べられずにエラーになる
        var version = new NpgsqlParameter
        {
            Value = entry.Property<uint>(RowVersions.PropertyName).OriginalValue,
            NpgsqlDbType = NpgsqlDbType.Xid,
        };

        var locked = await db.Database
            .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM users WHERE id = {user.Id} AND xmin = {version} FOR NO KEY UPDATE")
            .ToListAsync(ct);

        // 版が違うときは、SaveChangesAsync が投げるものと同じ例外にする
        // ・版の違いがどちらで見つかっても、呼ぶ側は同じように扱える
        if (locked.Count == 0)
        {
            throw new DbUpdateConcurrencyException($"users の行（id: {user.Id}）が、読んだときから変わっているか、消えている。");
        }
    }
}
