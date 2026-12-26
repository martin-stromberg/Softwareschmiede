using System.Collections.ObjectModel;
using System.Windows.Input;
using Softwareschmiede.App.Localization;
using Softwareschmiede.App.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Acp;

namespace Softwareschmiede.App.ViewModels;

/// <summary>Präsentationsmodell des Projektchats über der durable konsolidierten
/// Orchestrierungs-Transkriptquelle. Es besitzt bewusst keine Live-ACP-Session und versucht auch
/// nicht, eine solche vorzutäuschen: Die Anzeige nutzt dieselbe datenquellen-neutrale
/// Chat-Aufbereitung und dasselbe Control wie der Aufgaben-Chat, während das Absenden ausschließlich
/// die durable FIFO-Zwischenprompt-Warteschlange des Projekts bedient.</summary>
public sealed class ProjectOrchestrationChatViewModel : ViewModelBase, IAcpSessionControlViewModel
{
    private const long RenderSequenceStride = 16;
    private const long LegacyRenderSequenceOffset = 1_000_000_000;
    private readonly Func<string, CancellationToken, Task> _enqueuePromptAsync;
    private readonly Func<Guid, CancellationToken, Task>? _deletePromptAsync;
    private readonly Action<Action> _dispatcherInvoke;
    private string _promptInput = string.Empty;
    private string? _errorMessage;
    private bool _isInputEnabled;
    private bool _isAgentWorking;
    private bool _hasQueueItems;

    /// <summary>Erstellt das Projektchat-Modell.</summary>
    /// <param name="enqueuePromptAsync">Fachlicher durable FIFO-Aufnahmepfad; kein Live-session/prompt.</param>
    /// <param name="dispatcherInvoke">Optionaler UI-Thread-Marshaller für Tests.</param>
    /// <param name="deletePromptAsync">Optionaler fachlicher Löschpfad für noch wartende Prompts.</param>
    public ProjectOrchestrationChatViewModel(
        Func<string, CancellationToken, Task> enqueuePromptAsync,
        Action<Action>? dispatcherInvoke = null,
        Func<Guid, CancellationToken, Task>? deletePromptAsync = null)
    {
        _enqueuePromptAsync = enqueuePromptAsync;
        _deletePromptAsync = deletePromptAsync;
        _dispatcherInvoke = DispatcherInvokeFactory.CreateNonBlocking(dispatcherInvoke);
        SendPromptCommand = new AsyncRelayCommand(SendPromptAsync, () => CanSendPrompt);
        RespondToInteractionCommand = new RelayCommand<string>(_ => { }, _ => false);
        // Guid? statt Guid ist hier bewusst erforderlich: WPF ruft CanExecute beim
        // erstmaligen Aktivieren/Aufräumen der Vorlage auch mit null auf, bevor bzw. nachdem
        // CommandParameter an ein konkretes Element gebunden ist. Ein generischer nicht-nullbarer
        // Guid-Command würde diesen UI-Nullparameter bereits beim Cast unbehandelt unboxen.
        DeletePromptCommand = new AsyncRelayCommand<Guid?>(DeletePromptAsync, id => _deletePromptAsync is not null && id is not null && id.Value != Guid.Empty);
    }

    /// <summary>Gerenderte Verlaufseinträge in derselben Form wie im Aufgaben-Chat.</summary>
    public ObservableCollection<AcpSessionEntry> Entries { get; } = [];

    /// <summary>Chatartig dargestellte, noch nicht abgeschlossene Zwischenprompts und Ereignisse.</summary>
    public ObservableCollection<OrchestrationQueueDisplayItem> QueueItems { get; } = [];

    /// <summary>Gibt an, ob aktuell Warteschlangeneinträge sichtbar sind.</summary>
    public bool HasQueueItems
    {
        get => _hasQueueItems;
        private set => SetProperty(ref _hasQueueItems, value);
    }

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

    /// <summary>Fehlermeldung der Eingabeaktion.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    /// <summary>Projektchats besitzen keine interaktiven Live-Berechtigungskarten; durable
    /// automatische Berechtigungsentscheidungen erscheinen stattdessen als Verlaufs-Hinweise.</summary>
    public AcpPendingInteraction? PendingInteraction => null;

    /// <summary>Immer <see langword="null"/>; siehe <see cref="PendingInteraction"/>.</summary>
    public string? PendingInteractionDisplayTitle => null;

    /// <summary>Immer <see langword="false"/>; siehe <see cref="PendingInteraction"/>.</summary>
    public bool HasPendingInteraction => false;

    /// <summary>Der durable Projektchat hat keinen endgültigen Sitzungsendzustand dieser Ansicht.</summary>
    public string? SessionStatusMessage => null;

