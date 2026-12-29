using Microsoft.EntityFrameworkCore;

namespace Frost.Core.Common;

/// <summary>
/// サービスが検証を通らなかったときのエラー 1 つ。
/// Code は、画面が表示する文を選ぶための、エラーの種類。Message は英語の文。日本語の文は画面が Code を見て用意する。
/// Field は入力欄のエラーのときだけ、Details はエラーについての値（文字数の上限など）が要るときだけ付ける。
/// Message と Details には、利用者に見せてよいことだけを入れる。入力された内容や秘密の値は入れない。
/// 設計は server-architecture.md にある。
/// </summary>
public record ServiceError(
    string Code,
    string Message,
    string? Field = null,
    IReadOnlyDictionary<string, object>? Details = null);

/// <summary>
/// サービスの結果。成功か、検証を通らなかったときのエラーの一覧を持つ。
/// 検証を通らないことは予期した結果なので、例外にせず、戻り値で返す。更新の中で確かめ直して通らなかったときも同じ。例外は、予期しない失敗だけに使う。
/// </summary>
public class ServiceResult
{
    public static readonly ServiceResult Success = new([]);

    protected ServiceResult(IReadOnlyList<ServiceError> errors)
    {
        Errors = errors;
    }

    /// <summary>検証を通らなかったときのエラー。2 つ以上並ぶのは、入力のエラーをまとめて返すときだけ。</summary>
    public IReadOnlyList<ServiceError> Errors { get; }

    public bool Succeeded => Errors.Count == 0;

    public static ServiceResult Failed(params IReadOnlyList<ServiceError> errors)
    {
        if (errors.Count == 0)
        {
            throw new ArgumentException("検証を通らない結果には、エラーを 1 つ以上渡す。", nameof(errors));
        }

        return new ServiceResult(errors);
    }
}

/// <summary>成功したときに値を返すサービスの結果。</summary>
public sealed class ServiceResult<T> : ServiceResult
{
    private readonly T? value;

    private ServiceResult(T? value, IReadOnlyList<ServiceError> errors) : base(errors)
    {
        this.value = value;
    }

    /// <summary>成功したときの値。検証を通らなかったときに読むと例外になる。</summary>
    public T Value => Succeeded ? value! : throw new InvalidOperationException("検証を通らなかった結果には、値がない。");

    public static ServiceResult<T> Ok(T value)
    {
        return new ServiceResult<T>(value, []);
    }

    public static new ServiceResult<T> Failed(params IReadOnlyList<ServiceError> errors)
    {
        if (errors.Count == 0)
        {
            throw new ArgumentException("検証を通らない結果には、エラーを 1 つ以上渡す。", nameof(errors));
        }

        return new ServiceResult<T>(default, errors);
    }
}

/// <summary>どの機能でも使うエラー。</summary>
public static class CommonErrors
{
    /// <summary>
    /// 検証してから更新するまでのあいだに、ほかの要求が同じデータを書き換えていた。利用者がやり直せば通ることが多い。
    /// </summary>
    public static readonly ServiceError Conflict =
        new("conflict", "The data was changed by another operation. Please try again.");

    /// <summary>
    /// サービスから出た例外が、ServiceError として返すものなら、そのエラーを返す。予期しない失敗なら null。
    /// 入口は、例外を受け取ったら、これで ServiceError に変えられるかを見る。どの例外をどう扱うかを、入口が EF Core の例外の型を知らずに済むようにするため。
    /// </summary>
    public static ServiceError? FromException(Exception exception)
    {
        return exception switch
        {
            // 読んでから保存するまでのあいだに、ほかの要求が同じ行を書き換えていた（行の版の食い違い）
            DbUpdateConcurrencyException => Conflict,
            _ => null,
        };
    }
}
