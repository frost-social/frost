using System.Text.Json.Serialization;
using Frost.Core.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Frost.Web.Bff.Common;

/// <summary>画面に届けるエラー 1 つ。field と details は、要るときだけ付ける。</summary>
public record ErrorItem(
    string Code,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Field,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, object>? Details);

/// <summary>
/// エラーを、画面向けの返事に直す。どのエラーも、Problem Details の errors に、1 つの一覧として並べる。
/// API ごとに直し方を書くと、API によって返事の形が違ってしまうので、ここ 1 か所で直す。
/// 設計は server-architecture.md にある。
/// </summary>
public static class ErrorResponse
{
    /// <summary>
    /// code ごとの状態コード。ここにない code（入力や要求が正しくないエラー）は 400 にする。
    /// 400 でない code を Frost.Core に足したときは、ここにも足す。
    /// </summary>
    private static readonly Dictionary<string, int> StatusCodesByCode = new()
    {
        ["invalid_credentials"] = StatusCodes.Status401Unauthorized,
        ["email_not_confirmed"] = StatusCodes.Status403Forbidden,
        ["conflict"] = StatusCodes.Status409Conflict,
        ["locked_out"] = StatusCodes.Status429TooManyRequests,
    };

    /// <summary>検証を通らなかったサービスの結果を返事にする。状態コードは、StatusCodesByCode で決める。</summary>
    public static ProblemHttpResult From(ServiceResult result)
    {
        if (result.Succeeded)
        {
            throw new ArgumentException("成功した結果は、エラーの返事にできない。", nameof(result));
        }

        // 状態コードは、先頭のエラーで決める
        // ・2 つ以上並ぶのは入力のエラーをまとめるときだけで、どれも同じ状態コードになる
        var status = StatusCodesByCode.GetValueOrDefault(result.Errors[0].Code, StatusCodes.Status400BadRequest);
        return Create(status, result.Errors);
    }

    /// <summary>決まった状態コードで、エラーの返事を作る。</summary>
    public static ProblemHttpResult Create(int status, IReadOnlyList<ServiceError> errors)
    {
        var items = errors.Select(e => new ErrorItem(e.Code, e.Field, e.Message, e.Details)).ToList();
        return TypedResults.Problem(
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["errors"] = items });
    }
}
