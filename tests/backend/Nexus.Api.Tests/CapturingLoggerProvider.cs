using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Nexus.Api.Tests;

/// <summary>A log entry as seen by a provider, with the values of every scope that was active when it was written.</summary>
internal sealed record CapturedLogEntry(
    string Category,
    LogLevel Level,
    string Message,
    Exception? Exception,
    IReadOnlyList<KeyValuePair<string, object?>> ScopeValues)
{
    public string? ScopeValue(string key) =>
        ScopeValues.FirstOrDefault(pair => pair.Key == key).Value?.ToString();
}

/// <summary>
/// Records everything logged through the host, so tests can assert on what the application logs.
/// Filtering by category and level still applies as configured, as it does for any other provider.
/// </summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly ConcurrentQueue<CapturedLogEntry> _entries = new();
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public IReadOnlyList<CapturedLogEntry> Entries => _entries.ToArray();

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, this);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => owner._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var scopeValues = new List<KeyValuePair<string, object?>>();
            owner._scopes.ForEachScope(
                static (scope, values) =>
                {
                    if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
                    {
                        values.AddRange(pairs);
                    }
                },
                scopeValues);

            owner._entries.Enqueue(new CapturedLogEntry(category, logLevel, formatter(state, exception), exception, scopeValues));
        }
    }
}
