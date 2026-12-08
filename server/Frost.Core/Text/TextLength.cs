namespace Frost.Core.Text;

/// <summary>
/// 文字列の長さの数え方。Frost では、長さはすべてコードポイントで数える（agent/docs/policy.md を見る）。
/// PostgreSQL の varchar(n) と同じ数え方なので、ここで確かめた値はデータベースで溢れない。
/// string.Length（UTF-16 の単位）は、絵文字などを 2 と数えるので、長さの確かめには使わない。
/// </summary>
public static class TextLength
{
    public static int Count(string? text) => text is null ? 0 : text.EnumerateRunes().Count();
}
