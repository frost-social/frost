using Frost.Core.Database;
using Frost.Core.Database.Entities;
using Frost.Core.Tests.Testing;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Tests.Database;

/// <summary>
/// 行の版（xmin）を比べて、読んでから保存するまでのあいだの書き換えを検出できるかを確かめる。
/// 設計は data-consistency.md にある。
/// </summary>
[Collection(CoreCollection.Name)]
public class RowVersionTests(CoreFixture core)
{
    [Fact]
    public void すべてのテーブルで_行の版を比べる()
    {
        using var db = NewContext();

        Assert.All(db.Model.GetEntityTypes(), entity =>
        {
            var version = entity.FindProperty(RowVersions.PropertyName);
            Assert.True(version?.IsConcurrencyToken, $"{entity.GetTableName()} が行の版を比べていない");
            Assert.Equal("xmin", version!.GetColumnName());
        });
    }

    [Fact]
    public async Task 読んだ後にほかの要求が同じ行を書き換えていたら_保存が失敗する()
    {
        var userName = await NewUser();

        await using var first = NewContext();
        var user = await first.Users.SingleAsync(u => u.UserName == userName);

        // first が読んだ後に、ほかの要求が同じ行を書き換える
        await using (var second = NewContext())
        {
            var same = await second.Users.SingleAsync(u => u.UserName == userName);
            same.Bio = "changed by second";
            await second.SaveChangesAsync();
        }

        user.Bio = "changed by first";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => first.SaveChangesAsync());

        await using var check = NewContext();
        Assert.Equal("changed by second", (await check.Users.SingleAsync(u => u.UserName == userName)).Bio);
    }

    [Fact]
    public async Task 書き換えがなければ_続けて何度でも保存できる()
    {
        var userName = await NewUser();

        await using var db = NewContext();
        var user = await db.Users.SingleAsync(u => u.UserName == userName);
        user.Bio = "first";
        await db.SaveChangesAsync();

        // 続けて保存しても通る
        // ・保存すると版が変わるが、EF Core が新しい版を読み直している
        user.Bio = "second";
        await db.SaveChangesAsync();
    }

    private static FrostDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<FrostDbContext>();
        FrostDbContext.Configure(options, TestDatabase.ConnectionString(CoreFixture.DatabaseName));
        return new FrostDbContext(options.Options);
    }

    private Task<string> NewUser()
    {
        return core.Run<FrostDbContext, string>(async db =>
        {
            var id = Guid.NewGuid().ToString("N")[..12];
            db.Users.Add(new User
            {
                UserName = $"t_{id}",
                NormalizedUserName = $"t_{id}",
                Email = $"t_{id}@example.com",
                NormalizedEmail = $"t_{id}@example.com",
                PasswordHash = "unused",
                CreatedAt = DateTimeOffset.UtcNow,
            });

            await db.SaveChangesAsync();
            return $"t_{id}";
        });
    }
}
