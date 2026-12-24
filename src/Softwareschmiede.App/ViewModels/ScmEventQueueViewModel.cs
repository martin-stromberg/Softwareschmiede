using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.App.Extensions;
using Softwareschmiede.App.Services;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;

namespace Softwareschmiede.App.ViewModels;

/// <summary>Persistente SCM-Queue mit ausschließlich expliziten, rungebundenen Benutzeraktionen.</summary>
public sealed class ScmEventQueueViewModel : ViewModelBase, IDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ScmEventChangeNotifier _notifier;
    private readonly IDialogService _dialogs;
    private readonly ILogger<ScmEventQueueViewModel> _logger;
    private readonly Action<Action> _dispatch;
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private ScmEventQueueItem? _selectedEvent;
    private string _selectedFilter = ScmIncomingEventStatus.Wartend;
    private string? _message;
    private string? _diagnostics;
    private bool _isBusy;
    private bool _isLoading;
    private bool _hasLoaded;
    private string? _loadError;
    private string? _monitoringNotice;
    private bool _disposed;

    /// <summary>Initialisiert eine Ansicht ohne einen langlebigen Datenbankkontext.</summary>
    public ScmEventQueueViewModel(IServiceScopeFactory scopes, ScmEventChangeNotifier notifier, IDialogService dialogs,
        ILogger<ScmEventQueueViewModel> logger)
    {
        _scopes = scopes;
        _notifier = notifier;
        _dialogs = dialogs;
        _logger = logger;
        _dispatch = DispatcherInvokeFactory.Create(null);
        RefreshCommand = Command(async ct => await RefreshAsync(ct));
        RetrySourcesCommand = Command(async ct =>
        {
            using var scope = _scopes.CreateScope();
            var monitoringEnabled = await scope.ServiceProvider.GetRequiredService<AppSettingService>().GetScmMonitoringEnabledAsync(ct);
            // Die Backoff-Rücksetzung gilt für Ereignis- wie wiederholbare Backmerge-Checkpoints,
            // aber nicht für terminale Backmerge-Bewertungsentscheidungen.
            await ScmObservationCheckpointRetryReset.ResetAsync(
                scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>(), ct);
            if (!monitoringEnabled)
            {
                Message = "Die SCM-Ereignisüberwachung ist deaktiviert. Aktivierung unter Einstellungen → Automatisierung → Aufgaben ausführen.";
            }
            else
            {
                await scope.ServiceProvider.GetRequiredService<ScmEventMonitoringService>().RunOnceAsync(ct);
            }
            // Der Backmerge-Prüfzyklus ist unabhängig vom Ereignisüberwachungs-Schalter;
            // er prüft seinen eigenen Modus (Settings → Automatisierung → Prozessabläufe).
            await scope.ServiceProvider.GetRequiredService<ScmBackmergeMonitoringService>().RunOnceAsync(ct);
            // Der Aufbereitungs-Entdeckungszyklus ist ebenfalls unabhängig vom
            // Ereignisüberwachungs-Schalter; er prüft seinen eigenen Schalter
            // (Settings → Automatisierung → Issue-Aufbereitung).
            await scope.ServiceProvider.GetRequiredService<ScmIssuePreparationMonitoringService>().RunOnceAsync(ct);
        });
        OpenEventCommand = Command(OpenAsync, () => SelectedEvent is { IsFinal: false, IsBlocked: false, AttemptId: null });
        // Eine nach „Verarbeitet" permanent gescheiterte Outbox-Aktion (z. B. Screenshot-Nachweis)
        // darf bewusst erneut geprüft werden — andere Endzustände bleiben ohne Retry.
        RetryCommand = Command(ct => WithEventAsync((service, item) => service.RetryAsync(item.Id, ct), ct),
            () => SelectedEvent is { IsFinal: false } or { CanRetryProcessed: true });
        CheckStatusCommand = Command(ct => WithEventAsync((service, item) => service.DispatchAsync(item.Id, ct: ct), ct), () => SelectedEvent is { IsFinal: false, AttemptId: not null });
        CancelCommand = Command(CancelAsync, () => SelectedEvent is { IsFinal: false });
        ConfirmReadyCommand = Command(ct => WithEventAsync((service, item) => service.ConfirmReadyAsync(item.Id, item.CliRunId!, ct), ct),
            () => SelectedEvent is { CanConfirmReady: true });
        ResendCommand = Command(ResendAsync, () => SelectedEvent is { CanResend: true, IsBlocked: false });
        ForceCommand = Command(ForceAsync, () => SelectedEvent is { CanForce: true });
        NavigateToTaskCommand = new RelayCommand(() => { if (SelectedEvent is { } item) NavigateToTaskAction?.Invoke(item.TaskId); }, () => SelectedEvent is not null && !IsBusy);
        NavigateToSettingsCommand = new RelayCommand(() => NavigateToSettingsAction?.Invoke(), () => !IsBusy);
        BackCommand = new RelayCommand(() => BackAction?.Invoke(), () => !IsBusy);
        _notifier.Changed += OnChanged;
    }

    /// <summary>Wird vom Hauptfenster auf dessen Aufgabennavigation gesetzt.</summary>
    public Action<Guid>? NavigateToTaskAction { get; set; }
    /// <summary>Öffnet die regulären CLI--Einstellungen.</summary>
    public Action? NavigateToSettingsAction { get; set; }
    /// <summary>Führt zum Dashboard zurück.</summary>
    public Action? BackAction { get; set; }
    /// <summary>Gefilterte, dauerhafte Ereignisse.</summary>
    public ObservableCollection<ScmEventQueueItem> Events { get; } = new();
    /// <summary>Verfügbare Anzeigefilter.</summary>
    public IReadOnlyList<string> Filter { get; } = [ScmIncomingEventStatus.Wartend, ScmIncomingEventStatus.Verarbeitet, ScmIncomingEventStatus.Abgebrochen, "Alle"];
    /// <summary>Reiner Anzeigefilter; löst keine Ereignisverarbeitung aus.</summary>
    public string SelectedFilter
    {
        get => _selectedFilter;
        set
        {
            if (!SetProperty(ref _selectedFilter, value)) return;
            Events.Clear();
            SelectedEvent = null;
            _hasLoaded = false;
            OnPropertyChanged(nameof(IsEmpty));
            RefreshInBackground();
        }
    }
    /// <summary>Aktueller Detaildatensatz. Das Selektieren alleine startet keine CLI.</summary>
    public ScmEventQueueItem? SelectedEvent
    {
        get => _selectedEvent;
        set { if (SetProperty(ref _selectedEvent, value)) { OnPropertyChanged(nameof(HasSelection)); CommandManager.InvalidateRequerySuggested(); } }
    }
    /// <summary>Ein Detail ist ausgewählt.</summary>
    public bool HasSelection => SelectedEvent is not null;
    /// <summary>Es gibt im aktuellen Filter keine Ereignisse.</summary>
    public bool IsEmpty => _hasLoaded && !IsLoading && LoadError is null && Events.Count == 0;
    /// <summary>Ladephase wird vom erfolgreich leeren Ergebnis unterschieden.</summary>
    public bool IsLoading { get => _isLoading; private set { SetProperty(ref _isLoading, value); OnPropertyChanged(nameof(IsEmpty)); } }
    /// <summary>Ladefehler mit Wiederholungsmöglichkeit, auch bei Hintergrundaktualisierungen.</summary>
    public string? LoadError { get => _loadError; private set { SetProperty(ref _loadError, value); OnPropertyChanged(nameof(IsEmpty)); } }
    /// <summary>Sichtbare Auswirkung angehaltener Quellen außerhalb der technischen Details.</summary>
    public string? MonitoringNotice { get => _monitoringNotice; private set => SetProperty(ref _monitoringNotice, value); }
    /// <summary>Text des zum Filter passenden Leerzustands.</summary>
    public string EmptyText => SelectedFilter switch
    {
        ScmIncomingEventStatus.Wartend => "Keine wartenden SCM-Ereignisse",
        ScmIncomingEventStatus.Abgebrochen => "Keine abgebrochenen SCM-Ereignisse",
        _ => "Keine SCM-Ereignisse in diesem Filter"
    };
    /// <summary>Operation/Dialog sperrt weitere verändernde Commands.</summary>
    public bool IsBusy { get => _isBusy; private set { SetProperty(ref _isBusy, value); CommandManager.InvalidateRequerySuggested(); } }
    /// <summary>Verständliche Rückmeldung der letzten Benutzeraktion.</summary>
    public string? Message { get => _message; private set => SetProperty(ref _message, value); }
    /// <summary>Fehler aus Quellen und einzelnen Empfangs-/Antwortaktionen.</summary>
    public string? Diagnostics { get => _diagnostics; private set => SetProperty(ref _diagnostics, value); }
    /// <summary>Lädt den aktuellen Bestand.</summary>
    public AsyncRelayCommand RefreshCommand { get; }
    /// <summary>Prüft Quellen auch ohne Queue-Eintrag erneut, beispielsweise nach einer Anmeldung.</summary>
    public AsyncRelayCommand RetrySourcesCommand { get; }
    /// <summary>Öffnet die CLI-Auswahl bzw. bestätigt eine bestehende Sitzung.</summary>
    public AsyncRelayCommand OpenEventCommand { get; }
    /// <summary>Prüft gezielt Fehler und Berechtigungen erneut.</summary>
    public AsyncRelayCommand RetryCommand { get; }
    /// <summary>Gleicht den aktuellen Attempt ab, ohne ihn erneut zu senden.</summary>
    public AsyncRelayCommand CheckStatusCommand { get; }
    /// <summary>Bestätigt ausschließlich den tatsächlich angezeigten Run.</summary>
    public AsyncRelayCommand ConfirmReadyCommand { get; }
    /// <summary>Erlaubt einen bewussten Neuversand nach Warnung.</summary>
    public AsyncRelayCommand ResendCommand { get; }
    /// <summary>Erzwingt die einmalige Zustellung des selektierten Ereignisses nach Bestätigung.</summary>
    public AsyncRelayCommand ForceCommand { get; }
    /// <summary>Bricht ein nicht abgeschlossenes Ereignis nach Bestätigung endgültig ab.</summary>
    public AsyncRelayCommand CancelCommand { get; }
    /// <summary>Navigation zur zugehörigen Aufgabe.</summary>
    public ICommand NavigateToTaskCommand { get; }
    /// <summary>Navigation zu den Einstellungen.</summary>
    public ICommand NavigateToSettingsCommand { get; }
    /// <summary>Zurück zum Dashboard.</summary>
    public ICommand BackCommand { get; }

    /// <summary>Liest Queue und Diagnosen in einem eigenen Scope und aktualisiert über den UI-Dispatcher.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
        ct = cancellation.Token;
        await _refresh.WaitAsync(ct);
        try
        {
            _dispatch(() => IsLoading = true);
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
            var filter = SelectedFilter;
            var query = db.ScmIncomingEvents.AsNoTracking();
            if (filter == ScmIncomingEventStatus.Wartend) query = query.Where(x => x.Status != ScmIncomingEventStatus.Verarbeitet && x.Status != ScmIncomingEventStatus.Abgebrochen);
            if (filter == ScmIncomingEventStatus.Verarbeitet) query = query.Where(x => x.Status == ScmIncomingEventStatus.Verarbeitet);
            if (filter == ScmIncomingEventStatus.Abgebrochen) query = query.Where(x => x.Status == ScmIncomingEventStatus.Abgebrochen);
            var records = await query.OrderBy(x => x.Sequence).ToListAsync(ct);
            var taskIds = records.Select(x => x.WorkItemId).Distinct().ToArray();
            var tasks = await db.WorkItems.AsNoTracking().Where(x => taskIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            // Nicht abgeschlossene Outbox-Aktionen markieren, damit „Erneut prüfen" auch an
            // einem „Verarbeitet"-Ereignis mit gescheiterter Folgeaktion angeboten werden kann.
            var eventIds = records.Select(x => x.Id).ToArray();
            var openActionEvents = (await db.ScmOutgoingActions.AsNoTracking()
                .Where(x => x.Status != "Succeeded" && eventIds.Contains(x.EventId))
                .Select(x => x.EventId).Distinct().ToListAsync(ct)).ToHashSet();
            var entries = records.Select(item => ScmEventQueueItem.From(item, tasks.GetValueOrDefault(item.WorkItemId),
                openActionEvents.Contains(item.Id))).ToList();
            // "Keine Aufgabe zugeordnet" ist der erwartete Normalzustand enumerierter Referenzen ohne lokale
            // Aufgabe und weder eine Unterbrechung noch ein Fehler — nur echte Beobachtungsfehler alarmieren.
            var sourceErrors = await db.ScmObservationCheckpoints.AsNoTracking()
                .Where(x => x.Diagnostic != null && x.Diagnostic != ScmEventStore.UnassignedDiagnostic).ToListAsync(ct);
            // Routine-Verwerfungsdiagnosen der Inbox bleiben sichtbar, gelten aber nicht als Unterbrechung.
            var alertErrors = sourceErrors.Where(x => !x.Diagnostic!.StartsWith(ScmEventStore.InboxDiscardDiagnosticPrefix, StringComparison.Ordinal)).ToList();
            var actionErrors = await db.ScmOutgoingActions.AsNoTracking().Where(x => x.Error != null)
                .Join(db.ScmIncomingEvents.AsNoTracking(), x => x.EventId, e => e.Id,
                    (x, e) => new { x.Purpose, x.Status, x.Error, x.NextAttemptUtc, Event = e })
                .ToListAsync(ct);
            var monitoringEnabled = await scope.ServiceProvider.GetRequiredService<AppSettingService>().GetScmMonitoringEnabledAsync(ct);
            // Die heilsame Schaltfläche unterscheidet sich: Quellen-Fehler löst ausschließlich
            // „Quellen erneut prüfen", eine gesperrte Outbox-Aktion (z. B. Screenshot-Nachweis)
            // nur das ereignisbezogene „Erneut prüfen" am betroffenen Ereignis.
            var diagnostic = string.Join(Environment.NewLine,
                sourceErrors.Select(x => $"Quelle {x.SourceKey}: {x.Diagnostic} ({NextCheck(x.NextAttemptUtc, "Quellen erneut prüfen erforderlich")})")
                    .Concat(actionErrors.Select(x => $"{ActionLabel(x.Purpose)} {ActionReference(x.Event)}: {x.Error} ({NextCheck(x.NextAttemptUtc, ActionRecoveryHint(x.Event.Status, x.Status))})")));
            _dispatch(() =>
            {
                if (_disposed || SelectedFilter != filter) return;
                var selectedId = SelectedEvent?.Id;
                // Preserve unchanged rows and UI selection while background polling reports progress.
                for (var index = 0; index < entries.Count; index++)
                {
                    if (index >= Events.Count) Events.Add(entries[index]);
                    else if (Events[index] != entries[index]) Events[index] = entries[index];
                }
                while (Events.Count > entries.Count) Events.RemoveAt(Events.Count - 1);
                SelectedEvent = Events.FirstOrDefault(x => x.Id == selectedId);
                _hasLoaded = true;
                LoadError = null;
                Diagnostics = diagnostic;
                MonitoringNotice = !monitoringEnabled
                    ? "Die SCM-Ereignisüberwachung ist deaktiviert; neue Anfragen werden nicht eingelesen oder automatisch zugestellt (Settings → Automatisierung → Aufgaben ausführen)."
                    : alertErrors.Count == 0 ? null
                    : "Die GitHub-Überwachung ist für betroffene Quellen unterbrochen; neue Anfragen können fehlen. "
                      + alertErrors[0].Diagnostic
                      + (alertErrors.Count > 1 ? $" ({alertErrors.Count} betroffene Quellen; Details unter Integrationshinweise.)" : string.Empty)
                      + " Nach der Korrektur: Quellen erneut prüfen.";
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(EmptyText));
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SCM-Ereignisübersicht konnte nicht geladen werden.");
            _dispatch(() => LoadError = "SCM-Ereignisse konnten nicht geladen werden. Bitte erneut laden."
                + (Events.Count > 0 ? " Angezeigt wird der vorherige Stand; neue Änderungen fehlen möglicherweise." : string.Empty));
        }
        finally
        {
            _dispatch(() => IsLoading = false);
            _refresh.Release();
        }
    }

    private AsyncRelayCommand Command(Func<CancellationToken, Task> action, Func<bool>? allowed = null)
        => new(async ct =>
        {
            if (IsBusy || _disposed || !(allowed?.Invoke() ?? true)) return;
            IsBusy = true;
            Message = null;
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            try { await action(cancellation.Token); }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Message = ex is InvalidOperationException or IOException or UnauthorizedAccessException
                    ? ex.Message : "Die Aktion konnte nicht abgeschlossen werden. Bitte erneut prüfen.";
                _logger.LogWarning(ex, "SCM-Queue-Aktion fehlgeschlagen.");
            }
            finally
            {
                IsBusy = false;
                if (!_disposed) await RefreshAsync(_lifetime.Token);
            }
        }, () => !IsBusy && !_disposed && (allowed?.Invoke() ?? true));

    private async Task OpenAsync(CancellationToken ct)
    {
        if (SelectedEvent is not { } selected) return;
        using var scope = _scopes.CreateScope();
        var selection = scope.ServiceProvider.GetRequiredService<PluginSelectionService>();
        await scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>().OpenFromQueueAsync(selected.Id,
            (task, session, token) => SelectPluginAsync(selection, task, session, token), ct);
    }

    private async Task ForceAsync(CancellationToken ct)
    {
        if (SelectedEvent is not { CanForce: true } selected) return;
        if (!_dialogs.ConfirmDialog(
                "Die Zustellung dieses einen Ereignisses wird einmalig erzwungen. Reihenfolge, Zeitfristen, Aufgabenpause und Ausführungslimits gelten für diesen Versuch nicht; Validierung und Schutzprüfungen bleiben wirksam."
                + (selected.Reason is { } reason ? "\nÜberstimmter Wartegrund: " + reason : string.Empty)
                + "\nJetzt verarbeiten?", "SCM-Ereignis jetzt verarbeiten")) return;
        using var scope = _scopes.CreateScope();
        var selection = scope.ServiceProvider.GetRequiredService<PluginSelectionService>();
        var selectionReached = false;
        var forced = false;
        await scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>().ForceFromQueueAsync(selected.Id,
            async (task, session, token) =>
            {
                selectionReached = true;
                var prefix = await SelectPluginAsync(selection, task, session, token);
                forced = prefix is not null;
                return prefix;
            }, ct);
        // Die ausdrückliche Anwenderwahl wurde abgebrochen: nichts wurde verändert, nichts zu melden.
        if (selectionReached && !forced) return;
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var current = await db.ScmIncomingEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == selected.Id, ct);
        // Ergebnisrückmeldung wie bei „Erneut prüfen": Der überstimmte Versuch benennt seinen
        // Ausgang, statt bei verbleibender Schutzprüfung schweigend in denselben Status zurückzukehren.
        // Lief die Auswahl gar nicht erst (das Ereignis wurde zwischen Anzeige und Klick
        // abgeschlossen oder strukturell unzustellbar), wird der geladene Ist-Stand gemeldet.
        if (current is not null)
            Message = forced
                ? current.Status is ScmIncomingEventStatus.Wartend
                    ? "Zustellung erzwungen, aber weiterhin wartend" + (current.Reason is { } waitReason ? ": " + waitReason : ".")
                    : "Verarbeitung erzwungen. Status: " + ScmEventQueueItem.DisplayStatus(current.Status) + "."
                : "Verarbeitung nicht erzwungen. Status: " + ScmEventQueueItem.DisplayStatus(current.Status)
                    + (current.Reason is { } outcomeReason ? " — " + outcomeReason : ".");
    }

    /// <summary>Gemeinsame CLI-Auswahl von „Öffnen" und „Jetzt verarbeiten": Eine lebende
    /// Sitzung wird bestätigt, sonst wählt der Anwender ein KI-Plugin (mit Projekt-Standard).</summary>
    private async Task<string?> SelectPluginAsync(PluginSelectionService selection, WorkItem task,
        IScmPromptSessionAdapter? session, CancellationToken ct)
    {
        if (session is not null)
        {
            var confirmed = false;
            _dispatch(() => confirmed = _dialogs.ConfirmDialog(
                $"An laufende CLI übergeben: {session.PluginPrefix}\nSitzung: {session.CliRunId:D}\nEine beschäftigte CLI wartet auf Eingabebereitschaft.", "SCM-Ereignis an laufende CLI übergeben"));
            return confirmed ? session.PluginPrefix : null;
        }
        var available = await selection.GetAvailableAiPluginPrefixesAsync(ct);
        if (available.Count == 0)
        {
            _dispatch(() => Message = "Keine aktivierte CLI verfügbar. Bitte in den Einstellungen eine CLI aktivieren.");
            return null;
        }
        // Absichtlich kein Single-Plugin-Kurzschluss: auch ein einziges Plugin erfordert die Auswahlbestätigung.
        var result = await _dialogs.ShowPluginSelectionDialogAsync(available, task.AiPluginPrefix, ct);
        if (result.SelectedPluginPrefix is null) return null;
        if (result.SaveAsProjectDefault)
            await selection.SaveProjectDefaultPluginPrefixAsync(task.ProjectId, PluginType.DevelopmentAutomation, result.SelectedPluginPrefix, ct);
        return result.SelectedPluginPrefix;
    }

    private async Task WithEventAsync(Func<ScmEventOrchestrator, ScmEventQueueItem, Task> action, CancellationToken ct)
    {
        if (SelectedEvent is not { } item) return;
        using var scope = _scopes.CreateScope();
        ct.ThrowIfCancellationRequested();
        await action(scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>(), item);
        var db = scope.ServiceProvider.GetRequiredService<SoftwareschmiedeDbContext>();
        var current = await db.ScmIncomingEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == item.Id, ct);
        if (current is not null)
        {
            // Ergebnisrückmeldung für Folgeaktionen (z. B. Screenshot-Nachweis), deren
            // Ausgang der Ereignisstatus „Verarbeitet" nicht abbildet.
            var openActions = await db.ScmOutgoingActions.AsNoTracking()
                .CountAsync(x => x.EventId == item.Id && x.Status != "Succeeded", ct);
            Message = (current.Status == item.Status
                ? "Prüfung abgeschlossen. Status unverändert: " + item.StatusText + "."
                : "Prüfung abgeschlossen. Der Status wurde aktualisiert.")
                + (openActions == 0 && item.HasOpenActions ? " Die offenen Folgeaktionen wurden abgeschlossen."
                    : openActions > 0 ? $" {(openActions == 1 ? "Eine Folgeaktion ist" : openActions + " Folgeaktionen sind")} weiterhin offen — Details unter „Integrationshinweise“."
                    : string.Empty);
        }
    }

    private async Task ResendAsync(CancellationToken ct)
    {
        if (SelectedEvent is not { CanResend: true, AttemptId: { } attempt } item) return;
        if (!_dialogs.ConfirmDialog("Der vorherige Versuch könnte bereits verarbeitet worden sein. Neu senden kann eine Doppelbearbeitung und doppelte Antworten verursachen. Trotzdem neu senden?", "Mögliche Doppelbearbeitung")) return;
        using var scope = _scopes.CreateScope();
        var resent = await scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>().ResendAsync(item.Id, attempt, ct);
        if (!resent)
            Message = "Der Neuversand wurde nicht ausgeführt — der Versuchszustand hat sich geändert. Bitte erneut prüfen.";
    }

    private async Task CancelAsync(CancellationToken ct)
    {
        if (SelectedEvent is not { IsFinal: false } item) return;
        var delivered = item.AttemptId is not null;
        if (!_dialogs.ConfirmDialog(
                "Das Ereignis wird endgültig abgebrochen: keine weiteren Zustell- oder Prüfversuche und keine weiteren GitHub-Antworten."
                + (delivered ? "\nEine eventuell laufende CLI-Verarbeitung wird dadurch nicht beendet." : string.Empty)
                + "\nEreignis abbrechen?", "SCM-Ereignis abbrechen")) return;
        using var scope = _scopes.CreateScope();
        Message = await scope.ServiceProvider.GetRequiredService<ScmEventOrchestrator>().CancelAsync(item.Id, ct)
            ? "Das Ereignis wurde abgebrochen."
            : "Das Ereignis ist bereits abgeschlossen und konnte nicht abgebrochen werden.";
    }

    private static string ActionLabel(string purpose) => purpose == "receipt" ? "Empfangsbestätigung" : purpose == "waiting" ? "Wartehinweis" : purpose == "attachments" ? "Screenshot-Nachweis" : purpose == "issuebody" ? "Issue-Beschreibung" : "KI-Antwort";
    /// <summary>Benennt das betroffene Ereignis knapp, damit es in der Liste gefunden wird.</summary>
    private static string ActionReference(ScmIncomingEvent item)
    {
        var reference = ScmEventStore.Observation(item).Reference;
        return $"({reference.Repository.Owner}/{reference.Repository.Name} {(reference.Kind == Domain.ValueObjects.ScmReferenceKind.Issue ? "Issue" : "Pull Request")} #{reference.Number})";
    }
    /// <summary>Formuliert die nächste Prüfung; ein Hard-Stop benennt die heilsame Schaltfläche.</summary>
    private static string NextCheck(long? next, string hardStop) => next == long.MaxValue ? hardStop
        : next is > 0 ? $"nächste Prüfung {DateTimeOffset.FromUnixTimeMilliseconds(next.Value).ToLocalTime():g}" : "Prüfung ausstehend";
    /// <summary>Der Hard-Stop-Hinweis muss zum Ereignis- und Aktionsstatus passen: „Erneut prüfen"
    /// ist nur an einem „Verarbeitet"-Ereignis mit offener Folgeaktion erreichbar — dafür muss das
    /// Ereignis im passenden Filter gefunden werden. Eine „Uncertain"-Aktion wird bewusst nur
    /// abgeglichen und niemals automatisch erneut gesendet. An „Abgebrochen" existiert keine
    /// Wiederholung.</summary>
    private static string ActionRecoveryHint(string eventStatus, string actionStatus) => actionStatus == "Uncertain"
        ? "Ausgang ungewiss; auf GitHub prüfen, ob die Aktion bereits angekommen ist — kein automatischer Neuversand"
        : eventStatus switch
        {
            ScmIncomingEventStatus.Abgebrochen => "keine Wiederholung verfügbar",
            ScmIncomingEventStatus.Verarbeitet => "Ereignis im Filter „Verarbeitet“ oder „Alle“ öffnen und dort „Erneut prüfen“ wählen",
            _ => "beim Ereignis „Erneut prüfen“ wählen",
        };
    private void OnChanged() => _dispatch(RefreshInBackground);
    private void RefreshInBackground() { if (!_disposed) RefreshAsync(_lifetime.Token).SafeFireAndForget(_logger, "ScmEventQueue.Refresh"); }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifier.Changed -= OnChanged;
        _lifetime.Cancel();
    }
}

