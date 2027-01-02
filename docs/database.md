# データベース

## マイグレーション

テーブルスキーマは、EF Core のマイグレーションで管理する。マイグレーションは、テーブルスキーマを変えるためのコードで、`Server/Frost.Core/Database/Migrations/` に入る。

手順を始める前に、[setup.md](setup.md) の「最初の準備」を済ませ、[running.md](running.md) の「起動」の 1 で PostgreSQL を起動しておく。コマンドは、どれも `Server/` で動かす。

### マイグレーションの追加

1. エンティティ（`Frost.Core/Database/Entities/`）や `FrostDbContext` などを変える。列やインデックスをどのファイルに書くかは、`FrostDbContext` のコメントにある。

2. マイグレーションを作る。

   ```
   dotnet ef migrations add <変更の名前> --project Frost.Core --startup-project Frost.Web.Bff --output-dir Database/Migrations -- --environment Development
   ```

   名前は、何を変えるかを英語で書く（`AddSessionPersistent` など）。作られたコードを読み、変えたかったことだけが入っているかを確かめる。

3. 開発用のデータベースに適用する。

   ```
   dotnet ef database update --project Frost.Core --startup-project Frost.Web.Bff -- --environment Development
   ```

4. `Frost.Core/Database/schema.sql` を書き直す。環境変数 `FROST_UPDATE_SCHEMA=1` を付けてテストを動かすと、書き直される。

   bash:

   ```
   FROST_UPDATE_SCHEMA=1 dotnet test
   ```

   PowerShell:

   ```
   $env:FROST_UPDATE_SCHEMA=1
   dotnet test
   Remove-Item env:FROST_UPDATE_SCHEMA
   ```

   `schema.sql` は、すべてのテーブルの `CREATE TABLE` を読むためのファイルで、手では書き換えない。書き直し忘れると、テスト（`SchemaTests`）が失敗する。

エンティティなどの変更、マイグレーション、`schema.sql` は、一緒にコミットする。

### マイグレーションの取り消し

最後に作ったマイグレーションを、コミットする前に取り消すときの手順。

1. データベースに適用してあれば、1 つ前のマイグレーションまで戻す。適用していなければ、2 へ進む。

   ```
   dotnet ef database update <1 つ前のマイグレーションの名前> --project Frost.Core --startup-project Frost.Web.Bff -- --environment Development
   ```

   取り消すマイグレーションで足した列やテーブルは、中のデータごと消える。

2. マイグレーションのファイルを消す。

   ```
   dotnet ef migrations remove --project Frost.Core --startup-project Frost.Web.Bff -- --environment Development
   ```

3. エンティティなどの変更は残っているので、要らなければ元に戻す。`schema.sql` を書き直してあれば、もう一度書き直す。
