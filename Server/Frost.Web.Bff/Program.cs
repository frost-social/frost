using Frost.Core;
using Frost.Web.Bff.Accounts;
using Frost.Web.Bff.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    // 開発中は、リポジトリのルートの .env を、見ないファイルの決まり（ExclusionFilters）を外して、INI ファイルとして読む
    // ・パスワードを .env の 1 か所にだけ書き、compose と同じ値を使う
    // ・.env は KEY=値 の形なので、INI ファイルとして読める
    // ・ファイルを読む部品（PhysicalFileProvider）は、既定では . で始まる名前のファイルを見ないので、そのままでは .env が「ない」ことになる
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

// ログイン状態は、Cookie（frost_session）のトークンで、データベースのセッションを探して確かめる。
// ログインしていなければ 401、権限がなければ 403 を返す（AuthenticationHandler の既定の動き）。
// 401 の中身（code の unauthenticated）は、ErrorHandling が付ける
builder.Services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization();

var app = builder.Build();

app.UseFrostErrorHandling();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapAccountEndpoints();

app.Run();
