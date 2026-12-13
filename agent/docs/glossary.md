# 用語集

Frost の開発で使う用語と、このプロジェクトでの意味。くわしい決まりは、リンク先のドキュメントにある。

新しい用語を使い始めたり、意味が変わったりしたら、ここも直す。同じものを人によって違う名前で呼ばないようにするため。

## Frost の作り

| 用語 | 意味 |
|---|---|
| Frost.Core | サーバーの処理の中身（投稿、フォロー、権限、データベースの扱いなど）を置くプロジェクト。どの入口からも同じ決まりが通るよう、処理と権限の確かめはここに置く（[policy.md](policy.md)） |
| 入口 | 画面などから呼ばれる、サーバーの受け口。処理の中身は書かず、Frost.Core を呼ぶだけにする |
| BFF | Backend for Frontend。特定の画面のためだけに作る入口 |
| Frost.Web.Bff | web の画面のための入口（BFF）。URL は `/web/...` で始まる。ログインは Cookie で行う |
| Frost.Api | 画面を問わない共通の API。まだ作らない。URL の `/api/...` は、これのために空けてある |
| web | 画面。Vite と React（TypeScript）で作る Web アプリ。Frost.Web.Bff だけを呼ぶ |
| SPA | Single Page Application。ページを読み直さずに画面を切り替える Web アプリ。web はこの形で、ログイン画面もこの中に作る |
| ソリューション | `Server/Frost.slnx`。サーバー側のプロジェクトをまとめたもの |

## SNS の機能

| 用語 | 意味 |
|---|---|
| 投稿 | 利用者が書く短い文章。Frost の中心になるもの |
| フォロー | ほかの利用者の投稿を、自分のタイムラインに流れるようにすること |
| タイムライン | フォローしている人の投稿を、新しい順に並べたもの |
| 連合 | ほかのサーバーの SNS とつながること（ActivityPub など）。Frost はしない |

## アカウント

くわしくは [account.md](account.md)。

| 用語 | 意味 |
|---|---|
| id | ユーザーなどを内部で指す値。UUID v7 で、変わらない。画面には出さない |
| UUID v7 | 時刻を先頭に持つ UUID。推測しにくく、作った順に並ぶ |
| ユーザー名 | ログインやユーザーの指定に使う名前。英数字と `_`。大文字と小文字は区別しない。最初は変更できない |
| 表示名 | プロフィールに出す名前。ユーザー名と違い、自由に付けられる |
| 自己紹介 | プロフィールに書く文章 |
| メールアドレスの確認 | 登録の後に届くメールのリンクを開くこと。済むまでログインできない |
| トークン | メールアドレスの確認やセッションで、本人であることを示すために渡す、推測できない文字列。データベースにはハッシュにして保存する |
| ロック | ログインに続けて失敗したとき、しばらくログインできなくすること（5 回で 5 分） |
| セッション | ログイン状態。`sessions` テーブルの 1 行で、ログインするたびに 1 つできる |
| `frost_session` | セッションのトークンを web に渡す Cookie の名前 |
| `rememberMe` | ログインのときの「ログインしたままにする」。false なら、ブラウザを閉じると Cookie が消える |
| CSRF | ほかのサイトから、ログイン中の利用者になりすまして要求を送らせる攻撃。Cookie を SameSite=Strict にして防ぐ |
| Problem Details | API の誤りを返す形（RFC 9457）。Frost では、誤りの種類を表す `code` と、入力欄ごとの誤り `errors` を付ける |

## サーバーの技術

| 用語 | 意味 |
|---|---|
| .NET | C# のプログラムを動かす土台。Frost は .NET 10 を使う |
| SDK | .NET でプログラムを作るための道具一式（`dotnet` コマンドなど）。開発する PC に要る |
| ランタイム | .NET のプログラムを動かすためのもの。動かす場所（開発する PC、本番）に要る |
| ASP.NET Core | .NET で Web サーバーを作る仕組み。Frost.Web.Bff はこれで作る |
| ASP.NET Core Identity | ASP.NET Core のログインの仕組み。Frost では使わず、ログインの処理を自分たちで書く（[policy.md](policy.md) の「標準の仕組みの使い方」） |
| SignalR | ASP.NET Core のリアルタイム通信の仕組み。方針で使うことにしているが、まだ使っていない |
| OpenAPI | API の仕様を書く形。Frost.Web.Bff から書き出し、web の TypeScript の型を自動で作るのに使う |
| MailKit | メールを送るのに使う部品 |
| SMTP | メールを送るときの決まり。Frost は SMTP でメールを送る |
| パッケージ | NuGet で配られている部品。版は各プロジェクトの `.csproj` に書く |
| 開発環境（Development） | ASP.NET Core の「どこで動いているか」の設定の 1 つ。Development のときだけ `appsettings.Development.json` と `.env` を読む |
| `appsettings.json` | サーバーの設定ファイル。パスワードやトークンは書かない（[development.md](development.md) の「設定」） |

