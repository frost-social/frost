using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Database.Entities;

namespace Frost.Core.Accounts;

/// <summary>
/// アカウントの登録、メールアドレスの確認、ログイン。入口から呼ぶ。
/// ここでは、検証を呼ぶ、トランザクションをはる、更新を呼ぶ、確定する、だけを行う。処理の中身は AccountLogic にある。
/// 返しうるエラーの code は、メソッドごとに書く。
/// 設計は account.md、email-confirmation.md、login.md にある。
/// </summary>
public class AccountService(FrostDbContext db, AccountLogic accounts, SessionLogic sessions)
{
    /// <summary>
    /// アカウントを登録し、確認のメールを送る。
    /// エラー: 入力欄ごとの required、invalid_length、invalid_characters、reserved、invalid_format、duplicate。すべてを一度に返す。
    /// </summary>
    public async Task<ServiceResult> RegisterAsync(
        string? userName, string? email, string? password, CancellationToken ct = default)
    {
        var validated = await accounts.ValidateRegisterAsync(userName, email, password, ct);
        if (!validated.Succeeded)
            return validated;

        Registered registered;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var result = await accounts.RegisterAsync(validated.Value, ct);
            if (!result.Succeeded)
                return result;
            await tx.CommitAsync(CancellationToken.None);
            registered = result.Value;
        }

        // メールは取り消せないので、確定した後に送る
        await accounts.SendConfirmationAsync(registered.User, registered.Token);
        return ServiceResult.Success;
    }

    /// <summary>
    /// メールアドレスを確認する。
    /// エラー: invalid_token（リンクが正しくないか、期限が切れている）。
    /// </summary>
    public async Task<ServiceResult> ConfirmEmailAsync(string? token, CancellationToken ct = default)
    {
        var validated = await accounts.ValidateConfirmEmailAsync(token, ct);
        if (!validated.Succeeded)
            return validated;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var confirmed = await accounts.ConfirmEmailAsync(validated.Value, ct);
        if (!confirmed.Succeeded)
            return confirmed;
        await tx.CommitAsync(CancellationToken.None);
        return ServiceResult.Success;
    }

    /// <summary>
    /// 確認のメールを送り直す。前のトークンは消す。
    /// アカウントがあるかどうかを明かさないため、相手がいないときも、もう確認済みのときも、いつも成功を返す。
    /// </summary>
    public async Task<ServiceResult> ResendConfirmationAsync(string? email, CancellationToken ct = default)
    {
        var user = await accounts.FindUnconfirmedUserAsync(email, ct);
        if (user is null)
            return ServiceResult.Success;

        string? token;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            token = await accounts.ReplaceConfirmationAsync(user, ct);
            await tx.CommitAsync(CancellationToken.None);
        }

        if (token is not null)
            await accounts.SendConfirmationAsync(user, token);
        return ServiceResult.Success;
    }

    /// <summary>
    /// ユーザー名かメールアドレス、パスワードで、ログインする。成功したら、セッションを作り、入口が渡すトークンを返す。
    /// 失敗の回数を 0 に戻すことと、セッションを作ることは、一緒に成功するか、一緒に取り消す。
    /// ユーザーがいるかどうかを、結果でもかかる時間でも明かさない。
    /// エラー: invalid_credentials、locked_out、email_not_confirmed。
    /// </summary>
    public async Task<ServiceResult<string>> LoginAsync(
        string? userNameOrEmail, string? password, bool persistent, CancellationToken ct = default)
    {
        var login = await accounts.ValidateLoginAsync(userNameOrEmail, password, ct);
        if (login.WrongPassword)
        {
            // 断っても、失敗の回数は残す
            await using var failTx = await db.Database.BeginTransactionAsync(ct);
            var error = await accounts.RecordFailedLoginAsync(login.User!, ct);
            await failTx.CommitAsync(CancellationToken.None);
            return ServiceResult<string>.Failed(error);
        }
        if (login.Error is not null)
            return ServiceResult<string>.Failed(login.Error);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var recorded = await accounts.RecordLoginAsync(login, ct);
        if (!recorded.Succeeded)
            return ServiceResult<string>.Failed(recorded.Errors);
        var token = await sessions.CreateAsync(login.User!.Id, persistent, ct);
        await tx.CommitAsync(CancellationToken.None);
        return ServiceResult<string>.Ok(token);
    }

    /// <summary>ユーザーを id で探す。いなければ null。</summary>
    public async Task<User?> FindUserAsync(Guid id, CancellationToken ct = default)
    {
        return await accounts.FindUserAsync(id, ct);
    }
}
