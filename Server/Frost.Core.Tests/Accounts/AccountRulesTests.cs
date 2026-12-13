using Frost.Core.Accounts;

namespace Frost.Core.Tests.Accounts;

/// <summary>入力の確かめ（agent/docs/account.md の「アカウントの項目」）を確かめる。</summary>
public class AccountRulesTests
{
    [Fact]
    public void 正しい入力なら誤りはない()
    {
        Assert.Empty(AccountRules.Validate("frost_user", "user@example.com", "correct horse battery"));
    }

    [Fact]
    public void すべての入力欄の誤りを一度に返す()
    {
        var errors = AccountRules.Validate("ab", "not-an-email", "short");

        Assert.Equal(["userName", "email", "password"], errors.Select(e => e.Field));
    }

    [Theory]
    [InlineData("abc", "invalid_length")]
    [InlineData("abcdefghijklmnopqrstu", "invalid_length")]
    [InlineData("frost-user", "invalid_characters")]
    [InlineData("ふろすと_user", "invalid_characters")]
    [InlineData("", "required")]
    [InlineData("admin", "reserved")]
    [InlineData("Frost_Official", "reserved")]
    public void ユーザー名の誤り(string userName, string code)
    {
        var error = Assert.Single(AccountRules.Validate(userName, "user@example.com", "correct horse battery"));
        Assert.Equal(("userName", code), (error.Field, error.Code));
    }

    [Fact]
    public void 使わせない名前を含むだけのユーザー名は使える()
    {
        Assert.Empty(AccountRules.Validate("admin_taro", "user@example.com", "correct horse battery"));
    }

    [Theory]
    [InlineData("user")]
    [InlineData("Frost <user@example.com>")]
    [InlineData("user @example.com")]
    public void メールアドレスの形の誤り(string email)
    {
        var error = Assert.Single(AccountRules.Validate("frost_user", email, "correct horse battery"));
        Assert.Equal(("email", "invalid_format"), (error.Field, error.Code));
    }

    [Fact]
    public void パスワードの長さはコードポイントで数える()
    {
        // 絵文字 10 個は、UTF-16 では 20 だが、コードポイントでは 10 文字なので通る
        Assert.Empty(AccountRules.Validate("frost_user", "user@example.com", string.Concat(Enumerable.Repeat("😀", 10))));
        // 9 文字は短い
        Assert.Single(AccountRules.Validate("frost_user", "user@example.com", string.Concat(Enumerable.Repeat("😀", 9))));
        // 1025 文字は長い
        Assert.Single(AccountRules.Validate("frost_user", "user@example.com", new string('a', 1025)));
    }
}
