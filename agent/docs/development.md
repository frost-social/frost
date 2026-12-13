# 開発環境

開発環境の準備、起動の仕方、よく使う手順。

## 要るもの

- .NET SDK 10
- Node.js 24 以上
- Docker（Docker Engine と Docker Compose。PostgreSQL と Mailpit を動かす）。Windows では、別のプロジェクト closed-wsl で、Docker を用意することを前提にする。自分で用意してもよい。closed-wsl の置き場所は、開発者に聞く。
- エディターは VS Code。リポジトリを開くと、勧める拡張機能（`.vscode/extensions.json`）を入れるよう案内される。
  - C# Dev Kit: C# の編集、ビルド、デバッグ、テスト
  - REST Client: `.http` ファイルで API を試す

## 最初の準備

1. ツールを入れる（リポジトリのルートで）。`dotnet-ef` がリポジトリのローカルツールとして入る。

   ```
   dotnet tool restore
   ```

2. 開発用のデータベースのパスワードを、`.env` に書く。パスワードはリポジトリに入れない。

   次のスクリプトが、`.env.example` を写して `.env` を作り、`POSTGRES_PASSWORD` などの `_PASSWORD` で終わる項目に、ランダムな値を入れる。値は画面に出さない。`.env` がすでにあれば、上書きせずに止まる。

   ```
   powershell -ExecutionPolicy Bypass -File tools\New-DevEnv.ps1
   ```

   `.env` は `.gitignore` で除いてある。`compose.yaml` と Frost.Web.Bff の両方が、ここから読む。`compose.yaml` は、書いていないと起動しない。

   パスワードは、PostgreSQL を最初に起動したときにデータベースに保存される。あとで `.env` を変えても、データベースのパスワードは変わらない。変えるときは、`docker compose down -v` でデータごと消し、`.env` も消してから、スクリプトで作り直して起動し直す。

3. web の依存パッケージを入れる。

   ```
   cd web
   npm install
   ```

## 起動

1. PostgreSQL と Mailpit を起動する（リポジトリのルートで）。

   ```
   docker compose up -d
   ```

2. データベースのテーブルを作る、または最新にする。`-- --environment Development` は、開発中の設定（`.env` のパスワードなど）で動かすために付ける。

   ```
   cd Server
   dotnet ef database update --project Frost.Core --startup-project Frost.Web.Bff -- --environment Development
   ```

3. サーバー（Frost.Web.Bff）を起動する。http://localhost:5070 で動く。

   ```
   cd Server
   dotnet run --project Frost.Web.Bff
   ```

4. 画面を起動する。http://localhost:5173 で動く。

   ```
   cd web
   npm run dev
   ```

## 動いているもの

| もの | URL | 用途 |
|---|---|---|
| Frost.Web.Bff | http://localhost:5070 | web 用の入口 |
| OpenAPI | http://localhost:5070/openapi/v1.json | API の仕様。開発中だけ出す |
| web | http://localhost:5173 | 画面 |
| PostgreSQL | localhost:5432 | データベース |
| Mailpit | http://localhost:8025 | 送ったメールを見る。SMTP は localhost:1025 |

API を手で試すときは、`Server/Frost.Web.Bff/Frost.Web.Bff.http` を VS Code の REST Client などで開く。

## 設定

Frost.Web.Bff の設定は `appsettings.json`、`appsettings.Development.json`、`.env`（開発中だけ）、環境変数から読む。あとのものが前のものを上書きする。

`.env` は、リポジトリのルートにあるものを INI ファイルとして読む（`Program.cs`）。そのため、書けるのは `KEY=値` の形だけ。`export` や `${VAR}` は使えない。

| 名前 | 内容 | 開発中の置き場所 |
|---|---|---|
| `ConnectionStrings:Frost` | PostgreSQL への接続文字列。開発中はパスワードを含めない | appsettings.Development.json |
| `POSTGRES_PASSWORD` | 開発用のデータベースのパスワード。接続文字列にパスワードがないとき、開発中だけ足す | `.env` |
| `Frost:WebBaseUrl` | web の画面の URL。メールに載せるリンクに使う | appsettings.Development.json |
| `Smtp:Host`、`Smtp:Port` | メールの送り先 | appsettings.Development.json（Mailpit） |
| `Smtp:Security` | `None`、`StartTls`、`SslOnConnect`、`Auto` のどれか | appsettings.Development.json |
| `Smtp:UserName`、`Smtp:Password` | SMTP の認証。要らなければ書かない | 本番では環境変数など。リポジトリに入れない |
| `Smtp:From` | 送り主 | appsettings.Development.json |

