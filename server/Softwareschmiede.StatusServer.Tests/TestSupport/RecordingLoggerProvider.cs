using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Softwareschmiede.StatusServer.Tests.TestSupport;

/// <summary>Test-Loggerprovider, der formatierte Logeinträge thread-sicher im Speicher
/// aufzeichnet. Die Server-Testsuite hatte bislang kein etabliertes Logging-Prüfmuster;
/// für den Audit-Nachweis der 401-Middleware ist dieses minimale, ehrliche Prüfmittel
/// der Verdrahtung und des tatsächlichen Nachrichtentexts das nächstliegende Mittel.</summary>
public sealed class RecordingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<RecordedLogEntry> _entries = new();

    /// <summary>Momentaufnahme der bislang aufgezeichneten Einträge.</summary>
    public IReadOnlyList<RecordedLogEntry> Entries => _entries.ToArray();

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new RecordingLogger(categoryName, _entries);

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private sealed class RecordingLogger(string categoryName, ConcurrentQueue<RecordedLogEntry> entries) : ILogger
    {
        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel) => true;

        /// <inheritdoc/>
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var properties = state is IEnumerable<KeyValuePair<string, object?>> structuredState
                ? structuredState.ToArray()
                : [];
            entries.Enqueue(new RecordedLogEntry(
                categoryName,
                logLevel,
                eventId,
                formatter(state, exception),
                exception,
                properties));
        }
    }
}

/// <summary>Ein im Test aufgezeichneter Logeintrag.</summary>
/// <param name="Category">Die Logger-Kategorie.</param>
/// <param name="Level">Die Protokollstufe.</param>
/// <param name="EventId">Die Ereignis-Id.</param>
/// <param name="Message">Die formatierte Nachricht.</param>
/// <param name="Exception">Die zugehörige Ausnahme, falls vorhanden.</param>
/// <param name="Properties">Die strukturierten Zustandswerte der Log-Nachricht.</param>
public sealed record RecordedLogEntry(
    string Category,
    LogLevel Level,
    EventId EventId,
    string Message,
    Exception? Exception,
    IReadOnlyList<KeyValuePair<string, object?>> Properties);
