using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.App.Extensions;
using Softwareschmiede.App.Services;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Application.Services.Updates;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.App.ViewModels;

/// <summary>ViewModel für das Hauptfenster: Navigation und Dark-Mode-Toggle.</summary>
public sealed class MainWindowViewModel : ViewModelBase, IDisposable
{
    private const int UpdateIntervalSeconds = 5;
    private const string ActiveWorkItemsRefreshContext = "MainWindowViewModel.RefreshActiveWorkItemsAsync";
    private const string VersionUnknownText = "Version unbekannt";

    private readonly DarkModeService _darkModeService;
    private readonly IServiceProvider _serviceProvider;
    private readonly IActiveWorkItemsService _workItemService;
    private readonly TodoService _todoService;
    private readonly ScmEventStore _scmEventStore;
    private readonly PromptScheduleDispatchService _promptScheduleDispatchService;
    private readonly ILogger<MainWindowViewModel> _logger;
    private readonly IRunningAutomationStatusSource _runningStatusSource;
    private readonly MainWindowUpdateFlow _updateFlow;
    private readonly IDialogService? _dialogService;
    private readonly IApplicationVersionProvider? _versionProvider;
    private readonly IPluginManager? _pluginManager;
    private readonly WorkItemRunDataChangedNotifier? _runDataChangedNotifier;
    private readonly WorkItemListModeBinding _modeBinding;
    private readonly WorkItemGroupCollapseBinding _groupCollapseBinding;
    private readonly Action<Action> _dispatcherInvoke;
    private readonly DispatcherTimer _updateTimer;
    private readonly MainWindowAutoShutdownFlow _autoShutdownFlow;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    private ViewModelBase? _currentView;
    private bool _isNavigationExpanded = true;
    private string _title = "Softwareschmiede";
    private string? _currentVersion;
    private bool _disposed;
    private readonly ScmEventChangeNotifier? _scmNotifier;
    private int _scmWaitingCount;
    private ScmEventQueueViewModel? _scmQueue;
    private int _runningAutomationsCount;

    /// <summary>Gibt den Fenstertitel zurück.</summary>
    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    /// <summary>Das aktuell angezeigte ViewModel (Navigationsinhalt).</summary>
    public ViewModelBase? CurrentView
    {
        get => _currentView;
        private set => SetProperty(ref _currentView, value, () =>
        {
            OnPropertyChanged(nameof(IsDashboardVisible));
            RefreshActiveWorkItemsInBackground();
        });
    }

    /// <summary>Gibt an, ob die Navigation aufgeklappt ist.</summary>
    public bool IsNavigationExpanded
    {
        get => _isNavigationExpanded;
        set => SetProperty(ref _isNavigationExpanded, value);
    }

    /// <summary>Gibt an, ob ein neueres Programmupdate verfügbar ist.</summary>
    public bool UpdateAvailable => _updateFlow.UpdateAvailable;

    /// <summary>Informationen zum aktuell verfügbaren Update.</summary>
    public UpdateInfo? AvailableUpdate => _updateFlow.AvailableUpdate;

    /// <summary>Gibt an, ob gerade eine Update-Prüfung läuft.</summary>
    public bool UpdateCheckRunning => _updateFlow.UpdateCheckRunning;

    /// <summary>Gibt an, ob gerade ein Update heruntergeladen oder vorbereitet wird.</summary>
    public bool UpdateBeingPrepared => _updateFlow.UpdateBeingPrepared;

    /// <summary>Optionaler Hinweis zur letzten Update-Prüfung.</summary>
    public string? UpdateNotice => _updateFlow.UpdateNotice;

    /// <summary>Tooltip der Prüfen-Schaltfläche (begründet eine Deaktivierung im Modus „Aus").</summary>
    public string UpdateCheckTooltip => _updateFlow.UpdateCheckTooltip;

    /// <summary>Die aktuell installierte Programmversion als Anzeigetext.</summary>
    public string? CurrentVersion
    {
        get => _currentVersion;
        private set => SetProperty(ref _currentVersion, value);
    }

