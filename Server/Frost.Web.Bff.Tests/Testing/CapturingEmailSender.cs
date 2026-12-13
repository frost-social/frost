using System.Collections.Concurrent;
using Frost.Core.Mail;

namespace Frost.Web.Bff.Tests.Testing;

/// <summary>メールを送らずに、送ろうとした中身をためておく。テストで確認のメールを受け取るため。</summary>
public class CapturingEmailSender : IEmailSender
{
    public record SentEmail(string To, string Subject, string Body);

    private readonly ConcurrentQueue<SentEmail> sent = new();
    private readonly ConcurrentDictionary<string, bool> failing = new();

    /// <summary>あるアドレスへの送信を、失敗させるかどうかを決める。</summary>
    public void SetFailing(string to, bool fail)
    {
        failing[to] = fail;
    }

    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (failing.GetValueOrDefault(to))
            throw new InvalidOperationException($"{to} に送れません（テストのための失敗）。");

        sent.Enqueue(new SentEmail(to, subject, body));
        return Task.CompletedTask;
    }

    /// <summary>あるアドレスに送った、いちばん新しいメール。</summary>
    public SentEmail? LatestTo(string to)
    {
        return sent.LastOrDefault(m => m.To == to);
    }
}