    /// <summary>Gibt an, ob die Eingabezeile editierbar ist.</summary>
    public bool IsInputEnabled
    {
        get => _isInputEnabled;
        private set
        {
            if (SetProperty(ref _isInputEnabled, value))
            {
                OnPropertyChanged(nameof(CanSendPrompt));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>Gibt an, ob die Prompt-Eingabe in die FIFO aufgenommen werden kann.</summary>
    public bool CanSendPrompt => !string.IsNullOrWhiteSpace(PromptInput) && IsInputEnabled;

    /// <summary>Gibt an, ob der Orchestrierungsagent gerade sichtbar arbeitet.</summary>
    public bool IsAgentWorking
    {
        get => _isAgentWorking;
        private set => SetProperty(ref _isAgentWorking, value);
    }

    /// <summary>Nimmt den Eingabetext ausschließlich in die durable FIFO auf.</summary>
    public ICommand SendPromptCommand { get; }

    /// <summary>Löscht einen noch wartenden Zwischenprompt über den injizierten fachlichen Pfad.</summary>
    public ICommand DeletePromptCommand { get; }

    /// <summary>Nie ausführbarer Platzhalter, damit das wiederverwendete Control keine
    /// Live-Interaktionssemantik am Projektchat annimmt.</summary>
    public ICommand RespondToInteractionCommand { get; }

    /// <summary>Aktualisiert die Eingabefähigkeit und die grobe Arbeitsanzeige anhand der
    /// fachlich ermittelten Orchestrierungseinsicht.</summary>
    public void UpdateAvailability(bool inputEnabled, bool isAgentWorking)
    {
        IsInputEnabled = inputEnabled;
        IsAgentWorking = isAgentWorking;
    }

    /// <summary>Aktualisiert die kombinierte Warteschlange aus den beiden durable Quellen. Die
    /// Darstellung gruppiert aktuell zugestellte/verarbeitete Arbeit vor noch wartender Arbeit;
    /// innerhalb der wartenden Arbeit behalten Zwischenprompts ihre FIFO- und Ereignisse ihre
    /// lokale Sequenzordnung. Abgeschlossene Einträge verschwinden aus der Warteschlange, weil sie
    /// ab dann im Gesprächsstrom nachvollziehbar sind. Diese Methode verändert keine durable
    /// Reihenfolge und keinen Zustellzustand.</summary>
    public void UpdateQueue(
        IReadOnlyList<ProjectOrchestrationUserPrompt> userPrompts,
        IReadOnlyList<ProjectOrchestrationEvent> events)
    {
        var activePrompts = userPrompts
            .Where(x => x.Status == ProjectOrchestrationUserPromptStatus.Processing)
            .OrderBy(x => x.StartedUtc ?? x.CreatedUtc)
            .ThenBy(x => x.Id)
            .Select(OrchestrationQueueDisplayItem.FromUserPrompt);
        var activeEvents = events
            .Where(x => x.Status is ProjectOrchestrationEventStatus.Delivered or ProjectOrchestrationEventStatus.Processing)
            .OrderBy(x => x.LocalSequence)
            .Select(OrchestrationQueueDisplayItem.FromEvent);
        var failedPrompts = userPrompts
            .Where(x => x.Status == ProjectOrchestrationUserPromptStatus.Failed)
            .OrderBy(x => x.CreatedUtc)
            .ThenBy(x => x.Id)
            .Select(OrchestrationQueueDisplayItem.FromUserPrompt);
        var pendingPrompts = userPrompts
            .Where(x => x.Status == ProjectOrchestrationUserPromptStatus.Pending)
            .OrderBy(x => x.CreatedUtc)
            .ThenBy(x => x.Id)
            .Select(OrchestrationQueueDisplayItem.FromUserPrompt);
        var pendingEvents = events
            .Where(x => x.Status == ProjectOrchestrationEventStatus.Pending)
            .OrderBy(x => x.LocalSequence)
            .Select(OrchestrationQueueDisplayItem.FromEvent);
        var items = activePrompts
            .Concat(activeEvents)
            .Concat(failedPrompts)
            .Concat(pendingPrompts)
            .Concat(pendingEvents)
            .ToArray();
        DisplayListSync.SyncItems(QueueItems, items);
        HasQueueItems = QueueItems.Count != 0;
    }

    private async Task DeletePromptAsync(Guid? promptId, CancellationToken ct)
    {
        if (_deletePromptAsync is null || promptId is null || promptId.Value == Guid.Empty)
            return;
        await _deletePromptAsync(promptId.Value, ct).ConfigureAwait(false);
    }

    /// <summary>Überführt die bereits kuratierte durable Transkriptlesung in denselben
    /// normalisierten ACP-Ereignisstrom, den auch die Aufgabenansicht rendert, und synchronisiert
    /// das Ergebnis minimalinvasiv in die sichtbare Sammlung. Aktualisierungen laufend
    /// fortgeschriebener durabler Karten ersetzen nur die veränderten Einträge; unveränderte
    /// Präfixe bleiben objekt- und positionsstabil.</summary>
    public void UpdateTranscript(
        IReadOnlyList<ProjectOrchestrationTranscriptEntry> transcript,
        string? agentDisplayName,
        TimeProvider? timeProvider = null)
    {
        var renderer = new AcpSessionTranscriptRenderer(
            () => string.IsNullOrWhiteSpace(agentDisplayName) ? UiStrings.Get("Orch_ChatAgentFallback") : agentDisplayName,
            timeProvider);
        var events = MapTranscript(transcript);
        foreach (var sessionEvent in events)
            renderer.AppendEvent(sessionEvent);

        DisplayListSync.SyncItems(Entries, renderer.Entries.ToArray());
    }

    /// <summary>Bildet durable Transkriptzeilen auf normalisierte Chat-Ereignisse ab. Die durable
    /// Zeilen sind bereits konsolidiert; deshalb erhalten ihre synthetischen Render-Sequenzen
    /// absichtlich Abstände, damit der streamorientierte Chunk-Merger niemals zwei eigenständige
    /// durable Karten erneut zu einer einzigen Nachricht verschmilzt.</summary>
    internal static IReadOnlyList<AcpSessionEvent> MapTranscript(IReadOnlyList<ProjectOrchestrationTranscriptEntry> transcript)
    {
        var result = new List<AcpSessionEvent>(transcript.Count);
        for (var index = 0; index < transcript.Count; index++)
        {
            var entry = transcript[index];
            var kind = entry.EntryType switch
            {
                "agent" => AcpSessionEventKind.AgentMessage,
                "thought" => AcpSessionEventKind.Thought,
                "user" => AcpSessionEventKind.UserMessage,
                "tool" => AcpSessionEventKind.ToolCall,
                "plan" => AcpSessionEventKind.Plan,
                "error" => AcpSessionEventKind.Error,
                _ => AcpSessionEventKind.Notice,
            };
            var sequence = entry.Sequence.HasValue
                ? checked(entry.Sequence.Value * RenderSequenceStride)
                : LegacyRenderSequenceOffset + ((index + 1L) * RenderSequenceStride);
            string? title = null;
            string? status = null;
            if (kind == AcpSessionEventKind.ToolCall)
                (title, status) = ParseToolText(entry.Text);

            result.Add(new AcpSessionEvent
            {
                Sequence = sequence,
                Kind = kind,
                TimestampUtc = entry.TimestampUtc,
                Text = entry.Text,
                ToolCallId = kind == AcpSessionEventKind.ToolCall ? entry.CorrelationId : null,
                SessionId = entry.SessionId,
                Title = title,
                Status = status,
            });
        }

        return result;
    }

    /// <summary>Leitet die im durable Kuratierungstext bereits enthaltene Werkzeuganzeige in die
    /// strukturierten Felder der gemeinsamen Chatdarstellung über. Der vollständige kuratierte Text
    /// bleibt zusätzlich erhalten; der Titel dient nur der kompakten Kopfzeile.</summary>
    private static (string? Title, string? Status) ParseToolText(string text)
    {
        var title = text;
        const string callPrefix = "Werkzeugaufruf: ";
        const string updatePrefix = "Werkzeugstatus aktualisiert: ";
        if (title.StartsWith(callPrefix, StringComparison.Ordinal))
            title = title[callPrefix.Length..];
        else if (title.StartsWith(updatePrefix, StringComparison.Ordinal))
            title = title[updatePrefix.Length..];

        string? status = null;
        var separatorIndex = title.LastIndexOf(" — ", StringComparison.Ordinal);
        if (separatorIndex >= 0)
        {
            var statusText = title[(separatorIndex + 3)..].Trim();
            status = statusText switch
            {
                "wartet" => "pending",
                "läuft" => "in_progress",
                "abgeschlossen" => "completed",
                "fehlgeschlagen" => "failed",
                "abgebrochen" => "cancelled",
                _ => null,
            };
            if (status is not null)
                title = title[..separatorIndex];
        }

        title = title.Trim();
        return (title.Length == 0 ? null : title, status);
    }

    private async Task SendPromptAsync(CancellationToken ct)
    {
        var prompt = PromptInput.Trim();
        if (prompt.Length == 0)
            return;

        try
        {
            ErrorMessage = null;
            await _enqueuePromptAsync(prompt, ct).ConfigureAwait(false);
            // Erst die erfolgreiche durable FIFO-Aufnahme ist die verbindliche Übergabe. Erst danach
            // wird das Feld geleert; jeder Aufnahmefehler lässt den formulierten Text unverändert stehen.
            _dispatcherInvoke(() => PromptInput = string.Empty);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _dispatcherInvoke(() => ErrorMessage = string.Format(UiStrings.Get("Orch_ChatPromptEnqueueErrorFormat"), ex.Message));
        }
    }
}