パスワードやトークンは、設定ファイルに書かない。開発中は `.env`、本番では環境変数などに置く。

## テーブルの定義を変える

エンティティや `FrostDbContext` を変えたら、マイグレーションを作って反映する。マイグレーションは `Server/Frost.Core/Database/Migrations/` に入る。

```
cd Server
dotnet ef migrations add <変更の名前> --project Frost.Core --startup-project Frost.Web.Bff --output-dir Database/Migrations -- --environment Development
dotnet ef database update --project Frost.Core --startup-project Frost.Web.Bff -- --environment Development
```

あわせて、テーブルの形の一覧 [schema.sql](schema.sql) を書き直す。schema.sql は、EF Core のモデルから書き出した、すべてのテーブルの `CREATE TABLE`。手では書き換えない。

```
cd Server
FROST_UPDATE_SCHEMA=1 dotnet test        # bash
$env:FROST_UPDATE_SCHEMA=1; dotnet test  # PowerShell（終わったら Remove-Item env:FROST_UPDATE_SCHEMA）
```

書き直し忘れると、テスト（`SchemaTests`）が失敗する。

まだコミットしていないマイグレーションを取り消すときは `dotnet ef migrations remove`（同じ `--project`、`--startup-project`、`-- --environment Development` を付ける）。

テーブルや列の名前は、`UseSnakeCaseNamingConvention` で snake_case になる（例: `NormalizedEmail` は `normalized_email`）。SQL を直接書くときは、この名前を使う。

## テスト

```
cd Server
dotnet test
```

テストは xUnit で、次の 2 つのプロジェクトにある。

| プロジェクト | 中身 | 要るもの |
|---|---|---|
| `Server/Frost.Core.Tests/` | Core のテスト（schema.sql と EF Core のモデルが合っているか、入力の確かめ、パスワードのハッシュ） | なし |
| `Server/Frost.Web.Bff.Tests/` | API の結合テスト。テストの中で Frost.Web.Bff を動かし、HTTP で呼ぶ（アカウントの登録からログアウトまで、ロック、セッション） | PostgreSQL（「起動」の 1 番） |

結合テストは、開発用の PostgreSQL の中に、テスト専用のデータベース `frost_test` を作って使う。テストを始めるたびに消して作り直すので、開発用のデータベース `frost` は変わらない。接続の設定は、アプリと同じく `appsettings.Development.json` と `.env` から読む。PostgreSQL が動いていなければ、「PostgreSQL を起動してください」と出して失敗する。

結合テストでは、メールは送らない。送る部品（`IEmailSender`）を、送ろうとした中身をためておくもの（`CapturingEmailSender`）に差し替え、確認のメールのリンクを、そこから取り出す。

## サーバーのコードの置き場所

| 場所 | 中身 |
|---|---|
| `Frost.Core/Database/` | `FrostDbContext`、エンティティ（`Entities/`）、インデックス（`Indexes.cs`）、外部キーの削除の動き（`ForeignKeys.cs`）、マイグレーション |
| `Frost.Core/Accounts/` | アカウントの決まりと処理（登録、確認、ログインの確かめ）、セッション、パスワードのハッシュ（`PasswordHasher.cs`）、トークン（`SecretToken.cs`） |
| `Frost.Core/Mail/` | メールの送信 |
| `Frost.Core/Common/` | 特定の機能のものではない、共通のもの。Frost 独自の設定（`FrostOptions.cs`。`Frost:WebBaseUrl` など）、文字列を扱う処理（`TextUtility.cs`。長さをコードポイントで数えるなど） |
| `Frost.Core/ServiceCollectionExtensions.cs` | Core の部品の登録（`AddFrostCore`） |
| `Frost.Web.Bff/Program.cs` | 起動と、ログイン状態の確かめ方などの入口の設定 |
| `Frost.Web.Bff/Accounts/` | アカウントの API、Cookie からログイン状態を確かめる部品（`SessionAuthenticationHandler.cs`）、セッションの Cookie（`SessionCookie.cs`） |
| `Frost.Core.Tests/` | Core のテスト。フォルダは、テストする側（`Frost.Core/`）に合わせる |
| `Frost.Web.Bff.Tests/` | API の結合テスト。フォルダは、テストする側（`Frost.Web.Bff/`）に合わせる |
| `Frost.Web.Bff.Tests/Testing/` | 結合テストの準備用の部品。テストの中で動かすアプリの設定（`FrostAppFactory.cs`）、テスト用のデータベース（`TestDatabase.cs`）、メールを送らずにためておく部品（`CapturingEmailSender.cs`） |
