using Frost.Core.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Database;

/// <summary>
/// すべてのテーブルのインデックス。一意のものも含めて、インデックスはここにだけ書く（[Index] 属性は使わない）。
/// どのインデックスを、どの処理が使うかは、indexes.md にある。
/// </summary>
public static class Indexes
{
    public static void Configure(ModelBuilder b)
    {
        // users の 2 つは、一意にする
        // ・一意にしないと、同時に登録されたときに、同じユーザー名やメールアドレスのユーザーが 2 人できることがある
        // ・登録では、ユーザー名とメールアドレスのどちらが重複したかを、インデックスの名前で見分ける。名前が変わるときは、AccountLogic.RegisterAsync も直す
        b.Entity<User>().HasIndex(u => u.NormalizedUserName).IsUnique();
        b.Entity<User>().HasIndex(u => u.NormalizedEmail).IsUnique();

        b.Entity<EmailConfirmation>().HasIndex(c => c.TokenHash).IsUnique();
        b.Entity<EmailConfirmation>().HasIndex(c => c.UserId);

        b.Entity<Session>().HasIndex(s => s.TokenHash).IsUnique();
        b.Entity<Session>().HasIndex(s => s.UserId);
    }
}
