namespace Frost.Core.Common;

/// <summary>Frost 独自の設定。設定ファイルの Frost の部分から読む。</summary>
public class FrostOptions
{
    public const string Section = "Frost";

    /// <summary>web の画面の URL。メールに載せるリンクに使う。例: "http://localhost:5173"</summary>
    public string WebBaseUrl { get; set; } = "";

    /// <summary>
    /// トランザクションの途中で、次の命令を待つ時間（FrostDbContext.IdleInTransactionTimeout）に、上限を付けないか。開発環境だけで true にする。
    /// デバッガーで止めているあいだに、データベースの接続が切れないようにするため。
    /// </summary>
    public bool DisableIdleInTransactionTimeout { get; set; }
}
