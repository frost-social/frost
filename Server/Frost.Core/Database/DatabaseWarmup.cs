using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Frost.Core.Database;

/// <summary>
/// サーバーが起動するときに、データベースを 1 回検索しておく。
/// 検索しておかないと、EF Core のモデルを作ることや、接続を開くことを最初の要求の中で行い、その要求だけが約 1 秒遅くなる。
/// 要求を受け付け始める前に呼ぶ。受け付けた後に呼ぶと、準備の途中に来た要求が遅くなる。
/// 設計は server-architecture.md にある。
/// </summary>
public class DatabaseWarmup(IServiceScopeFactory scopes, ILogger<DatabaseWarmup> logger)
{
    /// <summary>
    /// 接続と検索を待つ時間の上限。データベースから答えが返らないときに、起動を長く遅らせないため。
    /// EF Core のモデルを作る時間は、待ち始める前にかかるので、数えない。
    /// </summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// データベースを 1 回検索する。失敗しても例外を投げず、警告のログに残す。
    /// 速くするための準備なので、できなくても、サーバーは起動してよい。
    /// </summary>
    public async Task RunAsync()
    {
        try
        {
            // Timeout を過ぎたら、検索が終わっていなくても、待つのをやめる
            // ・CancellationToken を渡す形にしない。つながるのに答えが返らないとき、Npgsql が接続をあきらめるまで止まらない
            await QueryAsync().WaitAsync(Timeout);
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "起動するときの、データベースの準備に失敗しました。このまま起動します。");
        }
    }

    private async Task QueryAsync()
    {
        // スコープは RunAsync ではなく、ここで作る
        // ・待つのをやめた後も検索は続くので、検索が終わるまで FrostDbContext を捨てないようにする
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FrostDbContext>();
        await db.Users.AnyAsync();
    }
}
