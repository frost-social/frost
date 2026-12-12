# 全体の方針

Frost は SNS を開発するプロジェクト。このファイルには、開発の土台になる方針と、それを選んだ理由を書く。方針を変えるときは、開発者に確認してからこのファイルを更新する。

## 決めたこと

| 項目 | 方針 | 理由 |
|---|---|---|
| SNS の形 | 短い投稿とタイムラインが中心（X や Mastodon のような形） | 仕組みがいちばん単純で、ほかの形にも広げやすい |
| 連合 | しない（ActivityPub などには対応しない） | 単体のサーバーとして作る |
| サーバー | C#（ASP.NET Core） | 速く、データベース（Entity Framework Core）、リアルタイム通信（SignalR）、ログイン（ASP.NET Core Identity）が公式にそろう |
| .NET | .NET 10（長期サポート版。2028 年 11 月までサポート） | 長く使うプロジェクトなので、サポートが長い版を使う |
| 画面 | Web アプリ。Vite と React（TypeScript） | 作るものが 1 つで済み、スマホでもブラウザで使える。Next.js にしないのは、C# のほかに Node.js のサーバーを動かさずに済むため |
| データベース | PostgreSQL | 全文検索や JSON を扱う機能がそろう |
| 前の Frost | 使わず、一から作る | |
| 本番の動かし方（仮） | VPS で、コンテナ（Docker Compose）で動かす | Azure などのクラウドより費用が安い（2026 年 12 月の比較で、小さな構成なら数分の一）。コンテナにしておけば、利用者が増えたときにクラウドへ移しやすい |

## サーバーと画面の型

サーバーと画面は言語が違うので、型を直接は共有できない。ASP.NET Core から API の仕様（OpenAPI）を出力し、そこから画面側の TypeScript の型を自動で作る。型を手で書き写さない。

## ディレクトリ構成

1 つのリポジトリにまとめる。

```
server/        C#（ASP.NET Core）。ソリューションは Frost.slnx
  Frost.Core/      処理の中身（投稿、フォロー、権限、DB の扱いなど）
  Frost.Web.Bff/   web 用の入口（BFF）。Core を直接呼ぶだけで、処理の中身は書かない
web/               React（Vite）。Frost.Web.Bff だけを呼ぶ
agent/docs/        方針や設計
compose.yaml       PostgreSQL などを Docker で動かす
tools/             開発を助けるスクリプト
```

## サーバーの入口

- 最初は web 用の BFF（Frost.Web.Bff）だけを作る。画面を問わない共通の API（Frost.Api）は、まだ作らない。
- web は Frost.Web.Bff だけを呼ぶ。ログインは Cookie で行う。ログイン画面も web の SPA の中に作る。
- Frost.Web.Bff の URL は `/web/...` にする（例: `/web/account/login`）。誰のための入口かを表すため。`/api/...` は、画面を問わない共通の API（Frost.Api）のために空けておく。
- Frost.Web.Bff は Core を直接呼ぶ。HTTP でほかの API を呼んで中継はしない。
- サーバー側で動くもの（ほかの入口や、認可サーバーなど）を足すときは、`server/` の下に、同じソリューションのプロジェクトとして足す。
- 処理の中身と権限の確かめは Core に置く。あとで入口（mobile 用の入口や Frost.Api など）を足したとき、どの入口からも同じ決まりが通るようにするため。

## 文字列の長さの数え方

- 文字列の長さは、すべてコードポイントで数える。サーバーでも画面でも同じ。
- サーバー（C#）では `Frost.Core.Text.TextLength.Count` を使う。`string.Length` は UTF-16 の単位で数え、絵文字などを 2 と数えるので、長さの確かめには使わない。
- 画面（TypeScript）では `[...text].length` で数える。`text.length` と、HTML の入力欄の `maxlength` は UTF-16 の単位で数えるので、そのままでは使わない。
- PostgreSQL の `varchar(n)` もコードポイントで数えるので、同じ上限で揃えれば、確かめを通った値がデータベースで溢れることはない。
- 組み合わせでできた絵文字（家族の絵文字など）は、見た目は 1 文字でも、いくつかの文字として数える。

## データベースの扱い

- EF Core で扱う。PostgreSQL 用のプロバイダー（Npgsql.EntityFrameworkCore.PostgreSQL）を使う。
- 普段は LINQ で書く。タイムラインなど、SQL のほうが分かりやすく速い所だけ、`FromSql` や `SqlQuery` で SQL を直接書く。
- SQL には、値を必ずパラメーターとして渡す。`Raw` の付くメソッド（`FromSqlRaw` など）に、入力から組み立てた文字列を渡さない。SQL インジェクションを防ぐため。
- テーブルの形は EF Core のマイグレーションで管理する。
- `DbContext` とエンティティは `Frost.Core` に置く。
- テーブルの定義は、次のように書き分ける。テーブルの定義が散らばって分かりにくくならないよう、置き場所をそろえるため。
  - 列（長さ、外部キー、削除の動きなど）は、エンティティのクラスに属性で書く。
  - インデックスは、一意のものも含めて `Frost.Core/Data/Indexes.cs` にだけ書く。`[Index]` 属性は使わない。すべてのテーブルのインデックスを 1 か所で見渡し、クエリと見比べて決めるため。
  - 属性で書けないそのほかの設定（既定値、チェック制約など）は、要るテーブルだけ、テーブルごとの設定ファイル（`IEntityTypeConfiguration`）に Fluent API で書く。
  - Identity のテーブルの名前は `Frost.Core/Data/IdentityTables.cs` で変える。
- 外部キーはカスケード削除にしない。すべて `ON DELETE RESTRICT` にする（`Frost.Core/Data/ForeignKeys.cs` で一括で当てる。例外は作れない）。親の行を消すと、知らないうちに子の行までまとめて消えることを防ぐため。親を消すときは、子の行を先に、処理の中で明示的に消す。
- すべてのテーブルの形は、EF Core のモデルから書き出した [schema.sql](schema.sql) で読める。テーブルの定義を変えたら書き直す。書き直し忘れはテストで分かる。

## 最初に作る機能

1. アカウント登録とログイン（設計は [account.md](account.md)）
2. 投稿
3. フォロー
4. タイムライン（フォローしている人の投稿）

いいね、返信、通知などは、これらができてから足す。
