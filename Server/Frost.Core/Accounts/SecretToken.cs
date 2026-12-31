using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Frost.Core.Accounts;

/// <summary>
/// メールアドレスの確認やセッションに使うトークン。
/// 利用者にはトークンそのものを渡し、データベースには SHA-256 のハッシュだけを保存する。
/// 設計は account.md にある。
/// </summary>
public static class SecretToken
{
    private const int Size = 32;

    /// <summary>新しいトークンを作る。URL や Cookie にそのまま入れられるよう、Base64Url にする。</summary>
    public static string Create()
    {
        return Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(Size));
    }

    /// <summary>トークンのハッシュを作る。データベースに保存するときと、トークンから行を探すときに使う。</summary>
    public static byte[] Hash(string token)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(token));
    }
}
