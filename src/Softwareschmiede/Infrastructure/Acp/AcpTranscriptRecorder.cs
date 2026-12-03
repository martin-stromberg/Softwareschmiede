using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Softwareschmiede.Infrastructure.Acp;

/// <summary>Ein normalisierter JSONL-Eintrag des ACP-Sitzungstranskripts.</summary>
public sealed record AcpTranscriptEntry
{
    /// <summary>UTC-Zeitpunkt des Frames oder Ereignisses.</summary>
    public DateTimeOffset TimestampUtc { get; init; }

    /// <summary>Richtung des Frames (<c>in</c>/<c>out</c>) oder <c>event</c> für normalisierte Ereignisse.</summary>
    public string Direction { get; init; } = string.Empty;

    /// <summary>RPC-Methode, Antworttyp oder Ereignisart.</summary>
    public string MethodOrType { get; init; } = string.Empty;

    /// <summary>Original-JSON-Nutzlast der Nachricht beziehungsweise des Ereignisses.</summary>
    public string Payload { get; init; } = string.Empty;
}

/// <summary>Snapshot eines budgetierten ACP-Sitzungstranskripts.</summary>
public sealed record AcpTranscriptRecording
{
    /// <summary>ID der zugehörigen Aufgabe.</summary>
    public Guid WorkItemId { get; init; }

    /// <summary>Anzeigename des KI-Plugins.</summary>
    public string PluginName { get; init; } = string.Empty;

    /// <summary>Startzeitpunkt der Aufzeichnung.</summary>
    public DateTimeOffset StartUtc { get; init; }

    /// <summary>Endzeitpunkt der Aufzeichnung, falls abgeschlossen.</summary>
    public DateTimeOffset? EndUtc { get; init; }

    /// <summary><c>false</c>, wenn das Budget überschritten wurde und das Präfix unvollständig ist.</summary>
    public bool IsComplete { get; init; }

    /// <summary>Aufgezeichnete Einträge in Empfangs-/Senderreihenfolge.</summary>
    public IReadOnlyList<AcpTranscriptEntry> Entries { get; init; } = [];
}

/// <summary>Budgetierter Speichermitschnitt aller ACP-Frames einer Sitzung. Bei Budgetüberschreitung
/// bleibt wie bei <c>CliOutputRecorder</c> das intakte Präfix erhalten und die Aufnahme stoppt.</summary>
public sealed class AcpTranscriptRecorder
{
    /// <summary>Standard-Budget eines Transkripts in Bytes (analog den Recorder-Defaults des Terminalpfads).</summary>
    public const int DefaultByteBudget = 8 * 1024 * 1024;

    private readonly object _lock = new();
    private readonly List<AcpTranscriptEntry> _entries = [];
    private readonly Guid _workItemId;
    private readonly string _pluginName;
    private readonly int _byteBudget;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly DateTimeOffset _startUtc;
    private int _bufferedBytes;
    private bool _isComplete = true;
    private DateTimeOffset? _endUtc;

    /// <summary>Erstellt einen neuen Transkript-Recorder.</summary>
    /// <param name="workItemId">ID der aufgezeichneten Aufgabe.</param>
    /// <param name="pluginName">Anzeigename des KI-Plugins.</param>
    /// <param name="byteBudget">Byte-Budget der Nutzlasten; bei Überschreitung stoppt die Aufnahme.</param>
    /// <param name="timeProvider">Zeitquelle für die Zeitstempel.</param>
    /// <param name="logger">Optionaler Logger.</param>
    public AcpTranscriptRecorder(Guid workItemId, string pluginName, int byteBudget = DefaultByteBudget,
        TimeProvider? timeProvider = null, ILogger? logger = null)
    {
        _workItemId = workItemId;
        _pluginName = pluginName;
        _byteBudget = byteBudget;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger.Instance;
        _startUtc = _timeProvider.GetUtcNow();
    }

    /// <summary>Zeichnet einen Protokollframe auf.</summary>
    /// <param name="direction">Richtung oder Kategorie des Eintrags.</param>
    /// <param name="methodOrType">RPC-Methode oder Ereignistyp.</param>
    /// <param name="payload">JSON-Nutzlast.</param>
    public void OnFrame(string direction, string methodOrType, string payload)
    {
        if (string.IsNullOrEmpty(payload))
            return;

        var bytes = Encoding.UTF8.GetByteCount(payload);
        lock (_lock)
        {
            if (!_isComplete || _bufferedBytes + bytes > _byteBudget)
            {
                if (_isComplete)
                {
                    _isComplete = false;
                    _logger.LogInformation(
                        "ACP-Transkript für Aufgabe {AufgabeId} gestoppt: Byte-Budget {ByteBudget} überschritten (vollständiges Präfix von {BufferedBytes} Bytes bleibt erhalten).",
                        _workItemId, _byteBudget, _bufferedBytes);
                }
                return;
            }

            _entries.Add(new AcpTranscriptEntry
            {
                TimestampUtc = _timeProvider.GetUtcNow(),
                Direction = direction,
                MethodOrType = methodOrType,
                Payload = payload,
            });
            _bufferedBytes += bytes;
        }
    }

    /// <summary>Schließt die Aufzeichnung ab; weitere Frames werden weiterhin bis zum Budget erfasst,
    /// der Endzeitpunkt bleibt aber fixiert.</summary>
    public void Complete()
    {
        lock (_lock)
        {
            _endUtc ??= _timeProvider.GetUtcNow();
        }
    }

    /// <summary>Liefert eine unabhängige Momentaufnahme der Aufzeichnung.</summary>
    /// <returns>Das aktuelle <see cref="AcpTranscriptRecording"/>.</returns>
    public AcpTranscriptRecording GetRecording()
    {
        lock (_lock)
        {
            return new AcpTranscriptRecording
            {
                WorkItemId = _workItemId,
                PluginName = _pluginName,
                StartUtc = _startUtc,
                EndUtc = _endUtc,
                IsComplete = _isComplete,
                Entries = _entries.ToArray(),
            };
        }
    }
}
