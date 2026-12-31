namespace Frost.Core.Common;

/// <summary>
/// 文字列を扱う、共通の処理。
/// </summary>
public static class TextUtility
{
    /// <summary>
    /// 文字列の長さを、コードポイントで数える。Frost では、文字列の長さを、すべてこのメソッドで数える（coding-rules.md を見る）。
    /// PostgreSQL の varchar(n) も、同じ数え方をする。そのため、列と同じ上限で確かめた値は、必ず列に収まる。
    /// 長さを確かめるときに、string.Length は使わない。UTF-16 の単位で数えるので、絵文字などが 2 になる。
    /// </summary>
    public static int CountCodePoints(string? text)
    {
        return text is null ? 0 : text.EnumerateRunes().Count();
    }
}
