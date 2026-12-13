using System.Collections.Concurrent;
using Frost.Core.Mail;

namespace Frost.Web.Bff.Tests.Testing;

/// <summary>メールを送らずに、送ろうとした中身をためておく。テストで確認のメールを受け取るため。</summary>
public class CapturingEmailSender : IEmailSender
{
    public record SentEmail(string To, string Subject, string Body);

    private readonly ConcurrentQueue<SentEmail> sent = new();

    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        sent.Enqueue(new SentEmail(to, subject, body));
        return Task.CompletedTask;
    }

    /// <summary>あるアドレスに送った、いちばん新しいメール。</summary>
    public SentEmail? LatestTo(string to)
    {
        return sent.LastOrDefault(m => m.To == to);
    }
}
