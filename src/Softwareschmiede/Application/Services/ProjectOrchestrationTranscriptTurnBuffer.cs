using System.Security.Cryptography;
using System.Text;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Turn-bezogener Konsolidierungspuffer des Orchestrierungsverlaufs. Er hält rohe
/// Beobachtungen nur so lange im Speicher, bis ihre konsolidierte Darstellung durable geschrieben
/// wurde. Schlägt ein Schreibversuch fehl, bleibt der unveränderte Ausgangszustand erhalten und
/// derselbe Schreibversuch wird später vollständig wiederholt — dadurch entstehen weder verlorene
/// noch doppelt angehängte Textfragmente.</summary>
internal sealed class ProjectOrchestrationTranscriptTurnBuffer
{
    private readonly object _sync = new();
    private readonly List<OrchestratedAcpUpdateObservation> _pendingUpdates = [];
    private TranscriptRowState? _activeTextRow;
    private Dictionary<string, TranscriptRowState> _toolRows = new(StringComparer.Ordinal);

    internal ProjectOrchestrationTranscriptTurnBuffer(string? turnId)
    {
        TurnId = turnId;
    }

    internal string? TurnId { get; }

    internal bool HasPendingUpdates
    {
        get { lock (_sync) return _pendingUpdates.Count > 0; }
    }

    internal void AddUpdates(IReadOnlyList<OrchestratedAcpUpdateObservation> updates)
    {
        if (updates.Count == 0)
            return;
        lock (_sync)
        {
            _pendingUpdates.AddRange(updates);
        }
    }

    /// <summary>Beendet die laufende Textgruppe am Turn-Ende. Verspätete Nachläufer desselben
    /// Turns bleiben über die TurnId korreliert, dürfen aber keine bereits abgeschlossene
    /// Sprechkarte nachträglich übergreifend fortsetzen.</summary>
    internal void CloseOpenGroups()
    {
        lock (_sync)
        {
            _activeTextRow = null;
        }
    }

    /// <summary>Erzeugt eine isolierte Schreibarbeitskopie. Erst nach erfolgreichem durablem
    /// Speichern wird diese Kopie durch <see cref="CommitWrite"/> in den Ausgangszustand übernommen.</summary>
    internal WriteSnapshot? CreateWriteSnapshot()
    {
        lock (_sync)
        {
            if (_pendingUpdates.Count == 0)
                return null;
            return new WriteSnapshot(
                TurnId,
                _pendingUpdates.ToArray(),
                _activeTextRow?.Clone(),
                _toolRows.ToDictionary(x => x.Key, x => x.Value.Clone(), StringComparer.Ordinal));
        }
    }

    internal void CommitWrite(WriteSnapshot snapshot)
    {
        lock (_sync)
        {
            var removeCount = Math.Min(snapshot.UpdateCount, _pendingUpdates.Count);
            _pendingUpdates.RemoveRange(0, removeCount);
            _activeTextRow = snapshot.CommittedActiveTextRow;
            _toolRows = snapshot.CommittedToolRows;
        }
    }

    /// <summary>Konsolidierte Zeilenarbeitskopie eines Schreibversuchs. Die Objekte sind Klone;
    /// der Ausgangszustand ändert sich während der Datenbankarbeit niemals.</summary>
    internal sealed class WriteSnapshot
    {
        private readonly HashSet<Guid> _mutationRowIds = [];
        private readonly List<TranscriptRowState> _mutationsInFirstUseOrder = [];
        private TranscriptRowState? _activeTextRow;
        private readonly Dictionary<string, TranscriptRowState> _toolRows;

        internal WriteSnapshot(
            string? turnId,
            IReadOnlyList<OrchestratedAcpUpdateObservation> updates,
            TranscriptRowState? activeTextRow,
            Dictionary<string, TranscriptRowState> toolRows)
        {
            TurnId = turnId;
            Updates = updates;
            _activeTextRow = activeTextRow;
            _toolRows = toolRows;
        }

        internal string? TurnId { get; }
        internal IReadOnlyList<OrchestratedAcpUpdateObservation> Updates { get; }
        internal int UpdateCount => Updates.Count;
        internal IReadOnlyList<TranscriptRowState> MutationsInFirstUseOrder => _mutationsInFirstUseOrder;
        internal bool HasChanges => _mutationsInFirstUseOrder.Count > 0;
        internal TranscriptRowState? CommittedActiveTextRow => _activeTextRow;
        internal Dictionary<string, TranscriptRowState> CommittedToolRows => _toolRows;

