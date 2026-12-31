using Frost.Core.Common;
using Frost.Core.Database;
using Frost.Core.Database.Entities;

namespace Frost.Core.Accounts;

/// <summary>
/// アカウントの登録、メールアドレスの確認、ログイン、ログアウト。入口から呼ぶ。
/// 処理の中身は AccountLogic にある。ここに書くのは、次のことだけにする。
/// - ロジックを呼び、その結果を次のロジックに渡す
/// - トランザクションをはり、確定する
/// - 競合したらやり直すように、ConflictRetry で囲む
/// - 検証を通らなかったら、その結果を返す（if を使うのは、このときだけ）
/// CommitAsync には、要求の CancellationToken を渡さない。確定の途中で利用者の接続が切れても、確定を止めないため。
/// 返しうるエラーの code は、メソッドごとに書く。
/// 設計は account.md、email-confirmation.md、login.md にある。
/// </summary>
public class AccountService(
    FrostDbContext db, ConflictRetry retry, AccountLogic accounts, SessionLogic sessions)
{
    /// <summary>
    /// アカウントを登録し、確認のメールを送る。
    /// エラー: 入力欄ごとの required、invalid_length、invalid_characters、reserved、invalid_format、duplicate。すべてを一度に返す。
    /// </summary>
    public async Task<ServiceResult> RegisterAsync(
        string? userName, string? email, string? password, CancellationToken ct = default)
    {
        var validated = await accounts.ValidateRegisterAsync(userName, email, password, ct);
        if (!validated.Succeeded) return validated;

        Registered registered;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var result = await accounts.RegisterAsync(validated.Value, ct);
            if (!result.Succeeded) return result;

            await tx.CommitAsync(CancellationToken.None);
            registered = result.Value;
        }

        // メールは、確定した後に送る
        // ・メールは取り消せない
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
        if (!validated.Succeeded) return validated;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var confirmed = await accounts.ConfirmEmailAsync(validated.Value, ct);
        if (!confirmed.Succeeded) return confirmed;

        await tx.CommitAsync(CancellationToken.None);
        return ServiceResult.Success;
    }

    /// <summary>
    /// 確認のメールを送り直す。前のトークンは消す。
    /// 相手がいないときも、もう確認済みのときも、いつも成功を返す。
    /// 競合が続いてやり直しをやめたときと、ロックの失敗のときも、成功を返す。このとき、メールは送らず、前のトークンは残る。
    /// </summary>
    public async Task<ServiceResult> ResendConfirmationAsync(string? email, CancellationToken ct = default)
    {
        User? user = null;
        var replaced = await retry.TryRunAsync(async () =>
        {
            user = await accounts.FindUnconfirmedUserAsync(email, ct);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var token = await accounts.ReplaceConfirmationAsync(user, ct);
            await tx.CommitAsync(CancellationToken.None);
            return ServiceResult<string?>.Ok(token);
        });

        // メールは、トランザクションを確定した後に、TryRunAsync の外で送る
        // ・送ったメールは取り消せない
        // ・TryRunAsync の中で送ると、やり直すたびに送ってしまう
        await accounts.SendReplacedConfirmationAsync(user, replaced);
        return ServiceResult.Success;
    }

    /// <summary>
    /// ユーザー名かメールアドレス、パスワードで、ログインする。成功したら、セッションを作り、入口が利用者に渡すトークンを返す。
    /// 失敗の回数を 0 に戻すことと、セッションを作ることは、1 つのトランザクションで保存し、片方だけが保存されることはない。
    /// エラー: invalid_credentials、locked_out、email_not_confirmed。
    /// </summary>
    public async Task<ServiceResult<string>> LoginAsync(
        string? userNameOrEmail, string? password, bool persistent, CancellationToken ct = default)
    {
        return await retry.RunAsync(async () =>
        {
            var validated = await accounts.ValidateLoginAsync(userNameOrEmail, password, ct);
            if (!validated.Succeeded)
            {
                return ServiceResult<string>.Failed(validated.Errors);
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var recorded = await accounts.RecordLoginAsync(validated.Value, ct);
            if (!recorded.Succeeded)
            {
                return ServiceResult<string>.Failed(recorded.Errors);
            }

            var token = await sessions.CreateAsync(validated.Value.User.Id, persistent, ct);
            await tx.CommitAsync(CancellationToken.None);
            return ServiceResult<string>.Ok(token);
        });
    }

    /// <summary>
    /// ログアウトする。トークンのセッションを消す。なければ何もしない。検証がなく、いつも成功するので、結果は返さない。
    /// トークンを要求のどこから読むか（Cookie など）は、入口の側で決める。
    /// </summary>
    public async Task LogoutAsync(string? token, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await sessions.DeleteAsync(token, ct);
        await tx.CommitAsync(CancellationToken.None);
    }

    /// <summary>ユーザーを id で探す。いなければ null。</summary>
    public async Task<User?> FindUserAsync(Guid id, CancellationToken ct = default)
    {
        return await accounts.FindUserAsync(id, ct);
    }
}
