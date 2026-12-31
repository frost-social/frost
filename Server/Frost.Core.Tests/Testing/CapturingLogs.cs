using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Frost.Core.Tests.Testing;

/// <summary>
/// Frost.Core が出した警告とエラーのログをためておく。失敗しても成功を返す処理が、失敗していなかったかを確かめるのに使う。
/// ためるのは、During に渡した operation の中で出たログだけ。AsyncLocal で見分けるので、同時に動くほかのテストのログは混ざらない。
/// </summary>
public sealed class CapturingLogs : ILoggerProvider
{
    public record Line(LogLevel Level, string Message, Exception? Exception);

    private readonly AsyncLocal<ConcurrentQueue<Line>?> current = new();

    /// <summary>operation を行い、そのあいだに出たログを、出た順に返す。</summary>
    public async Task<IReadOnlyList<Line>> During(Func<Task> operation)
    {
        var lines = new ConcurrentQueue<Line>();
        current.Value = lines;
        try
        {
            await operation();
        }
        finally
        {
            current.Value = null;
        }

        return [.. lines];
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new Logger(this, categoryName.StartsWith("Frost.Core", StringComparison.Ordinal));
    }

    public void Dispose()
    {
    }

    private sealed class Logger(CapturingLogs logs, bool isFrost) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel level)
        {
            return isFrost && level >= LogLevel.Warning;
        }

        public void Log<TState>(
            LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;

            logs.current.Value?.Enqueue(new Line(level, formatter(state, exception), exception));
        }
    }
}
