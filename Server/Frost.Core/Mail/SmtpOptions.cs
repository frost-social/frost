using MailKit.Security;

namespace Frost.Core.Mail;

/// <summary>メールを送る SMTP サーバーと、送り主の設定（設定ファイルの Smtp）。</summary>
public class SmtpOptions
{
    public const string Section = "Smtp";

    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;

    /// <summary>None（暗号化なし）、StartTls、SslOnConnect、Auto のどれか。</summary>
    public SecureSocketOptions Security { get; set; } = SecureSocketOptions.Auto;

    public string? UserName { get; set; }
    public string? Password { get; set; }

    /// <summary>送り主。例: "Frost &lt;noreply@example.com&gt;"</summary>
    public string From { get; set; } = "";
}
