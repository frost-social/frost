namespace Frost.Core.Common;

/// <summary>
/// 文字列を扱う、共通の処理。
/// </summary>
public static class TextUtility
{
    /// <summary>
    /// 文字列の長さを、コードポイントで数える。Frost では、長さはすべてこれで数える（coding-rules.md を見る）。
    /// PostgreSQL の varchar(n) と同じ数え方なので、ここで確かめた値は、データベースの列の上限を超えない。
    /// string.Length（UTF-16 の単位）は、絵文字などを 2 と数えるので、長さの確かめには使わない。
    /// </summary>
    public static int CountCodePoints(string? text)
    {
        return text is null ? 0 : text.EnumerateRunes().Count();
    }
}
