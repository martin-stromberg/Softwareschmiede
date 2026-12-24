using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Softwareschmiede.App.Services;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure;
using Softwareschmiede.Infrastructure.Acp;
using Softwareschmiede.Infrastructure.Terminal;

namespace Softwareschmiede.App.ViewModels;

/// <summary>Art eines gerenderten ACP-Verlaufseintrags.</summary>
public enum AcpSessionEntryKind
{
    /// <summary>Agentenantwort.</summary>
    AgentMessage,
    /// <summary>Denkspur des Agenten.</summary>
    Thought,
    /// <summary>Benutzernachricht.</summary>
    UserMessage,
    /// <summary>Tool-Aufruf inklusive Status.</summary>
    ToolCall,
    /// <summary>Strukturierter Plan.</summary>
    Plan,
    /// <summary>Protokollhinweis.</summary>
    Notice,
    /// <summary>Fehler- oder Diagnoseeintrag.</summary>
    Error,
    /// <summary>Dezenter Zeitmarken-Trenner vor der ersten sichtbaren Ausgabe einer Minute.</summary>
    TimeMarker,
}

/// <summary>Ein für die ACP-Ansicht aufbereiteter Verlaufseintrag.</summary>
public sealed record AcpSessionEntry
{
    /// <summary>Sequenznummer des zugrunde liegenden Protokollereignisses.</summary>
    public long Sequence { get; init; }

    /// <summary>Art des Eintrags für die Template-Auswahl.</summary>
    public AcpSessionEntryKind Kind { get; init; }

    /// <summary>UTC-Ereigniszeitpunkt, aus dem dieser Eintrag unmittelbar abgeleitet wurde.
    /// Bei zusammengeführten oder fortgeschriebenen Karten ist dies der Zeitpunkt des letzten
    /// eingearbeiteten Ereignisses.</summary>
    public DateTimeOffset TimestampUtc { get; init; }

    /// <summary>Barrierefreier Automation-Name für eigenständige Hilfseinträge wie Zeitmarken.</summary>
    public string? AutomationName { get; init; }

    /// <summary>Haupttext des Eintrags.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Optionaler Titel, insbesondere bei Tool-Aufrufen.</summary>
    public string? Title { get; init; }

    /// <summary>Optionaler Protokollstatus, insbesondere bei Tool-Aufrufen.</summary>
    public string? Status { get; init; }

    /// <summary>Korrelations-ID eines Tool-Aufrufs.</summary>
    public string? ToolCallId { get; init; }

    /// <summary>Endanwender-verständliche Überschrift bzw. Sprecherangabe des Eintrags.</summary>
    public string Heading { get; init; } = string.Empty;

    /// <summary>Endanwender-verständlich übersetzter Status des Eintrags.</summary>
    public string? StatusText { get; init; }

    /// <summary>Einzeilige Darstellung eines Werkzeugaufrufs (bevorzugt der Titel, sonst die erste Textzeile).</summary>
    public string? ToolLine { get; init; }

    /// <summary>Unicode-Symbol des Werkzeugstatus (läuft/abgeschlossen/fehlgeschlagen/abgebrochen).</summary>
    public string? StatusGlyph { get; init; }

    /// <summary>Barrierefreie Statusbezeichnung des Werkzeugsymbols für die UI-Automatisierung.</summary>
    public string? StatusAutomationText { get; init; }

    /// <summary>Gibt an, ob der Eintrag wegen seiner Länge zunächst zugeklappt dargestellt wird.</summary>
    public bool IsCollapsible { get; init; }

    /// <summary>Einzeilige Vorschau eines zugeklappten Eintrags.</summary>
    public string? CollapsedText { get; init; }
}

