using Frost.Core.Accounts;

namespace Frost.Core.Tests.Accounts;

/// <summary>パスワードのハッシュ（agent/docs/account.md の「パスワードの保存」）を確かめる。</summary>
public class PasswordHasherTests
{
    [Fact]
    public void 同じパスワードなら確かめが通り_違えば通らない()
    {
        var stored = PasswordHasher.Hash("correct horse battery");

        Assert.Equal(PasswordCheck.Succeeded, PasswordHasher.Verify("correct horse battery", stored));
        Assert.Equal(PasswordCheck.Failed, PasswordHasher.Verify("correct horse batterY", stored));
    }

    [Fact]
    public void 決めた形で保存し_同じパスワードでもソルトで値が変わる()
    {
        var a = PasswordHasher.Hash("correct horse battery");
        var b = PasswordHasher.Hash("correct horse battery");

        Assert.StartsWith($"pbkdf2-sha256${PasswordHasher.Iterations}$", a);
        Assert.Equal(4, a.Split('$').Length);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void 前の回数で保存したパスワードは_通るが保存し直しを求める()
    {
        var old = PasswordHasher.Hash("correct horse battery", iterations: 1000);

        Assert.Equal(PasswordCheck.SucceededNeedsRehash, PasswordHasher.Verify("correct horse battery", old));
        Assert.Equal(PasswordCheck.Failed, PasswordHasher.Verify("wrong password", old));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plain-text")]
    [InlineData("md5$1$abc$def")]
    [InlineData("pbkdf2-sha256$0$AAAA$AAAA")]
    [InlineData("pbkdf2-sha256$1000$not-base64!$AAAA")]
    [InlineData("pbkdf2-sha256$1000$AAAA$")]
    public void 読めない値は通らない(string stored)
    {
        Assert.Equal(PasswordCheck.Failed, PasswordHasher.Verify("correct horse battery", stored));
    }
}
