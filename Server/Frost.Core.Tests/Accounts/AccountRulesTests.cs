using Frost.Core.Accounts;

namespace Frost.Core.Tests.Accounts;

/// <summary>入力の確かめ（AccountRules）を確かめる。設計は account.md にある。</summary>
public class AccountRulesTests
{
    [Fact]
    public void 正しい入力ならエラーはない()
    {
        Assert.Empty(AccountRules.Validate("frost_user", "user@example.com", "correct horse battery"));
    }

    [Fact]
    public void すべての入力欄のエラーを一度に返す()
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
    public void ユーザー名のエラー(string userName, string code)
    {
        var error = Assert.Single(AccountRules.Validate(userName, "user@example.com", "correct horse battery"));
        Assert.Equal(("userName", code), (error.Field, error.Code));
    }

    [Fact]
    public void 長さのエラーには_上限と下限を値として付ける()
    {
        var errors = AccountRules.Validate("abc", new string('a', 250) + "@x.jp", "short");

        Assert.Equal(new Dictionary<string, object> { ["min"] = 4, ["max"] = 20 }, errors[0].Details);
        Assert.Equal(new Dictionary<string, object> { ["max"] = 254 }, errors[1].Details);
        Assert.Equal(new Dictionary<string, object> { ["min"] = 10, ["max"] = 1024 }, errors[2].Details);
        Assert.Equal("User name must be 4 to 20 characters.", errors[0].Message);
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
    public void メールアドレスの形のエラー(string email)
    {
        var error = Assert.Single(AccountRules.Validate("frost_user", email, "correct horse battery"));
        Assert.Equal(("email", "invalid_format"), (error.Field, error.Code));
    }

    [Fact]
    public void パスワードの長さはコードポイントで数える()
    {
        // 絵文字 10 個は通る
        // ・UTF-16 では 20 だが、コードポイントでは 10 文字と数える
        Assert.Empty(AccountRules.Validate("frost_user", "user@example.com", string.Concat(Enumerable.Repeat("😀", 10))));

        // 9 文字は短い
        Assert.Single(AccountRules.Validate("frost_user", "user@example.com", string.Concat(Enumerable.Repeat("😀", 9))));

        // 1025 文字は長い
        Assert.Single(AccountRules.Validate("frost_user", "user@example.com", new string('a', 1025)));
    }
}
