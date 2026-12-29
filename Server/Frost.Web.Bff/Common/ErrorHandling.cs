using Frost.Core.Common;
using Microsoft.AspNetCore.Diagnostics;

namespace Frost.Web.Bff.Common;

/// <summary>
/// サービスの結果が返らないエラー（ログインしていない、壊れた要求、ない URL、ほかの要求との重なり、予期しない例外）も、
/// サービスのエラーと同じ errors の形で返す。画面が、どのエラーも同じ読み方で扱えるようにするため。
/// API ごとには書かず、ここで Frost.Web.Bff のすべての API に付ける。開発環境でも、本番環境と同じ形にする。
/// 設計は server-architecture.md にある。
/// </summary>
public static class ErrorHandling
{
    public static readonly ServiceError Unauthenticated = new("unauthenticated", "Authentication is required.");
    public static readonly ServiceError InvalidRequest = new("invalid_request", "The request is not valid.");
    public static readonly ServiceError NotFound = new("not_found", "The requested URL was not found.");
    public static readonly ServiceError InternalError = new("internal_error", "An unexpected error occurred.");

    public static IServiceCollection AddFrostErrorHandling(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddExceptionHandler<UnexpectedErrorHandler>();

        // 要求の JSON を読めなかったときは、本番環境でも例外にして、UseExceptionHandler で 400 の返事にする
        // ・既定では、本番環境では本文のない 400 を返す
        services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
        return services;
    }

    public static WebApplication UseFrostErrorHandling(this WebApplication app)
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            // 壊れた要求と、ほかの要求との重なりは、エラーとしてログに出さない
            // ・サーバーの不具合ではない
            SuppressDiagnosticsCallback = c => c.Exception is BadHttpRequestException
                || CommonErrors.FromException(c.Exception) is not null,
        });

        // 本文のないまま返ろうとしたエラーに、Problem Details の本文を付ける。ログインの要る API を、ログインせずに呼んだときの 401 など
        app.UseStatusCodePages(async context =>
        {
            var http = context.HttpContext;
            ServiceError? error = http.Response.StatusCode switch
            {
                StatusCodes.Status401Unauthorized => Unauthenticated,
                StatusCodes.Status404NotFound => NotFound,
                _ => null,
            };

            if (error is not null)
            {
                await ErrorResponse.Create(http.Response.StatusCode, [error]).ExecuteAsync(http);
                return;
            }

            // そのほかの状態コードは、ASP.NET Core の既定の Problem Details にする
            await http.RequestServices.GetRequiredService<IProblemDetailsService>()
                .WriteAsync(new ProblemDetailsContext { HttpContext = http });
        });

        return app;
    }

    /// <summary>
    /// 例外を返事にする。例外の中身は返事に含めず、サーバーのログに出す（ログは UseExceptionHandler が出す）。
    /// </summary>
    private class UnexpectedErrorHandler : IExceptionHandler
    {
        public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
        {
            if (exception is BadHttpRequestException { StatusCode: StatusCodes.Status400BadRequest })
            {
                await ErrorResponse.Create(StatusCodes.Status400BadRequest, [InvalidRequest]).ExecuteAsync(http);
                return true;
            }

            // ほかの要求との重なりのような、ServiceError として返す例外は、そのエラーの返事にする
            // ・トランザクションはもう取り消されている
            if (CommonErrors.FromException(exception) is { } known)
            {
                await ErrorResponse.From(ServiceResult.Failed(known)).ExecuteAsync(http);
                return true;
            }

            await ErrorResponse.Create(StatusCodes.Status500InternalServerError, [InternalError]).ExecuteAsync(http);
            return true;
        }
    }
}
