# 準備

## 要るもの

次のものをインストールする。

- .NET SDK 10.0.4xx（`global.json` で決めている）
- Node.js 24 以上
- Docker（PostgreSQL と Mailpit を動かす）

## 最初の準備

リポジトリのルートで、次を行う。

```
dotnet tool restore
dotnet restore Server/Frost.slnx
powershell -ExecutionPolicy Bypass -File tools\New-DevEnv.ps1
cd web
npm install
```

`dotnet restore` は、NuGet パッケージを復元する。復元していないと、[running.md](running.md) の「起動」の 2 の `dotnet ef` が失敗する。

`New-DevEnv.ps1` は、`.env.example` から `.env` を作り、開発用のデータベースのパスワードにランダムな値を入れる。`.env` はコミットしない。
