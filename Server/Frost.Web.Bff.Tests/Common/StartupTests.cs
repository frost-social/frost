using System.Data.Common;
using Frost.Core.Database;
using Frost.Web.Bff.Tests.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Frost.Web.Bff.Tests.Common;

/// <summary>
/// サーバーが起動するときに、データベースの準備（DatabaseWarmup）を行うかを確かめる。
/// 設計は server-architecture.md にある。
/// </summary>
[Collection(BffCollection.Name)]
public class StartupTests(FrostAppFactory factory)
{
    [Fact]
    public void 起動すると_要求が来る前に_データベースを1回検索する()
    {
        // CreateClient でサーバーが起動する。要求は送らない
        var queries = new QueryCounter();
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.ConfigureDbContext<FrostDbContext>(o => o.AddInterceptors(queries)))).CreateClient();

        Assert.Equal(1, queries.Count);
    }

    /// <summary>データベースに送った検索の数を数える。</summary>
    private class QueryCounter : DbCommandInterceptor
    {
        private int count;

        public int Count => count;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            Interlocked.Increment(ref count);
            return ValueTask.FromResult(result);
        }
    }
}