## データベース

くわしくは [policy.md](policy.md) の「データベースの扱い」と、[development.md](development.md) の「テーブルの定義を変える」。

| 用語 | 意味 |
|---|---|
| PostgreSQL | Frost が使うデータベース |
| EF Core | Entity Framework Core。C# からデータベースを扱う仕組み。テーブルの定義も C# で書く |
| Npgsql | EF Core から PostgreSQL を使うための部品 |
| エンティティ | テーブルの 1 行を表す C# のクラス（`User` など）。`Frost.Core/Database/Entities/` に置く |
| `FrostDbContext` | Frost のデータベースへの窓口になるクラス。どのテーブルがあるかを持つ |
| LINQ | C# の中で、データの絞り込みや並べ替えを書く書き方。データベースへの問い合わせは、普段これで書く |
| マイグレーション | テーブルの形を変えるためのコード。C# のモデルを変えたら、`dotnet-ef` で作り、データベースに反映する。`Server/Frost.Core/Database/Migrations/` に入る |
| `dotnet-ef` | EF Core のコマンドラインの道具。マイグレーションを作る・反映する・取り消すのに使う。リポジトリのローカルツール |
| ローカルツール | PC 全体ではなく、リポジトリの中だけで使う `dotnet` の道具。版は `dotnet-tools.json` に書き、`dotnet tool restore` で入れる |
| `schema.sql` | すべてのテーブルの `CREATE TABLE`。EF Core のモデルから書き出したもので、手では書き換えない |
| snake_case | 単語を `_` でつなぐ名前の付け方。テーブルと列の名前はこれになる（`NormalizedEmail` は `normalized_email`） |
| インデックス | 検索を速くするための索引。すべて `Frost.Core/Database/Indexes.cs` に書く |
| 外部キー | ほかのテーブルの行を指す列。Frost では、すべて `ON DELETE RESTRICT` にする |
| カスケード削除 | 親の行を消すと、子の行もまとめて消える動き。Frost では使わない |
| Fluent API | 属性で書けないテーブルの設定（既定値など）を、C# のメソッドで書く書き方 |
| コードポイント | 文字を数える単位。Frost では、文字列の長さをすべてこれで数える（[policy.md](policy.md) の「文字列の長さの数え方」） |

## 開発環境

くわしくは [development.md](development.md)。

| 用語 | 意味 |
|---|---|
| Docker | アプリをコンテナに入れて動かす仕組み。開発では PostgreSQL と Mailpit を動かす |
| コンテナ | アプリと、それが動くのに要るものをまとめて、ほかと切り離して動かす単位 |
| イメージ | コンテナの元になるもの。`compose.yaml` では、ダイジェストで固定する |
| ダイジェスト | イメージの中身から決まる値（`sha256:...`）。同じダイジェストなら、必ず同じ中身になる |
| Docker Compose | いくつかのコンテナをまとめて動かす仕組み。設定は `compose.yaml` |
| Mailpit | 開発用のメールの受け手。送ったメールは外に出ず、http://localhost:8025 で見られる |
| `.env` | 開発用のパスワードなどを書くファイル。コミットしない。`tools/New-DevEnv.ps1` で作る |
| closed-wsl | Windows で、外への通信を閉じた WSL2 の中に Docker を用意する、別のプロジェクト |
| WSL2 | Windows の中で Linux を動かす仕組み |
| VPS | 借りて使う仮想のサーバー。本番は、ここでコンテナを動かす予定（仮） |
| sugar | このリポジトリに入れている、Claude Code 向けのハーネス（作業の決まり）。`.sugar/` は書き換えない |

## テスト

くわしくは [development.md](development.md) の「テスト」。

| 用語 | 意味 |
|---|---|
| xUnit | C# のテストの仕組み |
| 結合テスト | いくつかの部品を組み合わせて動かすテスト。Frost では、テストの中で Frost.Web.Bff を動かし、HTTP で API を呼ぶ |
| `frost_test` | 結合テストが使うデータベース。開発用の PostgreSQL の中に作り、テストのたびに作り直す。開発用のデータベースは `frost` |
| `FrostAppFactory` | 結合テストの中でアプリを動かすためのクラス。データベースを `frost_test` に、メールの送信を `CapturingEmailSender` に差し替える |
| `CapturingEmailSender` | メールを送らずに、送ろうとした中身をためておく部品。テストで使う |
| `SchemaTests` | `schema.sql` と EF Core のモデルが合っているかを確かめるテスト。`FROST_UPDATE_SCHEMA=1` を付けて動かすと、`schema.sql` を書き直す |

## 言い換え

同じものを、文脈によって違う言葉で呼ぶもの。話すときや書くときは、この表に従う。文脈は、話題や書く場面（データベース、画面の文言など）で書く。

| 文脈 | 言葉 | 言い換え |
|---|---|---|
| データベース | 表 | テーブル |