/// <summary>Unveränderlicher Anzeigesnapshot; Identitäten für Bestätigungen werden nie nachträglich ausgetauscht.</summary>
public sealed record ScmEventQueueItem(Guid Id, Guid TaskId, string TaskTitle, string Repository, string Reference,
    string Kind, string Received, string Status, string StatusText, string Body, string Origin, string? Reason,
    string? CliRunId, Guid? AttemptId, bool IsBlocked, bool HasOpenActions, bool CanForce)
{
    /// <summary>Der aktuelle Attempt ist abgeschlossen.</summary>
    public bool IsProcessed => Status == ScmIncomingEventStatus.Verarbeitet;
    /// <summary>Verarbeitet und Abgebrochen sind die abschließenden Endstatus ohne weitere Verarbeitung.</summary>
    public bool IsFinal => IsFinalStatus(Status);
    /// <summary>Einzige Definition der Endstatus-Menge für Anzeige und Freigabeberechnung.</summary>
    private static bool IsFinalStatus(string status) => status is ScmIncomingEventStatus.Verarbeitet or ScmIncomingEventStatus.Abgebrochen;
    /// <summary>Einzige Definition des lesbaren Status-Anzeigetexts für Listenspalte und Aktionsrückmeldungen.</summary>
    public static string DisplayStatus(string status) => status switch
    {
        ScmIncomingEventStatus.ZustellungVorbereitet => "Zustellung vorbereitet",
        ScmIncomingEventStatus.InBearbeitung => "In Bearbeitung",
        ScmIncomingEventStatus.ZustellungUngewiss => "Zustellung ungewiss",
        ScmIncomingEventStatus.VerarbeitungUngeklärt => "Verarbeitung ungeklärt",
        _ => status
    };
    /// <summary>Semantische Tonlage des Status für die farbliche Kennzeichnung in Liste und Detail:
    /// <c>success</c> final verarbeitet, <c>active</c> in aktiver Zustellung/Bearbeitung,
    /// <c>attention</c> ungewiss/ungeklärt (manuelle Klärung), <c>neutral</c> wartend/aufgenommen/abgebrochen.
    /// Abgeleitet ausschließlich aus dem verbindlichen Statuswert — Anzeige und Farbe können nie auseinanderlaufen.</summary>
    public string StatusTone => Status switch
    {
        ScmIncomingEventStatus.Verarbeitet => "success",
        ScmIncomingEventStatus.InBearbeitung or ScmIncomingEventStatus.Zugestellt or ScmIncomingEventStatus.ZustellungVorbereitet => "active",
        ScmIncomingEventStatus.ZustellungUngewiss or ScmIncomingEventStatus.VerarbeitungUngeklärt => "attention",
        _ => "neutral",
    };

    /// <summary>Mindestens eine Outbox-Aktion (z. B. Screenshot-Nachweis oder Wartehinweis) ist noch
    /// nicht abgeschlossen; erst dann darf ein „Verarbeitet"-Ereignis bewusst erneut geprüft werden.</summary>
    public bool CanRetryProcessed => IsProcessed && HasOpenActions;
    /// <summary>Nur nicht abgeschlossene Ereignisse können vom Anwender endgültig abgebrochen werden.</summary>
    public bool CanCancel => !IsFinal;
    /// <summary>Unsicherheit benötigt eine ausdrückliche Warnungsbestätigung.</summary>
    public bool CanResend => AttemptId is not null && Status is ScmIncomingEventStatus.ZustellungUngewiss or ScmIncomingEventStatus.VerarbeitungUngeklärt;
    /// <summary>Nur ein als bestätigbar markierter, noch nicht zugestellter Wartegrund bietet die Bestätigung an.</summary>
    public bool CanConfirmReady => !IsBlocked && AttemptId is null && CliRunId is not null && ScmCliWaitReason.IsConfirmable(Reason);
    /// <summary>Erstellt die menschenlesbare Projektion aus dauerhaften Daten.</summary>
    public static ScmEventQueueItem From(ScmIncomingEvent item, WorkItem? task, bool hasOpenActions)
    {
        var observation = ScmEventStore.Observation(item);
        var blocked = task is null || task.Status is WorkItemStatus.Completed or WorkItemStatus.Archived || task.PausedUntilUtc > DateTimeOffset.UtcNow;
        var reason = task is null ? "Zugehörige Aufgabe wurde entfernt." : task.Status is WorkItemStatus.Completed or WorkItemStatus.Archived
            ? "Aufgabe beendet/archiviert; Start gesperrt." : task.PausedUntilUtc > DateTimeOffset.UtcNow ? "Aufgabe pausiert; Start gesperrt." : item.Reason;
        return new(item.Id, item.WorkItemId, task?.Title ?? "Entfernte Aufgabe",
            $"{observation.Reference.Repository.Owner}/{observation.Reference.Repository.Name}",
            $"{(observation.Reference.Kind == Domain.ValueObjects.ScmReferenceKind.Issue ? "Issue" : "Pull Request")} #{observation.Reference.Number}",
            item.Purpose == ScmIssuePreparationService.Purpose ? "Issue-Aufbereitung"
                : observation.ContentKind switch { Domain.ValueObjects.ScmContentKind.Description => "Beschreibung", Domain.ValueObjects.ScmContentKind.ReviewComment => "Review-Kommentar", Domain.ValueObjects.ScmContentKind.PullRequestReview => "Review", _ => "Kommentar" },
            DateTimeOffset.FromUnixTimeMilliseconds(item.ReceivedUtc).ToLocalTime().ToString("g"), item.Status,
            DisplayStatus(item.Status),
            observation.Body, observation.Url, reason, item.CliRunId, item.DeliveryAttemptId, blocked, hasOpenActions,
            !IsFinalStatus(item.Status)
                && item.DeliveryAttemptId is null
                && !(task is null || task.GitRepositoryId is null
                    || task.Status is WorkItemStatus.Completed or WorkItemStatus.Archived));
    }
}
