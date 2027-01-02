using Frost.Core;
using Frost.Core.Database;
using Frost.Web.Bff.Accounts;
using Frost.Web.Bff.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    // 開発環境では、リポジトリのルートの .env を、INI ファイルとして読む
    // ・compose.yaml も同じ .env を読むので、パスワードを書く場所が 1 か所で済む
    // ・.env は KEY=値 の形なので、INI ファイルとして読める
    // ・ExclusionFilters.None を指定する。指定しないと、PhysicalFileProvider は . で始まる名前のファイルを除くので、.env がないことになる
    var repoRoot = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", ".."));
    builder.Configuration.AddIniFile(
        new PhysicalFileProvider(repoRoot, ExclusionFilters.None), ".env", optional: true, reloadOnChange: false);

    // 接続文字列にパスワードがなければ、.env の POSTGRES_PASSWORD を足す
    var connectionString = builder.Configuration.GetConnectionString("Frost");
    if (connectionString is not null)
    {
        var cs = new NpgsqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrEmpty(cs.Password))
        {
            cs.Password = builder.Configuration["POSTGRES_PASSWORD"];
            builder.Configuration["ConnectionStrings:Frost"] = cs.ConnectionString;
        }
    }
}

builder.Services.AddOpenApi();
builder.Services.AddFrostErrorHandling();

builder.Services.AddFrostCore(builder.Configuration);

// Cookie（frost_session）のトークンでログイン状態を確かめる、認証ハンドラーを登録する
// ・ログインしていなければ 401、権限がなければ 403 を返す（AuthenticationHandler の既定の動き）
// ・401 の本文（code の unauthenticated）は、ErrorHandling が付ける
builder.Services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null);

builder.Services.AddAuthorization();

var app = builder.Build();

// エラーの返事を errors の形にする。UseAuthentication と UseAuthorization より先に呼ぶ
// ・後に呼ぶと、ログインしていなくて UseAuthorization で止まった要求の 401 に、本文が付かない
app.UseFrostErrorHandling();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapAccountEndpoints();

// 要求を受け付け始める前に、データベースの準備を済ませる
await app.Services.GetRequiredService<DatabaseWarmup>().RunAsync();

app.Run();
