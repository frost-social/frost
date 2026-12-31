using Frost.Core.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Frost.Core.Database;

/// <summary>
/// 検証で読んだ行をロックし、読んだときから行の版（xmin）が変わっていないことを確かめる。
/// 更新しない行の値を条件にして、ほかの行を更新するときに使う。更新する行の版は、SaveChangesAsync が比べる。
/// トランザクションの最初に呼ぶ。渡す行は、追跡しているエンティティにする（AsNoTracking では、読んだときの版が残らない）。
/// 設計は data-consistency.md にある。
/// </summary>
internal static class RowLocks
{
    /// <summary>
    /// users の行を、FOR NO KEY UPDATE でロックする。users を参照する行（sessions など）を足す処理は、待たせない。
    /// 読んだときから行が変わっているか、消えていれば、DbUpdateConcurrencyException を投げる。
    /// </summary>
    internal static async Task LockUserAsync(FrostDbContext db, User user, CancellationToken ct)
    {
        // トランザクションがなければ、例外にする
        // ・SQL は成功するが、ロックがすぐに外れるので、呼び方の間違いに気づけない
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
        // ・uint のまま渡すと bigint になり、xmin と比べられずにエラーになる
        var version = new NpgsqlParameter
        {
            Value = entry.Property<uint>(RowVersions.PropertyName).OriginalValue,
            NpgsqlDbType = NpgsqlDbType.Xid,
        };

        var locked = await db.Database
            .SqlQuery<Guid>($"SELECT id AS \"Value\" FROM users WHERE id = {user.Id} AND xmin = {version} FOR NO KEY UPDATE")
            .ToListAsync(ct);

        // 版が違うときは、SaveChangesAsync と同じ例外にする
        // ・呼ぶ側が、どちらの違いも同じように扱える
        if (locked.Count == 0)
        {
            throw new DbUpdateConcurrencyException($"users の行（id: {user.Id}）が、読んだときから変わっているか、消えている。");
        }
    }
}
