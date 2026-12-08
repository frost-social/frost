using Frost.Core.Text;
using Frost.Core.Users;
using Microsoft.AspNetCore.Identity;

namespace Frost.Core.Accounts;

/// <summary>
/// アカウントの決まり。設計は agent/docs/account.md にある。
/// </summary>
public static class AccountRules
{
    public const int UserNameMinLength = 4;
    public const int UserNameMaxLength = 20;
    public const int PasswordMinLength = 10;
    public const string UserNameCharacters =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_";

    public static void Configure(IdentityOptions o)
    {
        // ユーザー名: 英数字と _。大文字と小文字の区別は、Identity が正規化した名前で一意を確かめるのでしない
        o.User.AllowedUserNameCharacters = UserNameCharacters;
        o.User.RequireUniqueEmail = true;

        // パスワード: 長さだけを求め、文字の種類を混ぜる決まりは設けない。
        // Identity は長さを UTF-16 の単位で数えるので、Identity には空でないことだけを確かめさせ、
        // 長さはコードポイントで数える PasswordLengthValidator で確かめる
        o.Password.RequiredLength = 1;
        o.Password.RequiredUniqueChars = 1;
        o.Password.RequireDigit = false;
        o.Password.RequireLowercase = false;
        o.Password.RequireUppercase = false;
        o.Password.RequireNonAlphanumeric = false;

        // 続けて 5 回失敗すると、5 分ログインできない
        o.Lockout.AllowedForNewUsers = true;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);

        // メールアドレスを確認するまでログインできない
        o.SignIn.RequireConfirmedEmail = true;
    }
}

/// <summary>ユーザー名の長さをコードポイントで確かめる。文字の種類と重複は Identity が確かめる。</summary>
public class UserNameLengthValidator(IdentityErrorDescriber describer) : IUserValidator<User>
{
    public Task<IdentityResult> ValidateAsync(UserManager<User> manager, User user)
    {
        var length = TextLength.Count(user.UserName);
        if (length is < AccountRules.UserNameMinLength or > AccountRules.UserNameMaxLength)
        {
            return Task.FromResult(IdentityResult.Failed(
                ((FrostIdentityErrorDescriber)describer).UserNameLength()));
        }
        return Task.FromResult(IdentityResult.Success);
    }
}

/// <summary>パスワードの長さをコードポイントで確かめる。</summary>
public class PasswordLengthValidator(IdentityErrorDescriber describer) : IPasswordValidator<User>
{
    public Task<IdentityResult> ValidateAsync(UserManager<User> manager, User user, string? password)
    {
        if (TextLength.Count(password) < AccountRules.PasswordMinLength)
        {
            return Task.FromResult(IdentityResult.Failed(
                describer.PasswordTooShort(AccountRules.PasswordMinLength)));
        }
        return Task.FromResult(IdentityResult.Success);
    }
}

/// <summary>Identity のエラーの文言を日本語にする。</summary>
public class FrostIdentityErrorDescriber : IdentityErrorDescriber
{
    public IdentityError UserNameLength() => new()
    {
        Code = "InvalidUserNameLength",
        Description = $"ユーザー名は {AccountRules.UserNameMinLength}〜{AccountRules.UserNameMaxLength} 文字にしてください。",
    };

    public override IdentityError InvalidUserName(string? userName) => new()
    {
        Code = nameof(InvalidUserName),
        Description = "ユーザー名に使えるのは、英数字と _ だけです。",
    };

    public override IdentityError DuplicateUserName(string userName) => new()
    {
        Code = nameof(DuplicateUserName),
        Description = "このユーザー名はすでに使われています。",
    };

    public override IdentityError InvalidEmail(string? email) => new()
    {
        Code = nameof(InvalidEmail),
        Description = "メールアドレスの形が正しくありません。",
    };

    public override IdentityError DuplicateEmail(string email) => new()
    {
        Code = nameof(DuplicateEmail),
        Description = "このメールアドレスはすでに登録されています。",
    };

    // Identity は RequiredLength（1）を渡してくる（空白だけのパスワードのとき）ので、引数は使わず、Frost の決まりの長さを示す
    public override IdentityError PasswordTooShort(int length) => new()
    {
        Code = nameof(PasswordTooShort),
        Description = $"パスワードは {AccountRules.PasswordMinLength} 文字以上にしてください。",
    };

    public override IdentityError InvalidToken() => new()
    {
        Code = nameof(InvalidToken),
        Description = "リンクが正しくないか、期限が切れています。",
    };
}
