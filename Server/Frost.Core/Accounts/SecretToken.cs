using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Frost.Core.Accounts;

/// <summary>
/// メールアドレスの確認やセッションに使うトークン。
/// 利用者に渡すのはトークンそのもの、データベースに保存するのは SHA-256 のハッシュ。
/// ハッシュだけを保存するのは、データベースの中身が漏れても、そのままでは使えないようにするため。32 バイトの乱数なので、パスワードのように回数を重ねたハッシュは要らない。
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

    /// <summary>データベースに保存する、または探すときのハッシュ。</summary>
    public static byte[] Hash(string token)
    {
        return SHA256.HashData(Encoding.UTF8.GetBytes(token));
    }
}
