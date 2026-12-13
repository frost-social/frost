using Frost.Core.Database;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Tests.Database;

/// <summary>
/// agent/docs/schema.sql が、EF Core のモデルから書き出したテーブルの形と一致するかを確かめる。
/// テーブルの定義を変えたら、環境変数 FROST_UPDATE_SCHEMA=1 を付けてテストを動かすと、schema.sql を書き直す。
/// </summary>
public class SchemaTests
{
    private const string UpdateVariable = "FROST_UPDATE_SCHEMA";

    [Fact]
    public void SchemaSqlIsUpToDate()
    {
        var expected = GenerateSchema();
        var path = Path.Combine(FindRepositoryRoot(), "agent", "docs", "schema.sql");

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            File.WriteAllText(path, expected);
            return;
        }

        Assert.True(File.Exists(path), $"{path} がありません。{UpdateVariable}=1 を付けてテストを動かすと作られます。");
        var actual = File.ReadAllText(path).ReplaceLineEndings("\n");
        Assert.True(expected == actual,
            $"schema.sql がテーブルの定義と合っていません。{UpdateVariable}=1 を付けてテストを動かすと書き直されます。");
    }

    private static string GenerateSchema()
    {
        // テーブルの形を書き出すだけなので、データベースにはつながない
        var builder = new DbContextOptionsBuilder<FrostDbContext>();
        FrostDbContext.Configure(builder, "Host=localhost");
        using var db = new FrostDbContext(builder.Options);

        var script = db.Database.GenerateCreateScript().ReplaceLineEndings("\n").Trim();
        return $"""
            -- このファイルは自動で作られる。手で書き換えない。
            -- EF Core のモデル（Server/Frost.Core）から書き出した、すべてのテーブルの形。
            -- 書き直し方は agent/docs/development.md の「テーブルの定義を変える」を見る。

            {script}

            """;
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("リポジトリのルート（AGENTS.md のある所）が見つかりません。");
    }
}
