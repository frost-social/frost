<br />
<p align="center">
<img alt="Frost" width="256" src="assets/frost-logo-text-512.png" />
</p>
<p align="center">
A software of social media.
</p>

## 開発

### 要るもの

- .NET SDK 10.0.4xx（`global.json` で決めている）
- Node.js 24 以上
- Docker（PostgreSQL と Mailpit を動かす）

### 最初の準備

リポジトリのルートで、次を行う。

```
dotnet tool restore
powershell -ExecutionPolicy Bypass -File tools\New-DevEnv.ps1
cd web
npm install
```

`New-DevEnv.ps1` は、`.env.example` から `.env` を作り、開発用のデータベースのパスワードにランダムな値を入れる。`.env` はコミットしない。

### 起動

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

### テスト

PostgreSQL を起動しておく。テスト専用のデータベース（`frost_test_core`、`frost_test_bff` など）を使うので、開発用のデータは変わらない。

```
cd Server
dotnet test
```

テーブルの定義を変えたら、環境変数 `FROST_UPDATE_SCHEMA=1` を付けてテストを動かし、`Server/Frost.Core/Database/schema.sql` を書き直す。

### 設計のドキュメント

コードのコメントに出てくる設計のドキュメント（`login.md` など）は、公開していない。

## License
MIT
