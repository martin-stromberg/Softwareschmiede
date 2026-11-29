using Microsoft.Extensions.Logging;
using Softwareschmiede.App.ViewModels;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.App.Services;

/// <summary>
/// Ansichtsgebundener Halter des Zugeklappt-Zustands der Aufgabenlisten-Gruppen —
/// nach dem Muster von <see cref="WorkItemListModeBinding"/>: hält den aktuellen
/// <see cref="WorkItemGroupCollapseState"/>, persistiert Anwender-Änderungen über den
/// <see cref="WorkItemGroupCollapseService"/> und stellt den gespeicherten Zustand beim
/// Start wieder her, ohne ihn zurückzuschreiben. Wird von <see cref="MainWindowViewModel"/>
/// (Seitenleiste) und <see cref="DashboardViewModel"/> (Dashboard) je einmal gehalten und
/// dem <c>ActiveTasksListControl</c> über die <c>GroupCollapseState</c>-Dependency-Property
/// übergeben, damit der Zustand die instabilen <c>CollectionViewGroup</c>-/<c>GroupItem</c>-
/// Instanzen überlebt.
/// </summary>
public sealed class WorkItemGroupCollapseBinding
{
    private readonly Func<CancellationToken, Task<WorkItemGroupCollapseState>>? _loadStateAsync;
    private readonly Func<WorkItemGroupCollapseState, CancellationToken, Task>? _saveStateAsync;
    private readonly ILogger _logger;
    private readonly string _logContext;
    private readonly Action<Action> _dispatch;

    private WorkItemGroupCollapseState _state = new();
    private bool _changed;

    /// <inheritdoc cref="WorkItemGroupCollapseBinding"/>
    /// <param name="loadStateAsync">
    /// Delegat zum Laden des gespeicherten Zustands (z. B. <c>WorkItemGroupCollapseService.LoadMenuStateAsync</c>);
    /// <c>null</c> deaktiviert die Wiederherstellung.
    /// </param>
    /// <param name="saveStateAsync">
    /// Delegat zum Speichern des Zustands (z. B. <c>WorkItemGroupCollapseService.SaveMenuStateAsync</c>);
    /// <c>null</c> deaktiviert die Persistenz (reiner In-memory-Betrieb für Tests/Debug).
    /// </param>
    /// <param name="logger">Logger für die Fire-and-Forget-Kontexte.</param>
    /// <param name="logContext">Kontextpräfix für die Fire-and-Forget-Protokollierung (z. B. "Aufgabengruppen-Zustand").</param>
    /// <param name="dispatch">
    /// Optionaler Dispatcher für die Wiederherstellung (z. B. UI-Thread des Hauptfensters);
    /// <c>null</c> führt die Wiederherstellung direkt auf dem Fortsetzungskontext aus.
    /// </param>
    public WorkItemGroupCollapseBinding(
        Func<CancellationToken, Task<WorkItemGroupCollapseState>>? loadStateAsync,
        Func<WorkItemGroupCollapseState, CancellationToken, Task>? saveStateAsync,
        ILogger logger,
        string logContext,
        Action<Action>? dispatch = null)
    {
        _loadStateAsync = loadStateAsync;
        _saveStateAsync = saveStateAsync;
        _logger = logger;
        _logContext = logContext;
        _dispatch = dispatch ?? (a => a());
    }

    /// <summary>Erstellt die Bindung für die Seitenleisten-Aufgabenliste (Menü-Schlüssel).</summary>
    /// <param name="collapseService">Der Persistenzdienst; <c>null</c> deaktiviert Laden und Speichern.</param>
    /// <param name="logger">Logger für die Fire-and-Forget-Kontexte.</param>
    /// <param name="dispatch">Optionaler Dispatcher für die Wiederherstellung (z. B. UI-Thread).</param>
    /// <returns>Die konfigurierte Bindung.</returns>
    public static WorkItemGroupCollapseBinding ForMenu(
        WorkItemGroupCollapseService? collapseService,
        ILogger logger,
        Action<Action>? dispatch = null)
    {
        Func<CancellationToken, Task<WorkItemGroupCollapseState>>? load =
            collapseService is null ? null : collapseService.LoadMenuStateAsync;
        Func<WorkItemGroupCollapseState, CancellationToken, Task>? save =
            collapseService is null ? null : collapseService.SaveMenuStateAsync;
        return new WorkItemGroupCollapseBinding(load, save, logger, "Aufgabengruppen-Zustand", dispatch);
    }

