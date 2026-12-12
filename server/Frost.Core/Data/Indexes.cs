using Frost.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Data;

/// <summary>
/// すべてのテーブルのインデックス。一意のものも含めて、インデックスはここにだけ書く（[Index] 属性は使わない）。
/// </summary>
public static class Indexes
{
    public static void Configure(ModelBuilder b)
    {
        // users
        // UserNameIndex（normalized_user_name、一意）は Identity が作る。
        // EmailIndex は Identity の既定では一意でないので、同時に登録されても重複しないよう一意にする
        b.Entity<User>().HasIndex(u => u.NormalizedEmail)
            .HasDatabaseName("EmailIndex")
            .IsUnique();
    }
}
