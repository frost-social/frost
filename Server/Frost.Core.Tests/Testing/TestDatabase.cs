using Frost.Core.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using Npgsql;

namespace Frost.Core.Tests.Testing;

/// <summary>
/// テストで使うデータベース。開発用の PostgreSQL の中に、テスト専用のデータベースを作って使う。
/// 開発用のデータベース（frost）のデータを変えないため。接続の設定は、アプリと同じく appsettings.Development.json と .env から読む。
/// Frost.Web.Bff.Tests でも、このファイルをそのまま使う。
/// </summary>
public static class TestDatabase
{
    /// <summary>
    /// テストのプロジェクトごとに、別のデータベースを使う。dotnet test はプロジェクトを並べて動かし、
    /// それぞれが始めにデータベースを作り直すため。
    /// </summary>
    public static string ConnectionString(string database)
    {
        var cs = new NpgsqlConnectionStringBuilder(BaseConnectionString.Value) { Database = database };
        return cs.ConnectionString;
    }

    /// <summary>データベースを消して、マイグレーションで作り直す。テストを始めるときに 1 回呼ぶ。</summary>
    public static async Task RecreateAsync(FrostDbContext db)
    {
        try
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            throw new InvalidOperationException(
                "テスト用のデータベースを用意できません。PostgreSQL を起動してください（docs/running.md の「起動」）。", e);
        }
    }

    private static readonly Lazy<string> BaseConnectionString = new(Build);

    private static string Build()
    {
        var bffDir = FindDirectory(Path.Combine("Server", "Frost.Web.Bff"));
        var repoRoot = Path.GetFullPath(Path.Combine(bffDir, "..", ".."));

        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(bffDir, "appsettings.Development.json"), optional: false)
            // .env を、ExclusionFilters.None を指定して読む（Program.cs と同じ）
            // ・PhysicalFileProvider は、既定では . で始まる名前のファイルを見ないので、そのままでは .env が「ない」ことになる
            .AddIniFile(new PhysicalFileProvider(repoRoot, ExclusionFilters.None), ".env", optional: true, reloadOnChange: false)
            .Build();

        var cs = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("Frost")
            ?? throw new InvalidOperationException("appsettings.Development.json に ConnectionStrings:Frost がありません。"));

        if (string.IsNullOrEmpty(cs.Password))
        {
            cs.Password = configuration["POSTGRES_PASSWORD"]
                ?? throw new InvalidOperationException(".env に POSTGRES_PASSWORD がありません。tools/create-env.mjs で作ってください。");
        }

        return cs.ConnectionString;
    }

    /// <summary>テストを動かしているフォルダーから上へたどり、リポジトリの中の決まった場所を探す。</summary>
    private static string FindDirectory(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(candidate)) return candidate;
        }

        throw new DirectoryNotFoundException($"{relative} が見つかりません。");
    }
}
