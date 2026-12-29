# 起動とテスト

先に、[setup.md](setup.md) の準備を済ませておく。

## 起動

1. PostgreSQL と Mailpit を起動する（リポジトリのルートで）。

   ```
   docker compose up -d
   ```

2. データベースのテーブルを作る、または最新にする。

   ```
   cd Server
   dotnet ef database update --project Frost.Core --startup-project Frost.Web.Bff -- --environment Development
   ```

3. サーバーを起動する（http://localhost:5070）。

   ```
   cd Server
   dotnet run --project Frost.Web.Bff
   ```

4. 画面を起動する（http://localhost:5173）。

   ```
   cd web
   npm run dev
   ```

送ったメールは、Mailpit（http://localhost:8025）で見られる。

## テスト

PostgreSQL を起動しておく（「起動」の 1）。テスト専用のデータベース（`frost_test_core`、`frost_test_bff` など）を使うので、開発用のデータは変わらない。

```
cd Server
dotnet test
```
