namespace Frost.Core.Mail;

/// <summary>メールを送る。送れなかったときは、例外を投げる。</summary>
public interface IEmailSender
{
    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}
