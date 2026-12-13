using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using Npgsql;

namespace Frost.Web.Bff.Tests.Testing;

/// <summary>
/// テストで使うデータベース。開発用の PostgreSQL の中に、テスト専用のデータベースを作って使う。
/// 開発用のデータを汚さないため。接続の設定は、アプリと同じく appsettings.Development.json と .env から読む。
/// </summary>
public static class TestDatabase
{
    public const string Name = "frost_test";

    public static string ConnectionString { get; } = Build();

    private static string Build()
    {
        var bffDir = FindDirectory(Path.Combine("Server", "Frost.Web.Bff"));
        var repoRoot = Path.GetFullPath(Path.Combine(bffDir, "..", ".."));

        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(bffDir, "appsettings.Development.json"), optional: false)
            // .env は . で始まるので、見ないファイルの決まりを外して読む（Program.cs と同じ）
            .AddIniFile(new PhysicalFileProvider(repoRoot, ExclusionFilters.None), ".env", optional: true, reloadOnChange: false)
            .Build();

        var cs = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("Frost")
            ?? throw new InvalidOperationException("appsettings.Development.json に ConnectionStrings:Frost がありません。"));
        if (string.IsNullOrEmpty(cs.Password))
            cs.Password = configuration["POSTGRES_PASSWORD"]
                ?? throw new InvalidOperationException(".env に POSTGRES_PASSWORD がありません。tools/New-DevEnv.ps1 で作ってください。");
        cs.Database = Name;
        return cs.ConnectionString;
    }

    /// <summary>テストを動かしているフォルダーから上へたどり、リポジトリの中の決まった場所を探す。</summary>
    private static string FindDirectory(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(candidate))
                return candidate;
        }
        throw new DirectoryNotFoundException($"{relative} が見つかりません。");
    }
}
