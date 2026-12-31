using System.Security.Cryptography;
using System.Text;

namespace Frost.Core.Accounts;

public enum PasswordCheck
{
    /// <summary>パスワードが違うか、保存した値が読めない。</summary>
    Failed,

    /// <summary>パスワードが正しい。</summary>
    Succeeded,

    /// <summary>パスワードは正しいが、計算の回数かハッシュの長さが、今の値と違う。ハッシュを作り直して保存する。</summary>
    SucceededNeedsRehash,
}

/// <summary>
/// パスワードのハッシュを作り、確かめる。
/// 暗号の計算は .NET の標準の System.Security.Cryptography に任せ、ここでは保存する形と確かめ方だけを書く。
/// 保存する形: pbkdf2-sha256$回数$ソルト$ハッシュ（ソルトとハッシュは Base64）
/// 計算の回数も一緒に保存する。保存しないと、回数を変えたときに、前の回数で作ったハッシュを確かめられなくなる。
/// 設計は account.md にある。
/// </summary>
public static class PasswordHasher
{
    private const string Algorithm = "pbkdf2-sha256";
    public const int Iterations = 600_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    /// <summary>VerifyDummy で、パスワードと比べる値。</summary>
    private static readonly Lazy<string> DummyHash = new(() => Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(16))));

    public static string Hash(string password)
    {
        return Hash(password, Iterations);
    }

    /// <summary>計算の回数を指定して、ハッシュを作る。回数を変えた後の動きを、テストで確かめるためにある。</summary>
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

        if (!CryptographicOperations.FixedTimeEquals(actual, expected))
        {
            return PasswordCheck.Failed;
        }

        return iterations == Iterations && expected.Length == HashSize
            ? PasswordCheck.Succeeded
            : PasswordCheck.SucceededNeedsRehash;
    }

    /// <summary>ユーザーがいないときに、Verify の代わりに呼ぶ。Verify と同じ計算をし、結果は捨てる。</summary>
    public static void VerifyDummy(string password)
    {
        Verify(password, DummyHash.Value);
    }

    private static byte[] Derive(string password, byte[] salt, int iterations, int size)
    {
        return Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, size);
    }
}