    /// <summary>Aktuell aktive Aufgaben (Status Gestartet oder Wartend) für die Seitenleisten-Anzeige.</summary>
    public ObservableCollection<ActiveWorkItemPanelItem> ActiveWorkItemsList { get; } = new();

    /// <summary>
    /// Anzeigemodus der Seitenleisten-Aufgabenliste (flach nach Datum oder gruppiert nach Repository/KI).
    /// Änderungen werden über den <see cref="WorkItemListModeService"/> persistiert.
    /// </summary>
    public WorkItemListMode WorkItemListMode
    {
        get => _modeBinding.Value;
        set => _modeBinding.Value = value;
    }

    /// <summary>
    /// Zugeklappt-Zustand der Seitenleisten-Aufgabenlisten-Gruppen — Bindungsquelle der
    /// <c>GroupCollapseState</c>-Dependency-Property des <c>ActiveTasksListControl</c>.
    /// Änderungen werden über den <see cref="WorkItemGroupCollapseService"/> persistiert.
    /// </summary>
    public WorkItemGroupCollapseBinding WorkItemGroupCollapse => _groupCollapseBinding;

    /// <summary>Gibt an, ob aktuell das Dashboard angezeigt wird.</summary>
    public bool IsDashboardVisible => CurrentView is DashboardViewModel;

    /// <summary>
    /// Anzahl der fachlich laufenden Automatisierungen in der Seitenleiste — nur der
    /// klassifizierte Zustand <see cref="AiExecutionState.Running"/> zählt.
    /// </summary>
    public int RunningAutomationsCount
    {
        get => _runningAutomationsCount;
        private set
        {
            if (SetProperty(ref _runningAutomationsCount, value))
            {
                OnPropertyChanged(nameof(AutoShutdownUiVisible));
            }
        }
    }

    /// <summary>
    /// Schalter „Nach Leerlauf PC herunterfahren" (nur Session-Aktivierung, wird nicht persistiert).
    /// </summary>
    public bool AutoShutdownEnabled
    {
        get => _autoShutdownFlow.AutoShutdownEnabled;
        set => _autoShutdownFlow.AutoShutdownEnabled = value;
    }

    /// <summary>Schalter „Herunterfahren erzwingen" (persistiert).</summary>
    public bool ForceAutoShutdown
    {
        get => _autoShutdownFlow.ForceAutoShutdown;
        set => _autoShutdownFlow.ForceAutoShutdown = value;
    }

    /// <summary>
    /// Toleranzzeit des Auto-Shutdown-Countdowns in Minuten als Texteingabe (persistiert,
    /// gültig: ganzzahlig 0–<see cref="AppSettingService.AutoShutdownMaxToleranceMinutes"/>).
    /// </summary>
    public string AutoShutdownToleranceMinutes
    {
        get => _autoShutdownFlow.AutoShutdownToleranceMinutes;
        set => _autoShutdownFlow.AutoShutdownToleranceMinutes = value;
    }

    /// <summary>Validierungsfehler der Toleranz-Eingabe; <c>null</c> bei gültigem Wert.</summary>
    public string? AutoShutdownToleranceError => _autoShutdownFlow.AutoShutdownToleranceError;

    /// <summary>Angezeigter Countdown-Text („Herunterfahren in 5 Min. 0 Sek."); <c>null</c>, wenn kein Countdown armiert ist.</summary>
    public string? AutoShutdownCountdownText => _autoShutdownFlow.AutoShutdownCountdownText;

    /// <summary>
    /// Sichtbarkeit des Auto-Shutdown-Blocks in der Seitenleisten-Fußzeile:
    /// bei fachlich laufenden Automatisierungen, aktiviertem Schalter oder armiertem Countdown.
    /// </summary>
    public bool AutoShutdownUiVisible =>
        _runningAutomationsCount > 0
        || _autoShutdownFlow.AutoShutdownEnabled
        || _autoShutdownFlow.AutoShutdownCountdownActive;

    /// <summary>Sichtbarkeit der Auto-Shutdown-Optionen (Toleranz, Erzwingen) — nur bei aktiviertem Schalter.</summary>
    public bool AutoShutdownOptionsVisible => _autoShutdownFlow.AutoShutdownOptionsVisible;