/// <summary>ViewModel einer laufenden ACP-Session. Hydratisiert den Verlauf aus dem geordneten
/// Session-Eventlog und hält ihn anschließend über Live-Events ohne Duplikate aktuell.</summary>
public sealed class AcpSessionViewModel : ViewModelBase, IDisposable
{
    private readonly IAcpSession _session;
    private readonly Action<Action> _dispatcherInvoke;
    private readonly IWorkItemActivityRecorder? _activityRecorder;
    private readonly Guid _workItemId;
    private readonly TimeProvider _timeProvider;
    private readonly Queue<AcpPendingInteraction> _interactionQueue = new();
    private readonly object _interactionSync = new();
    private readonly HashSet<long> _seenSequences = [];
    private readonly HashSet<DateTimeOffset> _markedLocalMinutes = [];
    private DateOnly? _lastTimeMarkerDate;
    private const string FallbackToolText = "Der Agent verwendet ein Werkzeug.";
    private bool _disposed;
    private bool _sessionEnded;
    private bool _isAgentWorking;
    private string _promptInput = string.Empty;
    private AcpPendingInteraction? _pendingInteraction;
    private string? _errorMessage;

    /// <summary>Erstellt ein ViewModel und bindet es an eine bestehende ACP-Session.</summary>
    /// <param name="session">Die anzuzeigende ACP-Session.</param>
    /// <param name="dispatcherInvoke">Optionaler UI-Thread-Marshaller für Tests.</param>
    /// <param name="activityRecorder">Optionaler zentraler Aktivitätsrecorder der produktiven Einbettung.</param>
    /// <param name="workItemId">ID der Aufgabe dieser Session; ohne gültige ID kann keine Aktivität aufgezeichnet werden.</param>
    /// <param name="timeProvider">Optionaler Zeitgeber für die lokale Zeitzone der Zeitmarken-Ableitung (Tests); die Zeitpunkte selbst stammen weiterhin ausschließlich aus den Ereignissen.</param>
    public AcpSessionViewModel(IAcpSession session, Action<Action>? dispatcherInvoke = null,
        IWorkItemActivityRecorder? activityRecorder = null, Guid workItemId = default,
        TimeProvider? timeProvider = null)
    {
        _session = session;
        _dispatcherInvoke = DispatcherInvokeFactory.CreateNonBlocking(dispatcherInvoke);
        _activityRecorder = activityRecorder;
        _workItemId = workItemId;
        _timeProvider = timeProvider ?? TimeProvider.System;

        SendPromptCommand = new AsyncRelayCommand(SendPromptAsync, () => CanSendPrompt);
        RespondToInteractionCommand = new AsyncRelayCommand<string>(RespondToInteractionAsync, optionId => PendingInteraction is not null && !string.IsNullOrWhiteSpace(optionId));

        // Erst abonnieren, dann hydratisieren: Andernfalls können Live-Events zwischen dem Lesen des
        // EventLogs und dem Abonnement dauerhaft verloren gehen. Die Sequence-Deduplizierung in
        // AppendEvent entfernt die dadurch mögliche Überlappung automatisch.
        _session.SessionUpdate += OnSessionUpdate;
        _session.InteractionRequested += OnInteractionRequested;
        _session.Exited += OnSessionEnded;
        _session.RuntimeStatusChanged += OnRuntimeStatusChanged;
        IsAgentWorking = session.RuntimeStatus == CliRuntimeStatus.Running;

        var snapshot = session.EventLog.OrderBy(e => e.Sequence).ToArray();
        foreach (var sessionEvent in snapshot)
            AppendEvent(sessionEvent);
        foreach (var interaction in session.PendingInteractions)
            EnqueueInteraction(interaction);
    }

    /// <summary>Gerenderte Verlaufseinträge in Protokollreihenfolge.</summary>
    public ObservableCollection<AcpSessionEntry> Entries { get; } = [];