    /// <summary>Erstellt die Bindung für die Dashboard-Aufgabenliste (Dashboard-Schlüssel).</summary>
    /// <param name="collapseService">Der Persistenzdienst; <c>null</c> deaktiviert Laden und Speichern.</param>
    /// <param name="logger">Logger für die Fire-and-Forget-Kontexte.</param>
    /// <returns>Die konfigurierte Bindung.</returns>
    public static WorkItemGroupCollapseBinding ForDashboard(
        WorkItemGroupCollapseService? collapseService,
        ILogger logger)
    {
        Func<CancellationToken, Task<WorkItemGroupCollapseState>>? load =
            collapseService is null ? null : collapseService.LoadDashboardStateAsync;
        Func<WorkItemGroupCollapseState, CancellationToken, Task>? save =
            collapseService is null ? null : collapseService.SaveDashboardStateAsync;
        return new WorkItemGroupCollapseBinding(load, save, logger, "Dashboard-Aufgabengruppen-Zustand");
    }

    /// <summary>
    /// Wird nach jeder effektiven Zustandsänderung und nach der Wiederherstellung ausgelöst,
    /// damit das <c>ActiveTasksListControl</c> den Zustand auf die realisierten
    /// Gruppen-<c>Expander</c> erneut anwenden kann.
    /// </summary>
    public event Action? Changed;

    /// <summary>Gibt an, ob die Gruppe <paramref name="key"/> im Modus <paramref name="mode"/> zugeklappt ist (Default: aufgeklappt).</summary>
    /// <param name="mode">Der Gruppierungsmodus.</param>
    /// <param name="key">Der stabile Gruppenschlüssel.</param>
    /// <returns><see langword="true"/>, wenn die Gruppe zugeklappt ist.</returns>
    public bool IsCollapsed(WorkItemListMode mode, string key)
        => _state.IsCollapsed(mode, key);

    /// <summary>
    /// Setzt den Zugeklappt-Zustand einer Gruppe. Nur eine effektive Änderung löst
    /// <see cref="Changed"/> aus und persistiert den Gesamtzustand per Fire-and-Forget —
    /// ein so geänderter Zustand wird von einer noch laufenden Wiederherstellung nicht
    /// mehr überschrieben.
    /// </summary>
    /// <param name="mode">Der Gruppierungsmodus.</param>
    /// <param name="key">Der stabile Gruppenschlüssel.</param>
    /// <param name="collapsed"><see langword="true"/> für zugeklappt, <see langword="false"/> für aufgeklappt.</param>
    public void SetCollapsed(WorkItemListMode mode, string key, bool collapsed)
    {
        if (!_state.SetCollapsed(mode, key, collapsed))
            return;

        _changed = true;
        Changed?.Invoke();
        if (_saveStateAsync is not null)
        {
            _saveStateAsync(_state, CancellationToken.None)
                .SafeFireAndForget(_logger, $"{_logContext} speichern");
        }
    }

    /// <summary>
    /// Lädt den persistierten Zustand und wendet ihn an, ohne ihn zurückzuschreiben.
    /// Ein zwischenzeitlich gesetzter Zustand (Race-Guard <see cref="_changed"/>, geprüft vor
    /// und nach dem <c>await</c>) wird nicht überschrieben.
    /// </summary>
    /// <param name="ct">Token zum Abbrechen der Operation.</param>
    public async Task LoadSavedStateAsync(CancellationToken ct = default)
    {
        if (_loadStateAsync is null || _changed)
            return;

        var state = await _loadStateAsync(ct);
        _dispatch(() =>
        {
            if (_changed)
                return;

            // Wiederherstellung ohne Write-Back: nur Zustand + Benachrichtigung,
            // damit der Start keinen Persistenz-Schreibzugriff auslöst.
            _state = state;
            Changed?.Invoke();
        });
    }
}