    /// <summary>Ob aktuell ein Auto-Shutdown-Countdown armiert ist.</summary>
    public bool AutoShutdownCountdownActive => _autoShutdownFlow.AutoShutdownCountdownActive;

    /// <summary>Navigiert zum Dashboard.</summary>
    public ICommand NavigateToDashboardCommand { get; }

    /// <summary>Navigiert zur Projektliste.</summary>
    public ICommand NavigateToProjectListCommand { get; }

    /// <summary>Navigiert zu den Einstellungen.</summary>
    public ICommand NavigateToSettingsCommand { get; }

    /// <summary>Navigiert zur dauerhaften SCM-Ereignisübersicht.</summary>
    public ICommand NavigateToScmEventQueueCommand { get; }

    /// <summary>Navigationstext einschließlich noch nicht abgeschlossener Ereignisse.</summary>
    public string ScmEventQueueLabel => $"SCM-Ereignisse ({_scmWaitingCount})";

    /// <summary>Schaltet den Dark-Mode um.</summary>
    public ICommand ToggleDarkModeCommand { get; }

    /// <summary>Klappt die Navigation ein oder aus.</summary>
    public ICommand ToggleNavigationCommand { get; }

    /// <summary>Navigiert zur Aufgabendetailansicht einer aktiven Aufgabe.</summary>
    public ICommand NavigateToWorkItemCommand { get; }

    /// <summary>Startet den geführten Update-Ablauf.</summary>
    public ICommand StartUpdateCommand { get; }

    /// <summary>Prüft manuell erneut auf Programmupdates.</summary>
    public ICommand CheckUpdateCommand { get; }

    /// <inheritdoc cref="MainWindowViewModel"/>
    public MainWindowViewModel(
        DarkModeService darkModeService,
        IServiceProvider serviceProvider,
        IActiveWorkItemsService workItemService,
        TodoService todoService,
        ScmEventStore scmEventStore,
        PromptScheduleDispatchService promptScheduleDispatchService,
        ILogger<MainWindowViewModel> logger,
        IRunningAutomationStatusSource runningStatusSource,
        MainWindowOptionalServices? optionalServices = null)
    {
        _darkModeService = darkModeService;
        _serviceProvider = serviceProvider;
        _workItemService = workItemService;
        _todoService = todoService;
        _scmEventStore = scmEventStore;
        _promptScheduleDispatchService = promptScheduleDispatchService;
        _logger = logger;
        _runningStatusSource = runningStatusSource;
        _dialogService = optionalServices?.DialogService;
        _versionProvider = optionalServices?.VersionProvider;
        _runDataChangedNotifier = optionalServices?.RunDataChangedNotifier;
        _pluginManager = serviceProvider.GetService<IPluginManager>();
        _scmNotifier = serviceProvider.GetService<ScmEventChangeNotifier>();
        _dispatcherInvoke = DispatcherInvokeFactory.Create(optionalServices?.DispatcherInvoke);
        _autoShutdownFlow = new MainWindowAutoShutdownFlow(
            optionalServices?.AutoShutdownOrchestrator,
            optionalServices?.AutoShutdownSettingsService,
            optionalServices?.TimeProvider ?? TimeProvider.System,
            logger,
            _dispatcherInvoke);
        _autoShutdownFlow.PropertyChanged += (_, e) =>
        {
            OnPropertyChanged(e.PropertyName);
            // Die Blocksichtbarkeit hängt zusätzlich an Aktivierung und Countdown —
            // VM-seitig kommt die fachliche Lauf-Anzahl als dritter Faktor dazu.
            if (e.PropertyName is nameof(MainWindowAutoShutdownFlow.AutoShutdownEnabled)
                or nameof(MainWindowAutoShutdownFlow.AutoShutdownCountdownActive))
            {
                OnPropertyChanged(nameof(AutoShutdownUiVisible));
            }
        };
        _modeBinding = WorkItemListModeBinding.ForMenu(
            optionalServices?.WorkItemListModeService, logger, _dispatcherInvoke);
        _modeBinding.ValueChanged += () => OnPropertyChanged(nameof(WorkItemListMode));
        _groupCollapseBinding = WorkItemGroupCollapseBinding.ForMenu(
            optionalServices?.WorkItemGroupCollapseService, logger, _dispatcherInvoke);
        _updateFlow = new MainWindowUpdateFlow(
            serviceProvider, logger, optionalServices?.UpdateServices, optionalServices?.DialogService);
        _updateFlow.PropertyChanged += (_, e) => OnPropertyChanged(e.PropertyName);

        NavigateToDashboardCommand = new RelayCommand(NavigateToDashboard);
        NavigateToProjectListCommand = new RelayCommand(NavigateToProjectList);
        NavigateToSettingsCommand = new RelayCommand(NavigateToSettings);
        NavigateToScmEventQueueCommand = new RelayCommand(NavigateToScmEventQueue);
        ToggleDarkModeCommand = new AsyncRelayCommand(async ct =>
            await _darkModeService.SetModeAsync(_darkModeService.Current == "Dark" ? "Light" : "Dark", ct));
        ToggleNavigationCommand = new RelayCommand(() => IsNavigationExpanded = !IsNavigationExpanded);
        NavigateToWorkItemCommand = new RelayCommand<Guid>(NavigateToWorkItem);
        CheckUpdateCommand = new AsyncRelayCommand(_updateFlow.CheckAsync, _updateFlow.CheckCan);
        StartUpdateCommand = new AsyncRelayCommand(_updateFlow.StartAsync, _updateFlow.StartCan);

        _runningStatusSource.RunningCountChanged += OnRunningCountChanged;
        if (_scmNotifier is not null) _scmNotifier.Changed += OnScmChanged;
        if (_runDataChangedNotifier is not null)
        {
            _runDataChangedNotifier.RunDataChanged += OnRunDataChanged;
        }

        _updateTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(UpdateIntervalSeconds)
        };
        _updateTimer.Tick += OnUpdateTimerTick;
        _updateTimer.Start();