        internal void ProcessUpdates()
        {
            foreach (var update in Updates)
            {
                var mapped = ProjectOrchestrationTranscriptMapper.MapDetailed(update);
                if (mapped is null)
                    continue;

                if (mapped.IsStreamingChunk)
                {
                    AppendTextChunk(update, mapped);
                    continue;
                }

                // Jedes nicht-textuelle Update beendet die laufende Textgruppe fachlich. Dadurch
                // werden nur ununterbrochene Fragmente desselben Sprechers zu einer Nachricht
                // zusammengeführt; ein späterer Text nach einem Werkzeug beginnt eine neue Karte.
                _activeTextRow = null;

                if (mapped.IsToolOperation
                    && !string.IsNullOrWhiteSpace(mapped.CorrelationId)
                    && _toolRows.TryGetValue(mapped.CorrelationId, out var existingToolRow))
                {
                    existingToolRow.Text = mapped.Text;
                    existingToolRow.CorrelationId = mapped.CorrelationId;
                    existingToolRow.SessionId = update.SessionId ?? existingToolRow.SessionId;
                    MarkMutation(existingToolRow);
                    continue;
                }

                var row = new TranscriptRowState
                {
                    RowId = Guid.NewGuid(),
                    EntryType = mapped.EntryType,
                    Text = mapped.Text,
                    SessionId = update.SessionId,
                    TimestampUtc = update.TimestampUtc,
                    GroupId = mapped.IsToolOperation && !string.IsNullOrWhiteSpace(mapped.CorrelationId)
                        ? CreateToolGroupId(mapped.CorrelationId)
                        : null,
                    CorrelationId = mapped.CorrelationId,
                };
                if (mapped.IsToolOperation && !string.IsNullOrWhiteSpace(mapped.CorrelationId))
                    _toolRows[mapped.CorrelationId] = row;
                MarkMutation(row);
            }
        }

        internal void MarkPersistedRows()
        {
            foreach (var row in _mutationsInFirstUseOrder)
                row.Persisted = true;
        }

        private void AppendTextChunk(OrchestratedAcpUpdateObservation update, ProjectOrchestrationTranscriptUpdateMapping mapped)
        {
            if (_activeTextRow is null
                || !string.Equals(_activeTextRow.EntryType, mapped.EntryType, StringComparison.Ordinal)
                || !string.Equals(_activeTextRow.SessionId ?? string.Empty, update.SessionId ?? string.Empty, StringComparison.Ordinal))
            {
                _activeTextRow = new TranscriptRowState
                {
                    RowId = Guid.NewGuid(),
                    EntryType = mapped.EntryType,
                    Text = mapped.Text,
                    SessionId = update.SessionId,
                    TimestampUtc = update.TimestampUtc,
                    GroupId = "text:" + Guid.NewGuid().ToString("N"),
                };
                MarkMutation(_activeTextRow);
                return;
            }

            // Transportfragmente werden exakt aneinandergesetzt. Es wird bewusst kein künstliches
            // Trennzeichen erfunden: Leerzeichen und Zeilenumbrüche gehören bereits zum Protokolltext.
            _activeTextRow.Text += mapped.Text;
            _activeTextRow.SessionId = update.SessionId ?? _activeTextRow.SessionId;
            MarkMutation(_activeTextRow);
        }

        private void MarkMutation(TranscriptRowState row)
        {
            if (_mutationRowIds.Add(row.RowId))
                _mutationsInFirstUseOrder.Add(row);
        }

        private static string CreateToolGroupId(string correlationId)
        {
            // Die fachliche ToolCall-ID bleibt unverändert in CorrelationId erhalten. Die
            // zugehörige Gruppenmarke ist dagegen nur eine kompakte durable Cluster-Marke und
            // bleibt deshalb auch bei sehr langen transportseitigen IDs schemafest.
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(correlationId))).ToLowerInvariant();
            return "tool:" + hash[..24];
        }
    }

    /// <summary>Arbeitskopie einer konsolidierten persistenten Verlaufszeile.</summary>
    internal sealed class TranscriptRowState
    {
        internal required Guid RowId { get; init; }
        internal required string EntryType { get; init; }
        internal required string Text { get; set; }
        internal string? SessionId { get; set; }
        internal DateTimeOffset TimestampUtc { get; init; }
        internal string? GroupId { get; init; }
        internal string? CorrelationId { get; set; }
        internal bool Persisted { get; set; }
        internal long? Sequence { get; set; }

        internal TranscriptRowState Clone()
            => new()
            {
                RowId = RowId,
                EntryType = EntryType,
                Text = Text,
                SessionId = SessionId,
                TimestampUtc = TimestampUtc,
                GroupId = GroupId,
                CorrelationId = CorrelationId,
                Persisted = Persisted,
                Sequence = Sequence,
            };
    }
}
