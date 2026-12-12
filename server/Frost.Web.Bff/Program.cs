using Frost.Core;
using Frost.Web.Bff.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    // 開発中は、リポジトリのルートの .env を読む。KEY=値 の形なので、INI ファイルとして読める。
    // パスワードを .env の 1 か所にだけ書き、compose と同じ値を使うため。
    // ファイルを読む部品（PhysicalFileProvider）は、既定では . で始まる名前のファイルを見ない。
    // そのままでは .env が「ない」ことになるので、見ないファイルの決まり（ExclusionFilters）を外して読む。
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
builder.Services.AddProblemDetails();

builder.Services.AddFrostCore(builder.Configuration)
    .AddSignInManager()
    .AddDefaultTokenProviders();

// ログイン状態は Cookie で持つ
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.Name = "frost_session";
    o.Cookie.HttpOnly = true;
    // ほかのサイトから送られた要求には Cookie を付けない。CSRF を防ぐため
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromDays(30);
    o.SlidingExpiration = true;

    // API なので、ログイン画面へ移す代わりに 401 と 403 を返す
    o.Events.OnRedirectToLogin = ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    o.Events.OnRedirectToAccessDenied = ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapAccountEndpoints();

app.Run();
