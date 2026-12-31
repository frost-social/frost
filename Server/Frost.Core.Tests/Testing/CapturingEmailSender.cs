using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Frost.Core.Mail;
using Microsoft.AspNetCore.WebUtilities;

namespace Frost.Core.Tests.Testing;

/// <summary>メールを送らずに、送ろうとした中身をためておく。テストで確認のメールを受け取るため。</summary>
public partial class CapturingEmailSender : IEmailSender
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
        {
            throw new InvalidOperationException($"{to} に送れません（テストのための失敗）。");
        }

        sent.Enqueue(new SentEmail(to, subject, body));
        return Task.CompletedTask;
    }

    /// <summary>あるアドレスに送った、いちばん新しいメール。</summary>
    public SentEmail? LatestTo(string to)
    {
        return sent.LastOrDefault(m => m.To == to);
    }

    /// <summary>あるアドレスに送ったメールの数。</summary>
    public int CountTo(string to)
    {
        return sent.Count(m => m.To == to);
    }

    /// <summary>あるアドレスに送った、いちばん新しい確認のメールのリンクから、トークンを取り出す。</summary>
    public string ConfirmationToken(string to)
    {
        var mail = LatestTo(to) ?? throw new Xunit.Sdk.XunitException($"{to} に確認のメールが送られていない");
        var link = ConfirmLinkPattern().Match(mail.Body);
        Assert.True(link.Success, "確認のメールに、確認のリンクがない");

        var query = QueryHelpers.ParseQuery(new Uri(link.Value).Query);
        return query["token"].ToString();
    }

    [GeneratedRegex(@"https?://\S+/confirm-email\?\S+")]
    private static partial Regex ConfirmLinkPattern();
}
