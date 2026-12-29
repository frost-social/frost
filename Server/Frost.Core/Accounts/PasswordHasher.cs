using System.Security.Cryptography;
using System.Text;

namespace Frost.Core.Accounts;

public enum PasswordCheck
{
    /// <summary>パスワードが違うか、保存した値が読めない。</summary>
    Failed,

    /// <summary>パスワードが正しい。</summary>
    Succeeded,

    /// <summary>パスワードは正しいが、前の形で保存してあるので、保存し直す。</summary>
    SucceededNeedsRehash,
}

/// <summary>
/// パスワードのハッシュ。
/// 暗号の計算は .NET の標準の System.Security.Cryptography に任せ、ここでは保存する形と確かめ方だけを書く。
/// 保存する形: pbkdf2-sha256$回数$ソルト$ハッシュ（ソルトとハッシュは Base64）
/// 回数を保存する形に入れるのは、回数を変えても、前の回数で保存したものを確かめられるようにするため。
/// 回数、ソルトの長さ、ハッシュの長さは、OWASP の勧める値にならう。
/// 設計は account.md にある。
/// </summary>
public static class PasswordHasher
{
    private const string Algorithm = "pbkdf2-sha256";
    public const int Iterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    /// <summary>ユーザーがいないときに、同じ時間をかけるために確かめる値。</summary>
    private static readonly Lazy<string> DummyHash = new(() => Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(16))));

    public static string Hash(string password)
    {
        return Hash(password, Iterations);
    }

    /// <summary>回数を指定してハッシュにする。回数を変えたときの確かめ（テスト）のためにある。</summary>
    public static string Hash(string password, int iterations)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Derive(password, salt, iterations, HashSize);
        return $"{Algorithm}${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static PasswordCheck Verify(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4
            || parts[0] != Algorithm
            || !int.TryParse(parts[1], out var iterations)
            || iterations <= 0)
        {
            return PasswordCheck.Failed;
        }

        byte[] salt, expected;
        try
        {
            salt = Convert.FromBase64String(parts[2]);
            expected = Convert.FromBase64String(parts[3]);
        }
        catch (FormatException)
        {
            return PasswordCheck.Failed;
        }

        if (expected.Length == 0) return PasswordCheck.Failed;

        var actual = Derive(password, salt, iterations, expected.Length);

        // かかる時間が、比べる値によって変わらない比べ方を使う
        // ・かかる時間の差から、保存したハッシュを推測されないようにする
        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            return PasswordCheck.Failed;
        }

        return iterations == Iterations && expected.Length == HashSize
            ? PasswordCheck.Succeeded
            : PasswordCheck.SucceededNeedsRehash;
    }

    /// <summary>ユーザーがいないときに呼ぶ。結果は捨て、ユーザーがいるときと同じ時間だけかける。</summary>
    public static void VerifyDummy(string password)
    {
        Verify(password, DummyHash.Value);
    }

    private static byte[] Derive(string password, byte[] salt, int iterations, int size)
    {
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, size);
    }
}