        NavigateToDashboard();
        VersionLoadInBackground();
        LoadSavedWorkItemsListModeAsync()
            .SafeFireAndForget(_logger, "Aufgabenlisten-Modus laden");
        LoadSavedWorkItemGroupCollapseAsync()
            .SafeFireAndForget(_logger, "Aufgabengruppen-Zustand laden");
        LoadAutoShutdownSettingsAsync()
            .SafeFireAndForget(_logger, "Auto-Shutdown--Einstellungen laden");
        OnScmChanged();
    }

    /// <summary>
    /// Lädt den persistierten Anzeigemodus der Seitenleisten-Aufgabenliste und wendet ihn an,
    /// ohne den Wert zurückzuschreiben. Wird im Konstruktor per <c>SafeFireAndForget</c> gestartet
    /// und ist für Tests direkt awaitbar. Ein zwischenzeitlich vom Anwender gewählter Modus wird
    /// nicht überschrieben (Race-Guard in <see cref="WorkItemListModeBinding"/>).
    /// </summary>
    /// <param name="ct">Token zum Abbrechen der Operation.</param>
    public Task LoadSavedWorkItemsListModeAsync(CancellationToken ct = default)
        => _modeBinding.LoadSavedValueAsync(ct);

    /// <summary>
    /// Lädt den persistierten Zugeklappt-Zustand der Seitenleisten-Aufgabenlisten-Gruppen
    /// und wendet ihn an, ohne ihn zurückzuschreiben. Wird im Konstruktor per
    /// <c>SafeFireAndForget</c> gestartet und ist für Tests direkt awaitbar. Ein
    /// zwischenzeitlich vom Anwender geänderter Zustand wird nicht überschrieben
    /// (Race-Guard in <see cref="WorkItemGroupCollapseBinding"/>).
    /// </summary>
    /// <param name="ct">Token zum Abbrechen der Operation.</param>
    public Task LoadSavedWorkItemGroupCollapseAsync(CancellationToken ct = default)
        => _groupCollapseBinding.LoadSavedStateAsync(ct);

    /// <summary>
    /// Lädt die persistierten Auto-Shutdown-Nebenwerte (Erzwingen, Toleranz) einmalig und
    /// schiebt sie ohne Write-Back in den Orchestrator — die Aktivierung selbst bleibt
    /// absichtlich ausgeschaltet (Session-Schalter). Wird im Konstruktor per
    /// <c>SafeFireAndForget</c> gestartet und ist für Tests direkt awaitbar. Ein
    /// zwischenzeitlich vom Anwender geänderter Wert wird nicht überschrieben.
    /// </summary>
    /// <param name="ct">Token zum Abbrechen der Operation.</param>
    public Task LoadAutoShutdownSettingsAsync(CancellationToken ct = default)
        => _autoShutdownFlow.LoadSettingsAsync(ct);

    private DashboardViewModel? _dashboardViewModel;

    private void NavigateToDashboard()
    {
        if (_dashboardViewModel is null)
        {
            _dashboardViewModel = _serviceProvider.GetRequiredService<DashboardViewModel>();
            _dashboardViewModel.Initialize(ActiveWorkItemsList, NavigateToWorkItem);
        }
        CurrentView = _dashboardViewModel;
        Title = "Softwareschmiede – Dashboard";
    }

    private ProjectListViewModel? _projectListViewModel;

    private void NavigateToProjectList()
    {
        if (_projectListViewModel is null)
        {
            _projectListViewModel = _serviceProvider.GetRequiredService<ProjectListViewModel>();
            _projectListViewModel.DetailTitleChangeAction = detailTitle =>
            {
                if (!ReferenceEquals(CurrentView, _projectListViewModel))
                    return;

                Title = string.IsNullOrWhiteSpace(detailTitle)
                    ? "Softwareschmiede – Projects"
                    : $"Softwareschmiede – {detailTitle}";
            };
        }
        else if (_projectListViewModel.DetailViewModel is not null)
        {
            // Die Seitenleisten-Navigation "Projects" ist eine explizite Rückkehr zur Projektübersicht.
            // _projectListViewModel wird über die Lebensdauer des Fensters wiederverwendet (siehe oben) -
            // ein zuvor über das Vollbild-Overlay geöffnetes Projekt- oder Aufgabendetail (siehe
            // ProjectListView.xaml / ProjectListViewModel.DetailViewModel) bleibt sonst bestehen, auch
            // wenn es nie explizit über "Zurück" geschlossen wurde. Ohne dieses Zurücksetzen zeigt das
            // Fenster nach einem erneuten Klick auf "Projects" weiterhin die alte Detailansicht statt der
            // Projektliste (Issue #231-Fortsetzung: WindowExtensions.CurrentView() erkannte dadurch
            // reproduzierbar fälschlich TaskDetailView statt ProjectListView). SchliesseDetailCommand ist
            // der bereits vorhandene, sichere Weg dafür - er disposed sowohl das aktuell offene
            // Detail-ViewModel als auch ein ggf. zurückgehaltenes ProjectDetailViewModel korrekt
            // (siehe ProjectListViewModel.DetailViewModel-Setter).
            _projectListViewModel.CloseDetailCommand.Execute(null);
        }
        CurrentView = _projectListViewModel;
        Title = "Softwareschmiede – Projects";
    }

    private SettingsViewModel? _settingsViewModel;

    private void NavigateToScmEventQueue()
    {
        if (_scmQueue is null)
        {
            _scmQueue = _serviceProvider.GetRequiredService<ScmEventQueueViewModel>();
            _scmQueue.BackAction = NavigateToDashboard;
            _scmQueue.NavigateToSettingsAction = NavigateToSettings;
            _scmQueue.NavigateToTaskAction = id =>
            {
                NavigateToWorkItem(id);
                if (CurrentView is TaskDetailViewModel task) task.BackAction = NavigateToScmEventQueue;
            };
        }
        CurrentView = _scmQueue;
        Title = "Softwareschmiede – SCM-Ereignisse";
        _scmQueue.RefreshAsync().SafeFireAndForget(_logger, "SCM-Ereignisse laden");
    }

    private void OnScmChanged()
    {
        if (_disposed || _scmNotifier is null) return;
        RefreshScmCountAsync().SafeFireAndForget(_logger, "SCM-Ereignisanzahl laden");
    }

    private async Task RefreshScmCountAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var count = await scope.ServiceProvider.GetRequiredService<Softwareschmiede.Infrastructure.Data.SoftwareschmiedeDbContext>()
            .ScmIncomingEvents.CountAsync(x => x.Status != ScmIncomingEventStatus.Verarbeitet && x.Status != ScmIncomingEventStatus.Abgebrochen);
        _dispatcherInvoke(() =>
        {
            if (_disposed) return;
            _scmWaitingCount = count;
            OnPropertyChanged(nameof(ScmEventQueueLabel));
        });
    }

    private void NavigateToSettings()
    {
        if (_settingsViewModel is null)
        {
            _settingsViewModel = _serviceProvider.GetRequiredService<SettingsViewModel>();
            _settingsViewModel.UpdateSettingsSaved += OnUpdateSettingsSaved;
        }
        CurrentView = _settingsViewModel;
        Title = "Softwareschmiede – Settings";
    }

    private void OnUpdateSettingsSaved(object? sender, UpdateSettings settings)
        => _dispatcherInvoke(() => _updateFlow.ApplySavedUpdateSettings(settings));

    /// <summary>Lädt die aktuell aktiven Aufgaben und aktualisiert die Seitenleisten-Anzeige.</summary>
    /// <param name="ct">Token zum Abbrechen der Operation.</param>
    public async Task RefreshActiveWorkItemsAsync(CancellationToken ct = default)
    {
        if (!await _refreshGate.WaitAsync(0, ct))
            return;

        try
        {
            var workItems = await _workItemService.GetActiveWorkItemsAsync(ct);
            var workItemIds = workItems.Select(a => a.Id);
            var openTodoCounts = await _todoService.GetOpenTodoCountsAsync(workItemIds, ct);
            var clarificationNeededIds = await _scmEventStore.GetWorkItemIdsNeedingClarificationAsync(workItemIds, ct);
            ActiveWorkItemsList.ReplaceAll(workItems.Select(a => MapActiveWorkItemPanelItem(a, openTodoCounts, clarificationNeededIds)));
            RunningAutomationsCount = ActiveWorkItemsList.Count(item =>
                Softwareschmiede.App.Converters.AiExecutionStatusAdapter.Classify(item, out _)
                    == AiExecutionState.Running);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fehler beim Aktualisieren der aktiven Aufgaben in der Seitenleiste.");
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private void NavigateToWorkItem(Guid workItemId)
    {
        var viewModel = _serviceProvider.GetRequiredService<TaskDetailViewModel>();
        viewModel.BackAction = NavigateToDashboard;
        viewModel.DetailTitleChangeAction = detailTitle =>
        {
            if (!ReferenceEquals(CurrentView, viewModel))
                return;

            Title = string.IsNullOrWhiteSpace(detailTitle)
                ? "Softwareschmiede – Aufgabe"
                : $"Softwareschmiede – {detailTitle}";
        };
        Title = "Softwareschmiede – Aufgabe";
        CurrentView = viewModel;
        viewModel.WorkItemId = workItemId;
    }

    private ActiveWorkItemPanelItem MapActiveWorkItemPanelItem(
        WorkItem workItem,
        IReadOnlyDictionary<Guid, int> openTodoCounts,
        IReadOnlySet<Guid> clarificationNeededIds)
    {
        var openTodoCount = openTodoCounts.GetValueOrDefault(workItem.Id);
        var openTodosCommand = new AsyncRelayCommand(
            ct => OpenOpenTodosDialogAsync(workItem.Id, workItem.Title, ct));
        openTodosCommand.OnError = ex =>
            _logger.LogWarning(ex, "Fehler beim Öffnen des offene To-Dos-Dialogs für Aufgabe {AufgabeId}.", workItem.Id);

        var (scmPluginName, scmPluginSymbol) = ResolvePlugin(PluginType.SourceCodeManagement, workItem.GitRepository?.PluginType);
        var (aiPluginName, aiPluginSymbol) = ResolvePlugin(PluginType.DevelopmentAutomation, workItem.AiPluginPrefix);
        var repositoryName = workItem.GitRepository?.RepositoryName;
        var kindSymbol = WorkItemListLayout.KindSymbol(workItem.Kind);
        var kindGroupName = WorkItemListLayout.KindGroupName(workItem.Kind);
        var liveRunStatus = _runningStatusSource.GetLiveRunStatus(workItem.Id);
        var hasScheduledPrompt = _promptScheduleDispatchService.GetScheduledPromptStatus(workItem.Id) is not null;
        var executionState = AiExecutionStatusClassification.Classify(
            AiExecutionStatusData.FromWorkItem(workItem, liveRunStatus, hasScheduledPrompt), out _);
        var priority = executionState == AiExecutionState.Running
            ? ActiveWorkItemPriority.Running
            : clarificationNeededIds.Contains(workItem.Id)
                ? ActiveWorkItemPriority.NeedsClarification
                : ActiveWorkItemPriority.Other;

        return new ActiveWorkItemPanelItem
        {
            Id = workItem.Id,
            Title = workItem.Title,
            RepositoryName = string.IsNullOrWhiteSpace(repositoryName)
                ? workItem.Project?.Name ?? string.Empty
                : repositoryName!,
            ScmPluginName = scmPluginName,
            ScmPluginSymbol = scmPluginSymbol,
            AiPluginName = aiPluginName,
            AiPluginSymbol = aiPluginSymbol,
            RepositoryGroupName = string.IsNullOrWhiteSpace(repositoryName)
                ? WorkItemListLayout.WithoutRepository
                : repositoryName!,
            RepositoryGroupIsFallback = string.IsNullOrWhiteSpace(repositoryName),
            RepositoryGroupKey = WorkItemListLayout.RepositoryGroupKey(workItem.GitRepositoryId),
            AiGroupName = aiPluginName ?? WorkItemListLayout.NotExecuted,
            AiGroupIsFallback = aiPluginName is null,
            AiGroupKey = WorkItemListLayout.AiGroupKey(workItem.AiPluginPrefix),
            Kind = workItem.Kind,
            KindGroupName = kindGroupName,
            KindGroupKey = WorkItemListLayout.KindGroupKey(workItem.Kind),
            KindSymbol = kindSymbol,
            KindLabel = kindSymbol is null
                ? string.Empty
                : kindGroupName,
            Priority = priority,
            SortTimestamp = workItem.LastCliStartUtc ?? workItem.CreatedAt,
            Status = workItem.Status,
            ExecutionStatus = workItem.ExecutionStatus,
            ActiveRunId = workItem.ActiveRunId,
            LastHeartbeatUtc = workItem.LastHeartbeatUtc,
            RunStatus = workItem.RunStatus,
            LiveRunStatus = liveRunStatus,
            LastCliStartUtc = workItem.LastCliStartUtc,
            PausedUntilUtc = workItem.PausedUntilUtc,
            IsActive = GetActiveWorkItemId() == workItem.Id,
            HasScheduledPrompt = hasScheduledPrompt,
            OpenTodoCount = openTodoCount,
            ShowOpenTodosCommand = openTodosCommand
        };
    }

    private async Task OpenOpenTodosDialogAsync(Guid workItemId, string workItemsTitle, CancellationToken ct)
    {
        if (_dialogService is null)
            return;

        var viewModel = _serviceProvider.GetRequiredService<OpenTodosDialogViewModel>();
        await viewModel.LoadAsync(workItemId, workItemsTitle, ct);
        await _dialogService.ShowOpenTodosDialogAsync(viewModel, ct);
    }

    /// <summary>
    /// Löst einen gespeicherten Plugin-Prefix über den <see cref="IPluginManager"/> auf und liefert
    /// Anzeigename und Symbol-Glyph. Bei leerem Prefix <c>(null, null)</c>; bei nicht auflösbarem
    /// Prefix der rohe Prefix als Name und der Fallback-Glyph <see cref="IPlugin.FallbackSymbol"/> als Symbol (Moq-Mocks ohne
    /// Setup liefern für <c>PluginSymbol</c> <c>null</c> — wird ebenfalls auf den Fallback gemappt).
    /// </summary>
    private (string? Name, string? Symbol) ResolvePlugin(PluginType pluginType, string? pluginPrefix)
    {
        if (string.IsNullOrWhiteSpace(pluginPrefix))
        {
            return (null, null);
        }

        var plugins = pluginType == PluginType.SourceCodeManagement
            ? _pluginManager?.GetSourceCodeManagementPlugins().Cast<IPlugin>()
            : _pluginManager?.GetDevelopmentAutomationPlugins().Cast<IPlugin>();

        var plugin = plugins?.FirstOrDefault(p => string.Equals(p.PluginPrefix, pluginPrefix, StringComparison.OrdinalIgnoreCase));
        var symbol = plugin?.PluginSymbol;
        return (plugin?.PluginName ?? pluginPrefix, string.IsNullOrWhiteSpace(symbol) ? IPlugin.FallbackSymbol : symbol);
    }

    private Guid? GetActiveWorkItemId()
    {
        return CurrentView is TaskDetailViewModel { WorkItemId: var workItemId } && workItemId != Guid.Empty
            ? workItemId
            : null;
    }

    private void OnRunningCountChanged(int previousCount, int currentCount)
    {
        _dispatcherInvoke(RefreshActiveWorkItemsInBackground);
    }

    private void OnRunDataChanged(Guid workItemId)
    {
        _dispatcherInvoke(RefreshActiveWorkItemsInBackground);
    }

    private void OnUpdateTimerTick(object? sender, EventArgs e)
    {
        RefreshActiveWorkItemsInBackground();
    }

    private void RefreshActiveWorkItemsInBackground()
    {
        RefreshActiveWorkItemsAsync().SafeFireAndForget(_logger, ActiveWorkItemsRefreshContext);
    }

    /// <summary>
    /// Führt die einmalige Update-Startautomatik aus, sobald das Hauptfenster gerendert ist.
    /// Das Startkennzeichen wird vor dem ersten <c>await</c> gesetzt; weitere Aufrufe sind wirkungslos.
    /// Je nach gespeichertem Modus wird nichts, nur geprüft oder geprüft und installiert.
    /// </summary>
    /// <param name="ct">Token zum Abbrechen der Operation.</param>
    public Task InitializeUpdatesAfterWindowReadyAsync(CancellationToken ct = default)
        => _updateFlow.InitializeAfterWindowReadyAsync(ct);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _updateTimer.Stop();
        _updateTimer.Tick -= OnUpdateTimerTick;
        _autoShutdownFlow.Dispose();
        _runningStatusSource.RunningCountChanged -= OnRunningCountChanged;
        if (_scmNotifier is not null) _scmNotifier.Changed -= OnScmChanged;
        _scmQueue?.Dispose();
        if (_runDataChangedNotifier is not null)
        {
            _runDataChangedNotifier.RunDataChanged -= OnRunDataChanged;
        }

        if (_settingsViewModel is not null)
        {
            _settingsViewModel.UpdateSettingsSaved -= OnUpdateSettingsSaved;
        }

        _updateFlow.CancelRunningUpdateFlow();

        // _refreshGate wird bewusst nicht disposed: Ein noch laufender Fire-and-Forget-Refresh
        // (Timer-Tick oder RunningCountChanged kurz vor dem Schließen) würde in seinem finally-Block
        // sonst auf ein bereits entsorgtes Semaphore treffen (ObjectDisposedException). Reine
        // WaitAsync(0)/Release()-Nutzung ohne Zugriff auf AvailableWaitHandle benötigt kein Dispose.
    }

    private void VersionLoadInBackground()
    {
        LoadVersionAsync(CancellationToken.None).SafeFireAndForget(_logger, "MainWindowViewModel.VersionLadenAsync");
    }

    private async Task LoadVersionAsync(CancellationToken ct)
    {
        var versionText = VersionUnknownText;
        try
        {
            var versionInfo = _versionProvider is not null
                ? await _versionProvider.GetInstalledVersionAsync(ct)
                : null;
            if (versionInfo is not null)
                versionText = $"Version {versionInfo.Version}";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fehler beim Laden der installierten Programmversion.");
        }

        _dispatcherInvoke(() => CurrentVersion = versionText);
    }
}
