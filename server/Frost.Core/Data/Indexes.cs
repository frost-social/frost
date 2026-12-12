using Frost.Core.Accounts;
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
        // users: 重複の確かめと、ログインのときの検索に使う。
        // 同時に登録されても重複しないよう、一意にする
        b.Entity<User>().HasIndex(u => u.NormalizedUserName).IsUnique();
        b.Entity<User>().HasIndex(u => u.NormalizedEmail).IsUnique();

        // email_confirmations: 確認のときはトークンで探し、送り直すときはユーザーで探して消す
        b.Entity<EmailConfirmation>().HasIndex(c => c.TokenHash).IsUnique();
        b.Entity<EmailConfirmation>().HasIndex(c => c.UserId);

        // sessions: 要求のたびにトークンで探す。ユーザーの全部のセッションを消すときはユーザーで探す
        b.Entity<Session>().HasIndex(s => s.TokenHash).IsUnique();
        b.Entity<Session>().HasIndex(s => s.UserId);
    }
}