    /// <summary>Aktueller Text der Prompt-Eingabezeile.</summary>
    public string PromptInput
    {
        get => _promptInput;
        set
        {
            if (SetProperty(ref _promptInput, value))
            {
                OnPropertyChanged(nameof(CanSendPrompt));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>Aktuell ausstehende Berechtigungsanfrage, falls vorhanden.</summary>
    public AcpPendingInteraction? PendingInteraction
    {
        get => _pendingInteraction;
        private set
        {
            if (SetProperty(ref _pendingInteraction, value))
                OnPropertyChanged(nameof(HasPendingInteraction));
        }
    }

    /// <summary>Gibt an, ob eine Berechtigungskarte angezeigt werden soll.</summary>
    public bool HasPendingInteraction => PendingInteraction is not null;

    /// <summary>Fehlermeldung der Eingabe-/Interaktionsaktionen.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    /// <summary>Gibt an, ob die ACP-Sitzung bereits beendet ist.</summary>
    public bool IsSessionEnded
    {
        get => _sessionEnded;
        private set
        {
            if (SetProperty(ref _sessionEnded, value))
            {
                OnPropertyChanged(nameof(CanSendPrompt));
                OnPropertyChanged(nameof(IsInputEnabled));
                OnPropertyChanged(nameof(SessionStatusMessage));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>Klartext-Hinweis zum Endzustand der Sitzung, falls beendet.</summary>
    public string? SessionStatusMessage => IsSessionEnded
        ? "Die ACP-Sitzung wurde beendet. Neue Eingaben sind nicht mehr möglich. "
          + "Der Verlauf bleibt hier lesbar; der vollständige Mitschnitt ist nur bis zum Ende dieser Anwendung verfügbar — "
          + "exportieren Sie ihn bei Bedarf jetzt über „ACP-Transkript“ in der CLI-Gruppe."
        : null;

    /// <summary>Gibt an, ob die Eingabezeile selbst noch editierbar ist.</summary>
    public bool IsInputEnabled => !_disposed && !IsSessionEnded;

    /// <summary>Gibt an, ob die Prompt-Eingabe gesendet werden kann.</summary>
    public bool CanSendPrompt => !string.IsNullOrWhiteSpace(PromptInput) && IsInputEnabled;

    /// <summary>Gibt an, ob der Agent gerade aktiv einen Turn verarbeitet.</summary>
    public bool IsAgentWorking
    {
        get => _isAgentWorking;
        private set => SetProperty(ref _isAgentWorking, value);
    }

    /// <summary>Sendet den eingegebenen Prompt als <c>session/prompt</c>.</summary>
    public ICommand SendPromptCommand { get; }

    /// <summary>Beantwortet die ausstehende Interaktion mit der als Parameter übergebenen Options-ID.</summary>
    public ICommand RespondToInteractionCommand { get; }

    private async Task SendPromptAsync(CancellationToken ct)
    {
        var prompt = PromptInput.Trim();
        if (prompt.Length == 0)
            return;

        // Frühe verständliche Rückmeldung bei bekanntem in-flight-Zustand: Der Versand wird verhindert,
        // der formulierte Text bleibt vollständig erhalten und kann jederzeit weiterbearbeitet werden.
        // Die vertragsseitige Ablehnung in AcpSession bleibt zusätzlich bestehen (Race-Schutz) und wird
        // unten ebenfalls als nicht bestätigte Übergabe behandelt.
        if (_session.IsTurnInFlight)
        {
            ErrorMessage = "Der Agent verarbeitet noch den vorherigen Prompt. Ihr Text bleibt erhalten — senden Sie ihn erneut, sobald der Antwortschritt abgeschlossen ist.";
            return;
        }

        CliPromptSubmission submission;
        try
        {
            ErrorMessage = null;
            submission = _session.SendPromptAsync(prompt, ct);
            // Die Leerung erfolgt ausschließlich bei bestätigter Übergabe — nicht erst am Turn-Ende:
            // Sobald der session/prompt-Frame vollständig transportiert ist, ist der Prompt beim
            // Agenten wirksam und das Feld für den Folgeprompt frei.
            await submission.Handover.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Nicht bestätigte Übergabe (Schreibfehler, verworfene Session oder vertragsseitige
            // Busy-Ablehnung): Der Eingabetext bleibt bewusst erhalten, damit eine fehlgeschlagene
            // Zustellung den formulierten Prompt nicht zerstört.
            _dispatcherInvoke(() => ErrorMessage = $"Der Prompt konnte nicht gesendet werden: {ex.Message}");
            return;
        }

        // Die Aufzeichnung liegt außerhalb des Übergabe-Catchs: Nach diesem Punkt ist der Prompt
        // fachlich unumkehrbar zugestellt, und ein Aktivitätsfehler darf weder als Übergabefehler
        // erscheinen noch die Leerung des Eingabefelds verhindern. Sie wird deshalb gestartet,
        // bevor die Leerung in den Dispatcher eingereiht wird; die Persistenz selbst verzögert die
        // sichtbare Übergabebestätigung nicht.
        var activityRecording = _activityRecorder is not null && _workItemId != Guid.Empty
            ? _activityRecorder.RecordPromptHandoverAsync(_workItemId)
            : null;

        _dispatcherInvoke(() => PromptInput = string.Empty);
        _ = ObserveTurnCompletionAsync(submission);
        if (activityRecording is not null)
            await activityRecording.ConfigureAwait(false);
    }

    /// <summary>Beobachtet den Turn-Ausgang einer bereits bestätigt übergebenen Prompts ohne jede
    /// Rückwirkung auf den Eingabetext: Ein späterer Fehler oder Abbruch im angenommenen Turn darf
    /// den abgesendeten Text niemals in das Eingabefeld zurückholen.</summary>
    private async Task ObserveTurnCompletionAsync(CliPromptSubmission submission)
    {
        try
        {
            await submission.TurnCompletion.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_disposed)
                return;
            _dispatcherInvoke(() =>
            {
                if (!_disposed)
                    ErrorMessage = $"Der Antwortschritt wurde nicht vollständig abgeschlossen: {ex.Message}";
            });
        }
    }

    private async Task RespondToInteractionAsync(string? optionId, CancellationToken ct)
    {
        var interaction = PendingInteraction;
        if (interaction is null || string.IsNullOrWhiteSpace(optionId))
            return;

        try
        {
            ErrorMessage = null;
            await _session.RespondToInteractionAsync(interaction.RequestId, optionId, ct).ConfigureAwait(false);
            _dispatcherInvoke(ShowNextPendingInteraction);
        }
        catch (InvalidOperationException)
        {
            // Die Anfrage ist bereits anderweitig beantwortet (z. B. automatisch nach dem Ende einer
            // parallelen Aufsicht): Die Karte ist stale und jeder weitere Klick würde denselben Fehler
            // endlos wiederholen. Stattdessen wird die Karte geschlossen und der Verlauf erklärt den Vorgang.
            _dispatcherInvoke(() =>
            {
                ShowNextPendingInteraction();
                Entries.Add(new AcpSessionEntry
                {
                    Kind = AcpSessionEntryKind.Notice,
                    TimestampUtc = _timeProvider.GetUtcNow(),
                    Heading = "Hinweis",
                    Text = "Die Berechtigungsanfrage wurde bereits anderweitig beantwortet.",
                });
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Die Berechtigungskarte bleibt geöffnet, damit die Anwenderin eine andere/erneute Option wählen kann.
            _dispatcherInvoke(() => ErrorMessage = $"Die Antwort auf die Berechtigungsanfrage konnte nicht gesendet werden: {ex.Message}");
        }
    }

    private void OnSessionUpdate(AcpSessionEvent sessionEvent)
        => _dispatcherInvoke(() => AppendEvent(sessionEvent));

    private void OnInteractionRequested(AcpPendingInteraction interaction)
        => _dispatcherInvoke(() => EnqueueInteraction(interaction));

    private void OnRuntimeStatusChanged(object? sender, CliRuntimeStatusChangedEventArgs e)
        => _dispatcherInvoke(() => IsAgentWorking = e.Status == CliRuntimeStatus.Running && !IsSessionEnded);

    private void OnSessionEnded(object? sender, Softwareschmiede.Infrastructure.Terminal.TerminalSessionExitedEventArgs e)
        => _dispatcherInvoke(() =>
        {
            ClearPendingInteractions();
            IsAgentWorking = false;
            IsSessionEnded = true;
        });

    /// <summary>Reiht eine neu eingegangene Interaktion ein. Überlappende ACP-Requests dürfen die
    /// gerade sichtbare Karte nicht überschreiben; andernfalls bliebe ihre Antwort im Agenten aus
    /// und die Sitzung würde für die Anwenderin unerklärlich warten.</summary>
    private void EnqueueInteraction(AcpPendingInteraction interaction)
    {
        lock (_interactionSync)
        {
            if (PendingInteraction?.RequestId == interaction.RequestId
                || _interactionQueue.Any(queued => queued.RequestId == interaction.RequestId))
            {
                return;
            }

            if (PendingInteraction is null)
                PendingInteraction = interaction;
            else
                _interactionQueue.Enqueue(interaction);
        }
    }

    /// <summary>Schließt die beantwortete Karte und blendet unmittelbar die nächste noch offene
    /// Interaktion ein, damit keine Agentenanfrage unsichtbar und unbeantwortbar zurückbleibt.</summary>
    private void ShowNextPendingInteraction()
    {
        lock (_interactionSync)
            PendingInteraction = _interactionQueue.Count > 0 ? _interactionQueue.Dequeue() : null;
    }

    private void ClearPendingInteractions()
    {
        lock (_interactionSync)
        {
            _interactionQueue.Clear();
            PendingInteraction = null;
        }
    }

    private void AppendEvent(AcpSessionEvent sessionEvent)
    {
        // Die Deduplizierung ist bewusst von der gerenderten Liste entkoppelt: Das Chunk-Merging
        // überschreibt die Sequenznummer einer wachsenden Karte mit der des jeweils letzten Chunks,
        // wodurch die eingeschmolzenen Zwischensequenzen in Entries nicht mehr existieren. Träfe
        // eine solche Sequenz über das Hydratisierungs-Überlappungsfenster (erst abonnieren, dann
        // EventLog-Snapshot) erneut ein, würde sie ohne dieses HashSet als doppelte Teil-Karte erscheinen.
        // Sequenz 0 ist der Initialwert manuell erzeugter Testereignisse ohne echte Protokollsequenz
        // und wird deshalb nie als Duplikat gewertet.
        if (sessionEvent.Sequence > 0 && !_seenSequences.Add(sessionEvent.Sequence))
            return;

        var entry = Map(sessionEvent);
        if (entry is null)
            return;

        // Jede sichtbare Ausgabe läuft zuerst durch dieselbe ereigniszeitpunktbasierte
        // Zeitmarken-Ableitung — live wie hydratisiert. Die Marke wird höchstens einmal je
        // lokaler Minuten-Belegung eingefügt und danach niemals verändert oder entfernt.
        EnsureTimeMarker(sessionEvent);

        if (entry.Kind == AcpSessionEntryKind.ToolCall && !string.IsNullOrWhiteSpace(entry.ToolCallId))
        {
            var existingIndex = -1;
            for (var i = Entries.Count - 1; i >= 0; i--)
            {
                if (Entries[i].Kind == AcpSessionEntryKind.ToolCall && Entries[i].ToolCallId == entry.ToolCallId)
                {
                    existingIndex = i;
                    break;
                }
            }
            if (existingIndex >= 0)
            {
                // tool_call_update trägt typischerweise nur das Status-Delta und lässt Titel/Text weg.
                // Ohne Zusammenführung würde der Update-Eintrag den ursprünglichen Aufruf verdrängen
                // und Titel sowie Inhalt aus der Ansicht löschen. Die einmalige fortgeschriebene Karte
                // wird danach verbindlich ans aktuelle Verlaufsende verschoben: So bleibt ihre Position
                // eine reine Funktion der Ereignissequenz und bei Hydratisierung exakt reproduzierbar.
                var existing = Entries[existingIndex];
                var mergedTitle = entry.Title ?? existing.Title;
                var mergedText = string.IsNullOrWhiteSpace(entry.Text)
                    || string.Equals(entry.Text, entry.ToolCallId, StringComparison.Ordinal)
                    || string.Equals(entry.Text, FallbackToolText, StringComparison.Ordinal)
                    ? existing.Text
                    : entry.Text;
                var merged = entry with
                {
                    Title = mergedTitle,
                    Text = mergedText,
                    ToolLine = BuildToolLine(mergedTitle, mergedText),
                };
                Entries.RemoveAt(existingIndex);
                Entries.Add(merged);
                return;
            }
        }

        if (IsTextEntryKind(entry.Kind) && Entries.Count > 0)
        {
            var lastIndex = Entries.Count - 1;
            var last = Entries[lastIndex];
            if (last.Kind == entry.Kind
                && entry.Sequence == last.Sequence + 1
                && GetLocalMinute(last.TimestampUtc) == GetLocalMinute(entry.TimestampUtc))
            {
                // agent_*_chunk ist ein Transport-Stück einer Nachricht, keine eigene Chat-Antwort.
                // Ununterbrochen aufeinanderfolgende Chunks derselben Sprecherart werden daher als
                // eine wachsende, lesbare Karte gerendert statt als viele kleine Einzelkarten. Das
                // Merging endet ausdrücklich an jeder Minutengrenze, damit die Zeitmarke der neuen
                // Minute an ihrer chronologisch korrekten Position zwischen beiden Textteilen steht.
                Entries[lastIndex] = last with
                {
                    Sequence = entry.Sequence,
                    TimestampUtc = entry.TimestampUtc,
                    Text = last.Text + entry.Text,
                };
                return;
            }
        }

        Entries.Add(entry);
    }

    /// <summary>Fügt bei der ersten sichtbaren Ausgabe einer lokalen Minute genau eine unveränderliche
    /// Zeitmarke am aktuellen Verlaufsende ein. Die Entscheidung nutzt ausschließlich den im Ereignis
    /// mitgeführten UTC-Zeitpunkt und die konfigurierte lokale Benutzerzeitzone — niemals den Render-
    /// oder Öffnungszeitpunkt. Bereits markierte Minuten bleiben markiert, auch wenn eine Tool-Karte
    /// später an das Ende verschoben wird; dies ist die verbindlich akzeptierte Voraussetzung für den
    /// dokumentierten Randfall einer verwaisten Marke.</summary>
    private void EnsureTimeMarker(AcpSessionEvent sessionEvent)
    {
        var minute = GetLocalMinute(sessionEvent.TimestampUtc);
        if (!_markedLocalMinutes.Add(minute))
            return;

        var date = DateOnly.FromDateTime(minute.DateTime);
        var includeDate = _lastTimeMarkerDate is null || _lastTimeMarkerDate.Value != date;
        _lastTimeMarkerDate = date;
        var timeText = minute.ToString("HH:mm", CultureInfo.InvariantCulture);
        Entries.Add(new AcpSessionEntry
        {
            Sequence = sessionEvent.Sequence,
            Kind = AcpSessionEntryKind.TimeMarker,
            TimestampUtc = sessionEvent.TimestampUtc,
            Text = includeDate
                ? minute.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture)
                : timeText,
            AutomationName = $"Ausgaben um {timeText}",
        });
    }

    private DateTimeOffset GetLocalMinute(DateTimeOffset timestampUtc)
    {
        var local = TimeZoneInfo.ConvertTime(timestampUtc, _timeProvider.LocalTimeZone);
        return new DateTimeOffset(
            local.Year,
            local.Month,
            local.Day,
            local.Hour,
            local.Minute,
            0,
            local.Offset);
    }

    private static bool IsTextEntryKind(AcpSessionEntryKind kind)
        => kind is AcpSessionEntryKind.AgentMessage or AcpSessionEntryKind.Thought or AcpSessionEntryKind.UserMessage;

    private AcpSessionEntry? Map(AcpSessionEvent sessionEvent)
    {
        var kind = sessionEvent.Kind switch
        {
            AcpSessionEventKind.AgentMessage => AcpSessionEntryKind.AgentMessage,
            AcpSessionEventKind.Thought => AcpSessionEntryKind.Thought,
            AcpSessionEventKind.UserMessage => AcpSessionEntryKind.UserMessage,
            AcpSessionEventKind.ToolCall => AcpSessionEntryKind.ToolCall,
            AcpSessionEventKind.Plan => AcpSessionEntryKind.Plan,
            AcpSessionEventKind.Error => AcpSessionEntryKind.Error,
            _ => AcpSessionEntryKind.Notice,
        };

        var agentDisplayName = string.IsNullOrWhiteSpace(_session.AgentName) ? "KI" : _session.AgentName!;
        var heading = kind switch
        {
            AcpSessionEntryKind.AgentMessage => agentDisplayName,
            AcpSessionEntryKind.Thought => $"{agentDisplayName} denkt",
            AcpSessionEntryKind.UserMessage => "Du",
            AcpSessionEntryKind.ToolCall => "Werkzeug",
            AcpSessionEntryKind.Plan => "Plan",
            AcpSessionEntryKind.Error => "Fehler",
            _ => "Hinweis",
        };

        var text = sessionEvent.Text ?? string.Empty;
        if (sessionEvent.Kind == AcpSessionEventKind.Plan && sessionEvent.PlanEntries is not null)
            text = string.Join(Environment.NewLine, sessionEvent.PlanEntries.Select((entry, index) => $"{index + 1}. {entry.Content}"));

        if (string.IsNullOrWhiteSpace(text) && sessionEvent.Kind == AcpSessionEventKind.ToolCall)
            text = sessionEvent.Title ?? FallbackToolText;

        var statusText = TranslateStatus(sessionEvent.Status);
        var isCollapsible = kind == AcpSessionEntryKind.UserMessage && IsCollapsibleText(text);

        return new AcpSessionEntry
        {
            Sequence = sessionEvent.Sequence,
            Kind = kind,
            TimestampUtc = sessionEvent.TimestampUtc,
            Text = text,
            Title = sessionEvent.Title,
            Status = sessionEvent.Status,
            StatusText = statusText,
            ToolCallId = sessionEvent.ToolCallId,
            Heading = heading,
            ToolLine = kind == AcpSessionEntryKind.ToolCall ? BuildToolLine(sessionEvent.Title, text) : null,
            StatusGlyph = kind == AcpSessionEntryKind.ToolCall ? StatusToGlyph(sessionEvent.Status) : null,
            StatusAutomationText = kind == AcpSessionEntryKind.ToolCall && statusText is not null ? $"Status: {statusText}" : null,
            IsCollapsible = isCollapsible,
            CollapsedText = isCollapsible ? BuildCollapsedText(text) : null,
        };
    }

    /// <summary>Ein Prompt gilt als aufklappbar, wenn er mehrere Zeilen umfasst oder eine einzelne
    /// Zeile deutlich über das hinausgeht, was im kompakten Verlauf ohnehin sichtbar wäre.</summary>
    private static bool IsCollapsibleText(string text)
        => text.Contains('\n', StringComparison.Ordinal) || text.Length > CollapsibleLengthThreshold;

    private const int CollapsibleLengthThreshold = 140;
    private const int CollapsedPreviewLength = 100;

    private static string BuildCollapsedText(string text)
    {
        var firstLine = text.Split('\n')[0].TrimEnd('\r');
        return firstLine.Length <= CollapsedPreviewLength
            ? firstLine + " …"
            : string.Concat(firstLine.AsSpan(0, CollapsedPreviewLength), " …");
    }

    private static string BuildToolLine(string? title, string text)
    {
        var source = !string.IsNullOrWhiteSpace(title) ? title! : text;
        var firstLine = source.Split('\n')[0].TrimEnd('\r');
        return firstLine.Trim();
    }

    private static string StatusToGlyph(string? status) => status switch
    {
        "completed" => "✓",
        "failed" => "✗",
        "cancelled" or "canceled" => "⊘",
        _ => "⟳",
    };

    private static string? TranslateStatus(string? status) => status switch
    {
        null or "" => null,
        "pending" => "wartet",
        "in_progress" => "läuft",
        "completed" => "abgeschlossen",
        "failed" => "fehlgeschlagen",
        "cancelled" or "canceled" => "abgebrochen",
        _ => status,
    };

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _session.SessionUpdate -= OnSessionUpdate;
        _session.InteractionRequested -= OnInteractionRequested;
        _session.Exited -= OnSessionEnded;
        _session.RuntimeStatusChanged -= OnRuntimeStatusChanged;
    }
}
