using Frost.Core.Database;
using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Tests.Database;

/// <summary>
/// Frost.Core/Database/schema.sql が、EF Core のモデルから作ったテーブルスキーマ（CREATE TABLE の SQL）と一致するかを確かめる。
/// テーブルスキーマを変えたら、schema.sql も書き直す。環境変数 FROST_UPDATE_SCHEMA=1 を付けてこのテストを動かすと、書き直される。
/// </summary>
public class SchemaTests
{
    private const string UpdateVariable = "FROST_UPDATE_SCHEMA";

    [Fact]
    public void SchemaSqlIsUpToDate()
    {
        var expected = GenerateSchema();
        var path = Path.Combine(FindServerDirectory(), "Frost.Core", "Database", "schema.sql");

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            File.WriteAllText(path, expected);
            return;
        }

        Assert.True(File.Exists(path), $"{path} がありません。{UpdateVariable}=1 を付けてテストを動かすと作られます。");
        var actual = File.ReadAllText(path).ReplaceLineEndings("\n");
        Assert.True(expected == actual,
            $"schema.sql がテーブルスキーマと合っていません。{UpdateVariable}=1 を付けてテストを動かすと書き直されます。");
    }

    private static string GenerateSchema()
    {
        // 接続先には、仮の値を書く
        // ・EF Core のモデルから CREATE TABLE の SQL を作るだけなので、データベースにはつながない
        var builder = new DbContextOptionsBuilder<FrostDbContext>();
        FrostDbContext.Configure(builder, "Host=localhost");
        using var db = new FrostDbContext(builder.Options);

        var script = db.Database.GenerateCreateScript().ReplaceLineEndings("\n").Trim();
        return $"""
            -- このファイルは自動で作られる。手で書き換えない。
            -- EF Core のモデル（Server/Frost.Core）から作った、すべてのテーブルスキーマ。
            -- 書き直し方は docs/database.md を見る。

            {script}

            """;
    }

    private static string FindServerDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Frost.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Server フォルダ（Frost.slnx のある所）が見つかりません。");
    }
}
