using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.App.Services;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.App.ViewModels;

/// <summary>ViewModel für die Projektdetailansicht mit Aufgabenliste.</summary>
public sealed class ProjectDetailViewModel : ViewModelBase, IDisposable
{
    private readonly ProjectService _projectService;
    private readonly WorkItemService _workItemService;
    private readonly IServiceProvider _serviceProvider;
    private readonly IDialogService _dialogService;
    private readonly IPluginManager _pluginManager;
    private readonly ILogger<ProjectDetailViewModel> _logger;
    private readonly DirectoryStructureBrowserService? _directoryStructureService;

    /// <summary>Wird aufgerufen, wenn der Nutzer zur Listenansicht zurückkehren möchte.</summary>
    public Action? BackAction { get; set; }

    /// <summary>Wird nach dem Erstellen oder Löschen eines Projekts aufgerufen, damit die Listenansicht die Liste aktualisiert.</summary>
    public Func<Task>? RefreshProjectListCallback { get; set; }

    /// <summary>Wird aufgerufen, um zur separaten Aufgabendetailansicht zu navigieren.</summary>
    public Action<TaskDetailViewModel>? NavigateToTaskViewCallback { get; set; }

    /// <summary>Wird aufgerufen, um von der Aufgabendetailansicht zurück zur Projektdetailansicht zu navigieren.</summary>
    public Action? NavigateBackToProjectCallback { get; set; }

    private Guid _projectId;
    private Project? _project;
    private bool _isLoading;
    private string? _errorMessage;
    private CancellationTokenSource? _loadCts;
    private string _projectName = string.Empty;
    private string? _projectDescription;
    private GitRepository? _selectedRepository;
    private WorkItemFilterType _workItemsFilter = WorkItemFilterType.All;
    private bool _isFilterOverlayVisible;
    private bool _isLoadingIssues;
    private bool _canRequirementLoad;
    private bool _disposed;
    private Guid _currentWorkItemId;
    private readonly HashSet<string> _runningAlertConversion = new(StringComparer.OrdinalIgnoreCase);
    private string? _selectedRepositorySourceBranchName;
    private bool _isEditingSourceBranch;
    private ObservableCollection<string> _availableSourceBranchesForEdit = new();
    private string? _sourceBranchInputError;
    private string? _sourceBranchNameBeforeEdit;
    private bool _isLoadingSourceBranchesForEdit;
    private bool _isEditingSourceBranchManualInput;
    private string? _selectedInitializationScript;
    private bool _isEditingInitializationScript;
    private bool? _initializationScriptLoadingFailed;
    private string? _initializationScriptBeforeEdit;
    private bool _isBackmergeAutoMergeEnabled;
    private bool _isBackmergeModeProjektbezogen;
    private bool _isOrchestrationSectionVisible;
    private string _orchestrationPluginStatusText = string.Empty;
    private string? _orchestrationUserToolingInventoryText;
    private string _orchestrationStatusText = "Keine aktive Session";
    private string _orchestrationSessionText = "—";
    private string _orchestrationActivityText = "—";
    private string? _orchestrationErrorText;
    private bool _orchestrationErrorIsConfigurationBlocker;
    private string _orchestrationPromptText = string.Empty;
    private string _orchestrationPromptOriginalText = string.Empty;
    private bool _intermediatePromptDeliverable;
    private string? _intermediatePromptAvailabilityText;
    private string _intermediatePromptText = string.Empty;
    private bool _isOrchestrationPaused;
    private bool _isSmartOrchestrationEnabled;
    private readonly DispatcherTimer _orchestrationRefreshTimer;
    private readonly CancellationTokenSource _orchestrationRefreshCts = new();
    private bool _orchestrationRefreshInProgress;
    private string _orchestrationPauseText = "Keine Pause";
    private string? _orchestrationAuditFilterText;
    private string? _orchestrationOperationMessage;

    /// <summary>Die Projekt-ID, deren Details angezeigt werden.</summary>
    public Guid ProjectId
    {
        get => _projectId;
        set
        {
            if (SetProperty(ref _projectId, value))
            {
                OnPropertyChanged(nameof(IsNeuanlage));
                _loadCts?.Cancel();
                _loadCts?.Dispose();
                _loadCts = new CancellationTokenSource();
                LoadAsync(_loadCts.Token).SafeFireAndForget(_logger, "ProjectDetailViewModel.LadenAsync");
            }
        }
    }

    /// <summary>Das geladene Projekt.</summary>
    public Project? Project
    {
        get => _project;
        private set => SetProperty(ref _project, value);
    }

    /// <summary>Gibt an, ob Daten geladen werden.</summary>
    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>Fehlermeldung bei Ladefehlern.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    private string? _repositoryConflictWarning;

    /// <summary>Sichtbarer Warnhinweis auf unaufgelöste Mehrfachzuordnungen von Repositories
    /// dieses Projekts aus Altbeständen; <see langword="null"/>, wenn kein Konflikt besteht.</summary>
    public string? RepositoryConflictWarning
    {
        get => _repositoryConflictWarning;
        private set => SetProperty(ref _repositoryConflictWarning, value);
    }

    /// <summary>Liste der Aufgaben des Projekts.</summary>
    public ObservableCollection<WorkItem> WorkItems { get; } = new();

    /// <summary>Gefilterte Aufgaben (entsprechend AufgabenFilter).</summary>
    public ObservableCollection<WorkItem> FilteredWorkItems { get; } = new();

    /// <summary>Nicht beendete Aufgaben der Projektdetailansicht.</summary>
    public ObservableCollection<WorkItem> NotFinishedWorkItems { get; } = new();

    /// <summary>Beendete Aufgaben der Projektdetailansicht.</summary>
    public ObservableCollection<WorkItem> FinishedWorkItems { get; } = new();

    /// <summary>Bearbeitbarer Projektname.</summary>
    public string ProjectName
    {
        get => _projectName;
        set => SetProperty(ref _projectName, value);
    }

    /// <summary>Bearbeitbare Projektbeschreibung.</summary>
    public string? ProjectDescription
    {
        get => _projectDescription;
        set => SetProperty(ref _projectDescription, value);
    }

    /// <summary>Ausgewähltes Repository.</summary>
    public GitRepository? SelectedRepository
    {
        get => _selectedRepository;
        set
        {
            if (SetProperty(ref _selectedRepository, value))
            {
                UpdateCanLoadIssues();
                IsEditingSourceBranch = false;
                AvailableSourceBranchesForEdit.Clear();
                IsEditingSourceBranchManualInput = false;
                SourceBranchInputError = null;
                SelectedRepositorySourceBranchName = value?.DefaultSourceBranchName;
                OnPropertyChanged(nameof(IsBackmergeOptionVisible));
                IsEditingInitializationScript = false;
                InitializationScriptSuggestions.Clear();
                InitializationScriptLoadingFailed = null;
                SelectedInitializationScript = value?.InitializationConfiguration?.InitializationScriptRelativePath;
            }
        }
    }

    /// <summary>Aktueller Aufgabenfilter.</summary>
    public WorkItemFilterType WorkItemsFilter
    {
        get => _workItemsFilter;
        set
        {
            if (SetProperty(ref _workItemsFilter, value))
                UpdateWorkItemViews();
        }
    }

    /// <summary>Gibt an, ob das Filter-Overlay sichtbar ist.</summary>
    public bool IsFilterOverlayVisible
    {
        get => _isFilterOverlayVisible;
        set => SetProperty(ref _isFilterOverlayVisible, value);
    }

    /// <summary>Gibt an, ob die Ansicht im Neuanlage-Modus ist (noch kein persistiertes Projekt).</summary>
    public bool IsNeuanlage => _projectId == Guid.Empty;

    /// <summary>Collection von geladenen Anforderungen aus dem SCM-Plugin.</summary>
    public ObservableCollection<ScmRequirement> OpenRequirement { get; } = new();

    /// <summary>Collection von geladenen Issues aus dem SCM-Plugin. Bleibt als kompatible Weiterleitung erhalten.</summary>
    public ObservableCollection<Issue> IssueSuggestions { get; } = new();

    /// <summary>Gibt an, ob Issues gerade geladen werden.</summary>
    public bool IsLoadingIssues
    {
        get => _isLoadingIssues;
        private set => SetProperty(ref _isLoadingIssues, value);
    }

    /// <summary>true wenn das Repository ein SCM-Plugin mit Anforderungssupport hat.</summary>
    public bool LoadCanRequirement
    {
        get => _canRequirementLoad;
        private set
        {
            if (SetProperty(ref _canRequirementLoad, value))
            {
                OnPropertyChanged(nameof(LoadCanIssues));
            }
        }
    }

    /// <summary>true wenn das Repository ein SCM-Plugin mit Issue-Support hat. Kompatible Weiterleitung.</summary>
    public bool LoadCanIssues => LoadCanRequirement;

    /// <summary>Aktuell konfigurierter Basis-Branch des ausgewählten Repositories, von dem neue Feature-Branches abgezweigt werden. <c>null</c> bedeutet Standard-Branch.</summary>
    public string? SelectedRepositorySourceBranchName
    {
        get => _selectedRepositorySourceBranchName;
        set
        {
            if (SetProperty(ref _selectedRepositorySourceBranchName, value))
                OnPropertyChanged(nameof(IsBackmergeOptionVisible));
        }
    }

    /// <summary>Projektbezogene Freigabe: Backmerge-Pull-Requests dieses Projekts automatisch mergen.</summary>
    public bool IsBackmergeAutoMergeEnabled
    {
        get => _isBackmergeAutoMergeEnabled;
        set
        {
            if (SetProperty(ref _isBackmergeAutoMergeEnabled, value))
                SaveBackmergeActiveAsync(value).SafeFireAndForget(_logger, "ProjectDetailViewModel.SpeichereBackmergeAktivAsync");
        }
    }

    /// <summary>Gibt an, ob die projektbezogene Backmerge-Option angeboten wird: nur im globalen
    /// Modus „Projektbezogen aktivierbar“ und nur bei einem konfigurierten Basis-Branch.</summary>
    public bool IsBackmergeOptionVisible
        => _isBackmergeModeProjektbezogen
           && _selectedRepository != null
           && !string.IsNullOrWhiteSpace(SelectedRepositorySourceBranchName);

    /// <summary>Ob der Orchestrierungsbereich sichtbar ist. Er ist bewusst ausschließlich im
    /// globalen smarten Orchestrierungsmodus und bei einem bereits persistierten Projekt vorhanden.</summary>
    public bool IsOrchestrationSectionVisible
    {
        get => _isOrchestrationSectionVisible;
        private set => SetProperty(ref _isOrchestrationSectionVisible, value);
    }

    /// <summary>Endanwender-verständlicher zusammengefasster Sessionzustand.</summary>
    public string OrchestrationStatusText
    {
        get => _orchestrationStatusText;
        private set => SetProperty(ref _orchestrationStatusText, value);
    }

    /// <summary>Geheimnisfreie Plugin-Laufzeitdiagnose der Orchestrierung mit verständlichen
    /// bereit/aktiv/fehlerhaft-Texten; leer, solange kein Plugin-Kontext besteht.</summary>
    public string OrchestrationPluginStatusText
    {
        get => _orchestrationPluginStatusText;
        private set => SetProperty(ref _orchestrationPluginStatusText, value);
    }

    /// <summary>Verständlich beschriftete, geheimnisfreie Inventarübersicht zusätzlicher
    /// benutzerbezogener Devin-Werkzeuge; <see langword="null"/>, wenn das aktive Plugin keine
    /// solche Inventarisierung bereitstellt.</summary>
    public string? OrchestrationUserToolingInventoryText
    {
        get => _orchestrationUserToolingInventoryText;
        private set => SetProperty(ref _orchestrationUserToolingInventoryText, value);
    }

    /// <summary>Anzeige der durable bzw. aktuell laufenden Sessionkennung.</summary>
    public string OrchestrationSessionText
    {
        get => _orchestrationSessionText;
        private set => SetProperty(ref _orchestrationSessionText, value);
    }

    /// <summary>Aktuelle Aktivität und Warteschlangenlage des Orchestrierungs-Hosts.</summary>
    public string OrchestrationActivityText
    {
        get => _orchestrationActivityText;
        private set => SetProperty(ref _orchestrationActivityText, value);
    }

    /// <summary>Konkreter offener Fehler der Orchestrierung; <see langword="null"/>, wenn keiner offen ist.</summary>
    public string? OrchestrationErrorText
    {
        get => _orchestrationErrorText;
        private set => SetProperty(ref _orchestrationErrorText, value);
    }

    /// <summary>Ob der offene Orchestrierungsbefund ein behebbarer Konfigurationsblocker
    /// (fehlendes Regelwerk) statt eines transitorischen Sessionfehlers ist — steuert die
    /// weniger alarmierende Warndarstellung statt der Fehlerfarbe.</summary>
    public bool OrchestrationErrorIsConfigurationBlocker
    {
        get => _orchestrationErrorIsConfigurationBlocker;
        private set => SetProperty(ref _orchestrationErrorIsConfigurationBlocker, value);
    }

    /// <summary>Bearbeitbarer projektbezogener Orchestrierungs-Prompt. Leer bedeutet „kein zusätzlicher Prompt“.</summary>
    public string OrchestrationPromptText
    {
        get => _orchestrationPromptText;
        set
        {
            if (SetProperty(ref _orchestrationPromptText, value))
                OnPropertyChanged(nameof(OrchestrationPromptSizeText));
        }
    }

    /// <summary>Aktuelle UTF-8-Größe des projektbezogenen Prompts gegenüber der verbindlichen 64-KiB-Grenze.</summary>
    public string OrchestrationPromptSizeText
        => $"{Encoding.UTF8.GetByteCount(OrchestrationPromptText ?? string.Empty)} / {OrchestrationPromptValidator.MaximumUtf8Bytes} Bytes";

    /// <summary>Eingabe eines asynchron zuzustellenden Zwischenprompts.</summary>
    public string IntermediatePromptText
    {
        get => _intermediatePromptText;
        set
        {
            if (SetProperty(ref _intermediatePromptText, value))
                OnPropertyChanged(nameof(IntermediatePromptSizeText));
        }
    }

    /// <summary>Aktuelle UTF-8-Größe des Zwischenprompts gegenüber der verbindlichen 64-KiB-Grenze.</summary>
    public string IntermediatePromptSizeText
        => $"{Encoding.UTF8.GetByteCount(IntermediatePromptText ?? string.Empty)} / {OrchestrationPromptValidator.MaximumUtf8Bytes} Bytes";

    /// <summary>Verständlicher Grund, warum ein Zwischenprompt derzeit nicht angenommen werden
    /// kann; <see langword="null"/>, solange die Zustellung verfügbar ist.</summary>
    public string? IntermediatePromptAvailabilityText
    {
        get => _intermediatePromptAvailabilityText;
        private set => SetProperty(ref _intermediatePromptAvailabilityText, value);
    }

    /// <summary>Ob die projektbezogene Orchestrierungspause aktuell aktiv ist.</summary>
    public bool IsOrchestrationPaused
    {
        get => _isOrchestrationPaused;
        private set
        {
            if (SetProperty(ref _isOrchestrationPaused, value))
                OnPropertyChanged(nameof(OrchestrationPauseButtonText));
        }
    }

    /// <summary>Anzeigetext des aktuellen Pausenzustands.</summary>
    public string OrchestrationPauseText
    {
        get => _orchestrationPauseText;
        private set => SetProperty(ref _orchestrationPauseText, value);
    }

    /// <summary>Beschriftung der manuellen Pausensteuerung.</summary>
    public string OrchestrationPauseButtonText => IsOrchestrationPaused ? "Pause beenden" : "Pause starten";

    /// <summary>Ob die smarte Orchestrierung für dieses Projekt aktiviert ist.</summary>
    public bool IsSmartOrchestrationEnabled
    {
        get => _isSmartOrchestrationEnabled;
        private set
        {
            if (SetProperty(ref _isSmartOrchestrationEnabled, value))
            {
                OnPropertyChanged(nameof(SmartOrchestrationEnabledText));
                OnPropertyChanged(nameof(SmartOrchestrationToggleButtonText));
            }
        }
    }

    /// <summary>Anzeigetext des aktuellen Schalterzustands der smarten Orchestrierung. Der Schalter
    /// schaltet die automatische Verarbeitung ein/aus und ist begrifflich strikt von der
    /// projektbezogenen Pause getrennt (kein „pausiert"-Vokabular): Im Gegensatz zur Pause werden
    /// während der Deaktivierung eingehende Ereignisse endgültig abgelehnt und nicht nachgeholt,
    /// während bereits vorgehaltene erhalten bleiben und bei Aktivierung ohne Neustart fortgesetzt
    /// werden.</summary>
    public string SmartOrchestrationEnabledText => IsSmartOrchestrationEnabled
        ? "Aktiviert — Ereignisse dieses Projekts werden orchestriert. Hinweis: Bei Deaktivierung werden neu eingehende Ereignisse endgültig abgelehnt und nicht nachgeholt; vorgehaltene Arbeit bleibt erhalten. Zum bloßen Vorhalten ohne Verluste steht die projektbezogene Pause bereit."
        : "Deaktiviert — die automatische Verarbeitung ist für dieses Projekt ausgeschaltet: Neu eingehende Ereignisse werden nicht verarbeitet, sondern endgültig abgelehnt und auch nach einer erneuten Aktivierung nicht nachgeholt (im Audit nachvollziehbar). Bereits vorgehaltene Ereignisse bleiben dagegen erhalten und werden bei erneuter Aktivierung automatisch fortgesetzt — ein Neustart ist nicht erforderlich.";

    /// <summary>Beschriftung der Umschaltung der smarten Orchestrierung.</summary>
    public string SmartOrchestrationToggleButtonText => IsSmartOrchestrationEnabled ? "Deaktivieren" : "Aktivieren";

    /// <summary>Freitextfilter für Repository-, Werkzeug-, Batch- und Korrelationsbezüge im Audit.</summary>
    public string? OrchestrationAuditFilterText
    {
        get => _orchestrationAuditFilterText;
        set => SetProperty(ref _orchestrationAuditFilterText, value);
    }

    /// <summary>Unmittelbare Rückmeldung zu Prompt-, Zwischenprompt- und Pausenaktionen.</summary>
    public string? OrchestrationOperationMessage
    {
        get => _orchestrationOperationMessage;
        private set => SetProperty(ref _orchestrationOperationMessage, value);
    }

    /// <summary>Chronologisch aufbereitete Zeilen des kuratierten Session-Verlaufs.</summary>
    public ObservableCollection<string> OrchestrationTranscriptLines { get; } = new();

    /// <summary>Chronologisch aufbereitete Zeilen der durable Zwischenprompt-Warteschlange.</summary>
    public ObservableCollection<string> OrchestrationUserPromptLines { get; } = new();

    /// <summary>Chronologisch aufbereitete, gefilterte Audit-Zeilen ohne Zugangsdaten.</summary>
    public ObservableCollection<string> OrchestrationAuditLines { get; } = new();

    /// <summary>Speichert den projektbezogenen Orchestrierungs-Prompt validiert.</summary>
    public ICommand SaveOrchestrationPromptCommand { get; private set; } = null!;

    /// <summary>Setzt den projektbezogenen Orchestrierungs-Prompt auf leer („kein Prompt“) zurück.</summary>
    public ICommand ResetOrchestrationPromptCommand { get; private set; } = null!;

    /// <summary>Reiht den eingegebenen Zwischenprompt durable zur asynchronen Zustellung ein.</summary>
    public ICommand SendIntermediatePromptCommand { get; private set; } = null!;

    /// <summary>Startet oder beendet die projektbezogene unbefristete Orchestrierungspause.</summary>
    public ICommand ToggleOrchestrationPauseCommand { get; private set; } = null!;

    /// <summary>Aktiviert oder deaktiviert die smarte Orchestrierung für dieses Projekt.</summary>
    public ICommand ToggleSmartOrchestrationEnabledCommand { get; private set; } = null!;

    /// <summary>Aktualisiert den Orchestrierungsbereich vollständig.</summary>
    public ICommand RefreshOrchestrationCommand { get; private set; } = null!;

    /// <summary>Gibt an, ob der Basis-Branch des ausgewählten Repositories gerade bearbeitet wird.</summary>
    public bool IsEditingSourceBranch
    {
        get => _isEditingSourceBranch;
        private set => SetProperty(ref _isEditingSourceBranch, value);
    }

    /// <summary>Verfügbare Branches des ausgewählten Repositories für die Basis-Branch-Bearbeitung.</summary>
    public ObservableCollection<string> AvailableSourceBranchesForEdit
    {
        get => _availableSourceBranchesForEdit;
        private set => SetProperty(ref _availableSourceBranchesForEdit, value);
    }

    /// <summary>Validierungsfehler bei der Basis-Branch-Bearbeitung.</summary>
    public string? SourceBranchInputError
    {
        get => _sourceBranchInputError;
        private set => SetProperty(ref _sourceBranchInputError, value);
    }

    /// <summary>Gibt an, ob die verfügbaren Branches für die Basis-Branch-Bearbeitung gerade geladen werden.</summary>
    public bool IsLoadingSourceBranchesForEdit
    {
        get => _isLoadingSourceBranchesForEdit;
        private set => SetProperty(ref _isLoadingSourceBranchesForEdit, value);
    }

    /// <summary>Gibt an, ob der Basis-Branch im Bearbeitungsmodus manuell eingegeben wird (keine Vorschlagsliste verfügbar).</summary>
    public bool IsEditingSourceBranchManualInput
    {
        get => _isEditingSourceBranchManualInput;
        private set => SetProperty(ref _isEditingSourceBranchManualInput, value);
    }

    /// <summary>Liste ausführbarer Dateien aus dem Remote-Repository für die Initialisierungsskript-Auswahl.</summary>
    public ObservableCollection<string> InitializationScriptSuggestions { get; } = new();

    /// <summary>Gefilterte Sicht auf <see cref="InitializationScriptSuggestions"/>, eingeengt anhand des in <see cref="SelectedInitializationScript"/> eingegebenen Texts.</summary>
    public CollectionView InitializationScriptSuggestionsView { get; }

    /// <summary>Vom Benutzer ausgewähltes oder manuell eingegebenes Initialisierungsskript.</summary>
    public string? SelectedInitializationScript
    {
        get => _selectedInitializationScript;
        set => SetProperty(ref _selectedInitializationScript, value, () => InitializationScriptSuggestionsView.Refresh());
    }

    /// <summary>Gibt an, ob das Initialisierungsskript des ausgewählten Repositories gerade bearbeitet wird.</summary>
    public bool IsEditingInitializationScript
    {
        get => _isEditingInitializationScript;
        private set => SetProperty(ref _isEditingInitializationScript, value);
    }

    /// <summary>Gibt an, ob das Laden der Initialisierungsskript-Vorschläge fehlgeschlagen ist. <c>null</c> bedeutet: noch nicht geladen.</summary>
    public bool? InitializationScriptLoadingFailed
    {
        get => _initializationScriptLoadingFailed;
        private set => SetProperty(ref _initializationScriptLoadingFailed, value);
    }

    /// <summary>Erstellt eine Aufgabe aus einer offenen SCM-Anforderung.</summary>
    public AsyncRelayCommand<ScmRequirement> CreateWorkItemFromRequirementCommand { get; }

    /// <summary>Erstellt eine Aufgabe aus einem Issue-Vorschlag.</summary>
    public AsyncRelayCommand<Issue> CreateWorkItemFromIssueCommand { get; }

    /// <summary>Lädt das Projekt neu.</summary>
    public ICommand LoadCommand { get; }

    /// <summary>Erstellt eine neue Aufgabe für das Projekt.</summary>
    public ICommand CreateWorkItemCommand { get; }

    /// <summary>Öffnet eine Aufgabe im Detail.</summary>
    public ICommand OpenWorkItemCommand { get; }

    /// <summary>Navigiert zurück zur Projektübersicht.</summary>
    public ICommand BackCommand { get; }

    /// <summary>Speichert Projektänderungen.</summary>
    public ICommand SaveCommand { get; }

    /// <summary>Löscht das Projekt.</summary>
    public ICommand DeleteCommand { get; }

    /// <summary>Öffnet das Filter-Overlay.</summary>
    public ICommand FilterCommand { get; }

    /// <summary>Öffnet den Repository-Zuweisungs-Dialog.</summary>
    public ICommand AssignRepositoryCommand { get; }

    /// <summary>Öffnet das Repository im Browser.</summary>
    public ICommand OpenRepositoryCommand { get; }

    /// <summary>Entfernt die Zuordnung des ausgewählten Repositories zu diesem Projekt (Konfliktauflösung).</summary>
    public ICommand RemoveRepositoryAssignmentCommand { get; }

    /// <summary>Öffnet den Dialog zur nachträglichen Bearbeitung des Arbeitsverzeichnisses des zugewiesenen Repositories.</summary>
    public ICommand WorkingDirectoryEditCommand { get; }

    /// <summary>Öffnet den Bearbeitungsmodus für den Basis-Branch des ausgewählten Repositories.</summary>
    public ICommand EditSourceBranchCommand { get; }

    /// <summary>Speichert den geänderten Basis-Branch des ausgewählten Repositories.</summary>
    public ICommand SaveSourceBranchCommand { get; }

    /// <summary>Bricht die Bearbeitung des Basis-Branches ab und verwirft Änderungen.</summary>
    public ICommand CancelSourceBranchEditCommand { get; }

    /// <summary>Lädt die Initialisierungsskript-Vorschläge des ausgewählten Repositories und öffnet den Bearbeitungsmodus.</summary>
    public ICommand LoadInitializationScriptSuggestionsCommand { get; }

    /// <summary>Speichert das ausgewählte Initialisierungsskript des ausgewählten Repositories.</summary>
    public ICommand SaveInitializationScriptCommand { get; }

    /// <summary>Bricht die Bearbeitung des Initialisierungsskripts ab und verwirft Änderungen.</summary>
    public ICommand CancelInitializationScriptEditCommand { get; }

    /// <inheritdoc cref="ProjectDetailViewModel"/>
    public ProjectDetailViewModel(
        ProjectService projectService,
        WorkItemService workItemService,
        IServiceProvider serviceProvider,
        IDialogService dialogService,
        IPluginManager pluginManager,
        ILogger<ProjectDetailViewModel> logger,
        DirectoryStructureBrowserService? directoryStructureService = null)
    {
        _projectService = projectService;
        _workItemService = workItemService;
        _serviceProvider = serviceProvider;
        _dialogService = dialogService;
        _pluginManager = pluginManager;
        _logger = logger;
        _directoryStructureService = directoryStructureService;

        InitializationScriptSuggestionsView = (CollectionView)CollectionViewSource.GetDefaultView(InitializationScriptSuggestions);
        InitializationScriptSuggestionsView.Filter = FilterInitializationScriptSuggestion;

        LoadCommand = new AsyncRelayCommand(LoadAsync);
        CreateWorkItemCommand = new AsyncRelayCommand(
            CreateWorkItemAsync,
            () => _projectId != Guid.Empty);
        OpenWorkItemCommand = new RelayCommand<Guid>(id => OpenWorkItem(id));
        BackCommand = new RelayCommand(() => BackAction?.Invoke());
        SaveCommand = new AsyncRelayCommand(SaveProjectAsync, () => !string.IsNullOrWhiteSpace(_projectName));
        DeleteCommand = new AsyncRelayCommand(DeleteProjectAsync, () => _projectId != Guid.Empty);
        FilterCommand = new RelayCommand(() => IsFilterOverlayVisible = !IsFilterOverlayVisible);
        AssignRepositoryCommand = new AsyncRelayCommand(AssignRepositoryAsync, () => _projectId != Guid.Empty);
        OpenRepositoryCommand = new RelayCommand(OpenRepository, () => _selectedRepository != null);
        RemoveRepositoryAssignmentCommand = new AsyncRelayCommand(RemoveRepositoryAssignmentAsync, () => _selectedRepository != null);
        WorkingDirectoryEditCommand = new AsyncRelayCommand(WorkingDirectoryEditAsync, () => _selectedRepository != null);
        EditSourceBranchCommand = new AsyncRelayCommand(EditSourceBranchAsync, () => _selectedRepository != null);
        SaveSourceBranchCommand = new AsyncRelayCommand(SaveSourceBranchAsync, () => _isEditingSourceBranch);
        CancelSourceBranchEditCommand = new RelayCommand(CancelSourceBranchEdit, () => _isEditingSourceBranch);
        LoadInitializationScriptSuggestionsCommand = new AsyncRelayCommand(
            ct => LoadInitializationScriptSuggestionsAsync(_selectedRepository?.Id ?? Guid.Empty, ct),
            () => _selectedRepository != null);
        SaveInitializationScriptCommand = new AsyncRelayCommand(SaveInitializationScriptAsync, () => _isEditingInitializationScript);
        CancelInitializationScriptEditCommand = new RelayCommand(CancelInitializationScriptEdit, () => _isEditingInitializationScript);
        CreateWorkItemFromRequirementCommand = new AsyncRelayCommand<ScmRequirement>(CreateWorkItemFromRequirementAsync);
        CreateWorkItemFromIssueCommand = new AsyncRelayCommand<Issue>(CreateWorkItemFromIssueAsync);
        SaveOrchestrationPromptCommand = new AsyncRelayCommand(SaveOrchestrationPromptAsync, () => IsOrchestrationSectionVisible);
        ResetOrchestrationPromptCommand = new AsyncRelayCommand(ResetOrchestrationPromptAsync, () => IsOrchestrationSectionVisible);
        SendIntermediatePromptCommand = new AsyncRelayCommand(SendIntermediatePromptAsync,
            () => IsOrchestrationSectionVisible && !string.IsNullOrWhiteSpace(IntermediatePromptText) && _intermediatePromptDeliverable);
        ToggleOrchestrationPauseCommand = new AsyncRelayCommand(ToggleOrchestrationPauseAsync, () => IsOrchestrationSectionVisible);
        ToggleSmartOrchestrationEnabledCommand = new AsyncRelayCommand(ToggleSmartOrchestrationEnabledAsync, () => IsOrchestrationSectionVisible);
        RefreshOrchestrationCommand = new AsyncRelayCommand(RefreshOrchestrationAsync, () => IsOrchestrationSectionVisible);

        // Der Orchestrierungszustand ändert sich durch den Hintergrund-Host ohne eine
        // Benutzeraktion in dieser Ansicht. Die kurze, überlappungsgeschützte Aktualisierung
        // hält Status, Fehler, Warteschlangen und Verlauf daher nahezu live aktuell; die
        // manuelle Schaltfläche bleibt zusätzlich als sofortige Aktualisierung bestehen.
        _orchestrationRefreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        _orchestrationRefreshTimer.Tick += OnOrchestrationRefreshTimerTick;
        _orchestrationRefreshTimer.Start();
    }

    private async void OnOrchestrationRefreshTimerTick(object? sender, EventArgs e)
    {
        if (_disposed || !IsOrchestrationSectionVisible || _orchestrationRefreshInProgress)
            return;

        _orchestrationRefreshInProgress = true;
        try
        {
            await LoadOrchestrationDataAsync(_orchestrationRefreshCts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (_orchestrationRefreshCts.IsCancellationRequested || _disposed)
        {
            // Beenden der Ansicht: kein Fehler.
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Die automatische Orchestrierungsaktualisierung für Projekt {ProjektId} wurde übersprungen.", _projectId);
        }
        finally
        {
            _orchestrationRefreshInProgress = false;
        }
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        if (_projectId == Guid.Empty)
            return;

        IsLoading = true;
        ErrorMessage = null;

        try
        {
            Project = await _projectService.GetDetailAsync(_projectId, ct);
            var workItems = await _workItemService.GetByProjectAsync(_projectId, ct);
            WorkItems.Clear();
            foreach (var workItem in workItems)
                WorkItems.Add(workItem);
            UpdateWorkItemViews();

            if (Project != null)
            {
                ProjectName = Project.Name;
                ProjectDescription = Project.Description;
                SelectedRepository = Project.Repositories.FirstOrDefault();
                RepositoryConflictWarning = BuildRepositoryConflictWarning(Project);
            }

            // Die Backmerge-Option ist nicht kritisch: Steht der Einstellungsdienst nicht zur
            // Verfügung, bleibt sie schlicht verborgen statt das Laden des Projekts zu verhindern.
            try
            {
                using var settingsScope = _serviceProvider.CreateScope();
                var settings = settingsScope.ServiceProvider.GetRequiredService<AppSettingService>();
                _isBackmergeModeProjektbezogen = await settings.GetScmBackmergeModeAsync(ct) == ScmBackmergeMode.ProjectScoped;
                _isBackmergeAutoMergeEnabled = await settings.GetBackmergeProjectEnabledAsync(_projectId, ct);
                IsOrchestrationSectionVisible = await settings.GetScmProcessingModeAsync(ct) == ScmProcessingMode.SmartOrchestration;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Backmerge--Einstellungen für Projekt {ProjektId} konnten nicht geladen werden.", _projectId);
            }
            OnPropertyChanged(nameof(IsBackmergeAutoMergeEnabled));
            OnPropertyChanged(nameof(IsBackmergeOptionVisible));

            await LoadOrchestrationDataAsync(ct);
            await LoadOpenRequirementAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Laden des Projekts {ProjektId}.", _projectId);
            SetError(ex);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Baut den verständlichen Konflikthinweis für Repositories des Projekts mit
    /// unaufgelöster Mehrfachzuordnung. Der Hinweis benennt die betroffenen Repositories und den
    /// Auflösungsweg; bis zur Auflösung gelten sie als nicht eindeutig zugeordnet.</summary>
    private static string? BuildRepositoryConflictWarning(Project project)
    {
        var conflicted = project.Repositories.Where(r => r.UniquenessConflict).ToList();
        if (conflicted.Count == 0)
        {
            return null;
        }

        var names = string.Join(", ", conflicted.Select(r => $"'{r.RepositoryName}'"));
        return $"Mehrfachzuordnung aus einem älteren Datenbestand: {(conflicted.Count == 1 ? "Das Repository" : "Die Repositories")} {names} "
               + $"{(conflicted.Count == 1 ? "ist" : "sind")} zusätzlich mindestens einem anderen Projekt zugeordnet und "
               + "bis zur Auflösung nicht eindeutig zugeordnet — SCM-Ereignisse dieser Repositories werden nicht verarbeitet. "
               + "Lösen Sie den Konflikt, indem Sie die Zuordnung in allen bis auf ein Projekt entfernen.";
    }

    /// <summary>Lädt die kombinierte Orchestrierungs-Einsicht. Fehler dieses Zusatzbereichs
    /// werden inline gemeldet und verhindern nicht die Nutzung der übrigen Projektdaten.</summary>
    private async Task LoadOrchestrationDataAsync(CancellationToken ct)
    {
        if (!IsOrchestrationSectionVisible || _projectId == Guid.Empty)
        {
            OrchestrationTranscriptLines.Clear();
            OrchestrationUserPromptLines.Clear();
            OrchestrationAuditLines.Clear();
            return;
        }

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var insightService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationInsightService>();
            var userPromptService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationUserPromptService>();
            var insight = await insightService.GetAsync(_projectId, ct);
            var transcript = await insightService.ListTranscriptAsync(_projectId, ct: ct);
            var userPrompts = await userPromptService.ListAsync(_projectId, ct: ct);
            var audit = await insightService.ListAuditAsync(_projectId, OrchestrationAuditFilterText, ct: ct);

            ApplyOrchestrationInsight(insight);
            SyncLines(OrchestrationTranscriptLines, transcript.Select(FormatTranscriptEntry).ToList());
            SyncLines(OrchestrationUserPromptLines, userPrompts.Select(FormatUserPrompt).ToList());
            SyncLines(OrchestrationAuditLines, audit.Select(FormatAuditEntry).ToList());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Orchestrierungs-Einsicht für Projekt {ProjektId} konnte nicht geladen werden.", _projectId);
            OrchestrationOperationMessage = $"Der Orchestrierungsbereich konnte nicht geladen werden: {ex.Message}";
        }
    }

    /// <summary>Stellt die geheimnisfreie Plugin-Laufzeitzeile zusammen: fehlerhaft ohne
    /// Fehlerauszug — die Details stehen im Fehlerbereich darunter und werden hier nicht
    /// redundant wiederholt —, aktiv bei laufender Agentensession, bereit bei bestehendem
    /// Plugin-Kontext ohne aktive Session. Ohne jeden Plugin-Kontext bleibt die Zeile leer,
    /// statt eine falsche Plugin-Zuordnung vorzutäuschen.</summary>
    internal static string BuildPluginStatusText(ProjectOrchestrationInsight insight)
    {
        var displayName = insight.ActivePluginDisplayName
            ?? (insight.BoundSessionPluginId is not null || insight.PersistedSessionId is not null
                ? OrchestrationPluginDisplayNames.Resolve(insight.BoundSessionPluginId)
                : null);
        if (displayName is null)
            return string.Empty;

        var faulted = insight.PluginRuntimeState == OrchestrationPluginRuntimeState.Faulted
            || !string.IsNullOrWhiteSpace(insight.LastUnhandledError);
        if (faulted)
            return $"Plugin: {displayName} — fehlerhaft";

        return insight.PluginRuntimeState == OrchestrationPluginRuntimeState.Active
            ? $"Plugin: {displayName} — aktiv"
            : $"Plugin: {displayName} — bereit";
    }

    private void ApplyOrchestrationInsight(ProjectOrchestrationInsight insight)
    {
        var quarantined = insight.Quarantine is not null;
        var hasSession = !string.IsNullOrWhiteSpace(insight.RuntimeSessionId) || !string.IsNullOrWhiteSpace(insight.PersistedSessionId);
        var hasOpenError = !string.IsNullOrWhiteSpace(insight.LastUnhandledError) || !string.IsNullOrWhiteSpace(insight.LastUserPromptError);
        // Die Quarantäne hat in der Statushierarchie Vorrang vor jeder aus der persistierten
        // Session-Bindung errechenbaren Aktiv-/Bereit-Anzeige: Das Projekt ist von der
        // Orchestrierung ausgeschlossen, auch wenn die durable Bindung bewusst erhalten bleibt.
        OrchestrationStatusText = quarantined
            ? BuildQuarantineStatusText(insight.Quarantine!)
            : insight.ControlledCompletionRequested
            ? "Orchestrierungs-Sessions werden kontrolliert abgeschlossen — Sie müssen nichts tun."
            : hasOpenError
                ? "Fehlerhaft"
                : insight.IsPaused
                    ? "Pausiert"
                    : hasSession
                        ? "Aktiv"
                        : "Keine aktive Session";
        OrchestrationPluginStatusText = quarantined ? string.Empty : BuildPluginStatusText(insight);
        // Die Zwischenprompt-Annahme folgt exakt der Fachlogik des Dienstes: zustellfähig ist ein
        // Prompt nur mit bestehender Session oder laufendem Host, außerhalb des kontrollierten
        // Abschlusses und außerhalb der Quarantäne. Nur dann wird die Schaltfläche überhaupt
        // angeboten — sie verspricht eine Zustellung an die laufende Session.
        var promptDeliverable = !quarantined
            && !insight.ControlledCompletionRequested
            && hasSession;
        if (_intermediatePromptDeliverable != promptDeliverable)
        {
            _intermediatePromptDeliverable = promptDeliverable;
            RelayCommand.Refresh();
        }
        IntermediatePromptAvailabilityText = BuildIntermediatePromptAvailabilityText(
            promptDeliverable,
            quarantined,
            insight.ControlledCompletionRequested);
        OrchestrationUserToolingInventoryText = string.IsNullOrWhiteSpace(insight.UserToolingInventorySummary)
            ? null
            : "Ihre benutzerbezogene Devin-Konfiguration: " + insight.UserToolingInventorySummary;
        OrchestrationSessionText = insight.RuntimeSessionId ?? insight.PersistedSessionId ?? "—";
        OrchestrationActivityText = $"{insight.RuntimeActivity} — vorgehaltene Ereignisse: {insight.PendingEventCount}, wartende Zwischenprompts: {insight.PendingUserPromptCount}, in Verarbeitung: {insight.ProcessingUserPromptCount}";
        OrchestrationErrorText = BuildOpenOrchestrationErrorText(insight);
        OrchestrationErrorIsConfigurationBlocker = IsMissingRulebookFinding(insight);
        IsOrchestrationPaused = insight.IsPaused;
        IsSmartOrchestrationEnabled = insight.SmartOrchestrationEnabled;
        OrchestrationPauseText = insight.IsPaused
            ? insight.PausedUntilUtc.HasValue
                ? $"Pausiert bis {insight.PausedUntilUtc.Value.ToLocalTime():dd.MM.yyyy HH:mm:ss}"
                : "Unbefristet pausiert — neue Orchestrierungsschritte werden vorgehalten"
            : "Keine Pause";

        // Ein ungespeicherter Entwurf darf durch eine Statusaktualisierung nicht verworfen werden.
        if (OrchestrationPromptText == _orchestrationPromptOriginalText)
        {
            OrchestrationPromptText = insight.OrchestrationPrompt;
            _orchestrationPromptOriginalText = insight.OrchestrationPrompt;
        }
    }

    internal static string? BuildIntermediatePromptAvailabilityText(bool deliverable, bool quarantined, bool controlledCompletionRequested)
    {
        if (deliverable)
            return null;
        if (quarantined)
            return "Zwischenprompts sind derzeit nicht verfügbar: Die Beendigung der vorherigen Session ist noch nicht vollständig nachgewiesen. Die Prüfung läuft automatisch weiter.";
        if (controlledCompletionRequested)
            return "Zwischenprompts sind derzeit nicht verfügbar: Die vorhandene Session wird kontrolliert abgeschlossen. Nach dem nächsten Sessionstart können Sie wieder Zwischenprompts senden.";
        return "Zwischenprompts sind derzeit nicht verfügbar, weil für dieses Projekt keine Orchestrierungs-Session besteht. Sobald eine Session aktiv ist, können Sie hier zusätzliche Anweisungen senden.";
    }

    internal static string BuildQuarantineStatusText(ProjectOrchestrationQuarantineSnapshot quarantine)
    {
        var reason = quarantine.Outcome switch
        {
            "timeout-unresolved" => "die kontrollierte Beendigung konnte nicht rechtzeitig vollständig nachgewiesen werden",
            "failsafe-unproven" => "nach einem unerwarteten Laufzeitende konnte nicht vollständig nachgewiesen werden, dass keine Prozessreste verblieben sind",
            _ => "die vollständige Beendigung der früheren Session ist noch nicht nachgewiesen",
        };
        return $"Quarantäne seit {quarantine.SinceUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}: {reason}. "
            + "Zum Schutz vor doppelt laufenden Sessions ist dieses Projekt vorübergehend von der Orchestrierung ausgeschlossen. "
            + "Der Nachweis wird im Hintergrund automatisch wiederholt; Sie müssen nichts tun. "
            // Ehrlicher Ausweg statt falschem Dauerversprechen: Auf Systemen ohne nutzbare
            // OS-Prozessgruppen-Überwachung (kein Job Object) kann der degradierte Nachweis in
            // dieser Anwendungsinstanz grundsätzlich nie verlässlich werden — die Wiederholung
            // wäre dort aussichtslos. Die Sperre ist flüchtig und nicht evidence-gated gegenüber
            // dem kontrollierten Moduswechsel, daher benennt der Text beide realen Auswege.
            + "Sollte der Nachweis dauerhaft ausbleiben, können Sie die Sperre durch einen Wechsel des Verarbeitungsmodus in den Einstellungen oder einen Neustart der Anwendung aufheben.";
    }

    /// <summary>Liefert, ob der sichtbare Orchestrierungsbefund der behebbare
    /// DF-4-Konfigurationsblocker ist statt eines transitorischen Sessionfehlers. Steuert die
    /// weniger alarmierende Darstellung: Ein fehlendes Regelwerk ist ein behebbarer
    /// Konfigurationszustand ohne Datenverlust — kein Fehlverhalten der Anwendung.</summary>
    internal static bool IsMissingRulebookFinding(ProjectOrchestrationInsight insight)
        => string.Equals(insight.LastUnhandledError, ProjectOrchestrationService.MissingRulebookMessage, StringComparison.Ordinal);

    internal static string? BuildOpenOrchestrationErrorText(ProjectOrchestrationInsight insight)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(insight.LastUnhandledError))
        {
            if (IsMissingRulebookFinding(insight))
            {
                // Der DF-4-Befund ist ein behebbarer Konfigurationsblocker, kein transienter
                // Sessionfehler: Kein automatischer Neuaufbau und kein Pluginwechsel behebt ihn —
                // nur das Eintragen eines Prompts. Die Rahmung sagt das ausdrücklich und nimmt
                // mit dem durable-Erhalt-Hinweis die ungerechtfertigte Alarmwirkung heraus.
                lines.Add(
                    "Konfiguration erforderlich: Die smarte Orchestrierung benötigt Ihre fachlichen Bearbeitungsregeln — ohne Anweisung, wie mit eingehenden Ereignissen umzugehen ist, kann der Agent nicht sinnvoll arbeiten; ein implizites Standardverhalten gibt es bewusst nicht. "
                    + "Tragen Sie einen Text im Feld „Projektbezogener Orchestrierungs-Prompt“ weiter unten auf dieser Seite ein, oder hinterlegen Sie projektübergreifend einen globalen Orchestrierungs-Prompt in den Einstellungen (Abschnitt Smarte Orchestrierung). "
                    + "Bereits vorgehaltene Ereignisse bleiben erhalten und werden danach automatisch fortgesetzt — es geht nichts verloren.");
            }
            else
            {
                lines.Add(
                    "Sessionfehler: Ein Orchestrierungsschritt ist fehlgeschlagen. Die Session wird automatisch kontrolliert neu aufgebaut; durable vorgehaltene Ereignisse und Zwischenprompts gehen nicht verloren. "
                    + "Sie müssen nichts manuell wiederholen. Tritt der Fehler wiederholt auf, prüfen Sie das ausgewählte Orchestrierungs-Plugin und dessen Verbindung. "
                    + "Bleibt die automatische Verarbeitung dauerhaft unterbrochen, erscheint eine ausführliche Meldung mit weiteren Schritten unter „Einstellungen → Automatisierung → Aufgaben ausführen“. "
                    + $"Technische Ursache: {insight.LastUnhandledError}");
            }
        }
        if (!string.IsNullOrWhiteSpace(insight.LastUserPromptError))
        {
            lines.Add(
                "Zwischenprompt: Der letzte Zustellversuch wurde nicht eindeutig quittiert. Der Prompt bleibt vorgehalten und wird automatisch erneut zugestellt — bitte nicht erneut senden, solange er in der Warteschlange steht; sonst kann die Eingabe doppelt verarbeitet werden. "
                + $"Technische Ursache: {insight.LastUserPromptError}");
        }
        return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
    }

    private async Task SaveOrchestrationPromptAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
            await service.SetOrchestrationPromptAsync(_projectId, OrchestrationPromptText, ct);
            _orchestrationPromptOriginalText = OrchestrationPromptText;
            OrchestrationOperationMessage = "Der projektbezogene Orchestrierungs-Prompt wurde gespeichert. Er wird beim nächsten Sessionstart wirksam.";
            await LoadOrchestrationDataAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Projektbezogener Orchestrierungs-Prompt für Projekt {ProjektId} konnte nicht gespeichert werden.", _projectId);
            OrchestrationOperationMessage = ex.Message;
        }
    }

    private async Task ResetOrchestrationPromptAsync(CancellationToken ct)
    {
        OrchestrationPromptText = string.Empty;
        await SaveOrchestrationPromptAsync(ct);
        if (OrchestrationOperationMessage?.Contains("gespeichert", StringComparison.Ordinal) == true)
            OrchestrationOperationMessage = "Der projektbezogene Orchestrierungs-Prompt wurde zurückgesetzt; künftige Sessions starten ohne Zusatzprompt.";
    }

    private async Task SendIntermediatePromptAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationUserPromptService>();
            await service.EnqueueAsync(_projectId, IntermediatePromptText, ct);
            IntermediatePromptText = string.Empty;
            OrchestrationOperationMessage = "Der Zwischenprompt wurde durable vorgehalten und wird asynchron nach dem laufenden Turn zugestellt.";
            await LoadOrchestrationDataAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Zwischenprompt für Projekt {ProjektId} konnte nicht vorgehalten werden.", _projectId);
            OrchestrationOperationMessage = ex.Message;
        }
    }

    private async Task ToggleOrchestrationPauseAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
            var targetPaused = !IsOrchestrationPaused;
            await service.SetPausedAsync(_projectId, targetPaused, ct);
            _serviceProvider.GetRequiredService<ProjectOrchestrationSessionManager>().NotifyExistingHost(_projectId);
            OrchestrationOperationMessage = targetPaused
                ? "Die Orchestrierung wurde pausiert. Laufende Aufgaben bleiben unberührt; neue Schritte werden vorgehalten."
                : "Die Orchestrierungspause wurde beendet. Vorgehaltene Schritte werden nun sequenziert zugestellt.";
            await LoadOrchestrationDataAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Orchestrierungspause für Projekt {ProjektId} konnte nicht geändert werden.", _projectId);
            OrchestrationOperationMessage = ex.Message;
        }
    }

    private async Task ToggleSmartOrchestrationEnabledAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationService>();
            var targetEnabled = !IsSmartOrchestrationEnabled;
            await service.SetSmartOrchestrationEnabledAsync(_projectId, targetEnabled, ct);

            // Der Reaktivierungs-Wiederanstoß ist bewusst vom persistierenden Umschalten getrennt:
            // Schlägt nur er fehl, ist der Schalter dennoch wirksam geändert — die UI meldet dann
            // die Aktivierung mit einem Hinweis statt einer irreführenden Fehlermeldung.
            var continuationHint = string.Empty;
            if (targetEnabled)
            {
                try
                {
                    // Fortsetzung ohne Neustart: Während der Deaktivierung wurde weder ein Host
                    // erzeugt noch durable vorgehaltene Arbeit zugestellt; die Reaktivierung stößt
                    // die Fortsetzung daher gezielt über den normalen Ingest-Wiederanstoß an.
                    await _serviceProvider.GetRequiredService<ProjectOrchestrationSessionManager>().NotifyProjectReactivatedAsync(_projectId, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception reactivationException)
                {
                    _logger.LogWarning(reactivationException, "Der Wiederanstoß vorgehaltener Arbeit nach der Aktivierung der smarten Orchestrierung für Projekt {ProjektId} ist fehlgeschlagen; der Schalter selbst ist wirksam aktiviert.", _projectId);
                    continuationHint = " Hinweis: Die Fortsetzung vorgehaltener Arbeit konnte nicht sofort angestoßen werden — sie erfolgt spätestens beim nächsten eingehenden Ereignis oder Anwendungsneustart; ein erneutes Aus- und Einschalten stößt sie ebenfalls an.";
                }
            }

            OrchestrationOperationMessage = targetEnabled
                ? "Die smarte Orchestrierung wurde für dieses Projekt aktiviert. Vorgehaltene und neue Ereignisse werden nun verarbeitet." + continuationHint
                : "Die smarte Orchestrierung wurde für dieses Projekt deaktiviert. Die automatische Verarbeitung ist ausgeschaltet: Neu eingehende Ereignisse werden endgültig abgelehnt und nicht nachgeholt (im Audit nachvollziehbar); bereits vorgehaltene bleiben erhalten und werden erst nach einer erneuten Aktivierung fortgesetzt.";
            await LoadOrchestrationDataAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Schalter der smarten Orchestrierung für Projekt {ProjektId} konnte nicht geändert werden.", _projectId);
            OrchestrationOperationMessage = ex.Message;
        }
    }

    private async Task RefreshOrchestrationAsync(CancellationToken ct)
    {
        OrchestrationOperationMessage = null;
        await LoadOrchestrationDataAsync(ct);
    }

    /// <summary>Aktualisiert eine chronologische Zeilenliste inkrementell statt blind zu ersetzen:
    /// Ein unveränderter Stand erzeugt keinerlei Collection-Änderung (Scrollposition und Markierung
    /// bleiben erhalten); neu angehängte Einträge werden gezielt angehängt; bei gleicher Länge werden
    /// nur tatsächlich geänderte Zeilen einzeln ersetzt (z. B. Statusfortschreibung eines
    /// Zwischenprompts). Nur wenn die Menge strukturell nicht mehr append-only ist — etwa nach einer
    /// Filteränderung oder einer Kürzung am Anfang — wird vollständig neu befüllt.</summary>
    internal static void SyncLines(ObservableCollection<string> target, IReadOnlyList<string> lines)
    {
        // Append-only-Fall: Die bestehenden Zeilen sind ein exaktes Präfix des neuen Stands.
        // Gleiche Länge bedeutet hier „kein neuer Eintrag" — es ändert sich gar nichts.
        if (target.Count <= lines.Count)
        {
            var isPrefix = true;
            for (var i = 0; i < target.Count; i++)
            {
                if (!string.Equals(target[i], lines[i], StringComparison.Ordinal))
                {
                    isPrefix = false;
                    break;
                }
            }
            if (isPrefix)
            {
                for (var i = target.Count; i < lines.Count; i++)
                    target.Add(lines[i]);
                return;
            }
        }

        // Gleiche Länge ohne Präfix: einzelne inhaltliche Fortschreibungen werden gezielt
        // ersetzt, statt die gesamte Ansicht zurückzusetzen.
        if (target.Count == lines.Count)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (!string.Equals(target[i], lines[i], StringComparison.Ordinal))
                    target[i] = lines[i];
            }
            return;
        }

        // Strukturell veränderte Menge (Filterwechsel, Kürzung am Anfang): erst hier ist der
        // vollständige Austausch die ehrliche Abbildung des neuen Stands.
        target.Clear();
        foreach (var line in lines)
            target.Add(line);
    }

    internal static string FormatTranscriptEntry(ProjectOrchestrationTranscriptEntry entry)
    {
        var type = entry.EntryType switch
        {
            "agent" => "Agent",
            "thought" => "Überlegung",
            "tool" => "Werkzeug",
            "plan" => "Plan",
            "system" => "System",
            "user" => "Anwender",
            "event-batch" => "Ereignisbatch",
            "error" => "Fehler",
            _ => entry.EntryType,
        };
        // Die Batch-Kennung steht wie in der Audit-Einsicht abgesetzt und gekürzt in einer
        // eigenen Detailzeile statt in der Primärzeile: Die visuelle Korrelation beider
        // Ansichten über das gemeinsame Präfix bleibt erhalten, ohne die Kopfzeile mit
        // technischen Kennungen zu überladen.
        var batch = entry.BatchId.HasValue ? $"\nTechnische Kennung: Batch {ShortenTechnicalId(entry.BatchId.Value.ToString())}" : string.Empty;
        return $"[{entry.TimestampUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}] {type}\n{entry.Text}{batch}";
    }

    private static string FormatUserPrompt(ProjectOrchestrationUserPrompt prompt)
    {
        var status = prompt.Status switch
        {
            ProjectOrchestrationUserPromptStatus.Pending => "vorgehalten",
            ProjectOrchestrationUserPromptStatus.Processing => "in Zustellung",
            ProjectOrchestrationUserPromptStatus.Completed => "zugestellt",
            _ => prompt.Status.ToString(),
        };
        var error = string.IsNullOrWhiteSpace(prompt.DeliveryError) ? string.Empty : $" — {prompt.DeliveryError}";
        return $"[{prompt.CreatedUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}] {status} (Versuche: {prompt.AttemptCount}){error}\n{prompt.PromptText}";
    }

    internal static string FormatAuditEntry(ProjectOrchestrationAuditEntry entry)
    {
        var error = string.IsNullOrWhiteSpace(entry.ErrorCode) ? string.Empty : $" — Fehlercode {entry.ErrorCode}";
        var tool = FormatAuditToolName(entry.ToolName);
        var outcome = FormatAuditOutcome(entry.Outcome);
        // Die technischen Kennungen sind für die sachliche Einordnung der Primärzeile bedeutungslos
        // und stehen daher abgesetzt und gekürzt in einer eigenen Detailzeile; die vollständige
        // Filterbarkeit über Batch-/Korrelationsbezüge bleibt serverseitig unverändert erhalten.
        var technicalDetail = entry.BatchId.HasValue
            ? $"Technische Kennungen: Batch {ShortenTechnicalId(entry.BatchId.Value.ToString())} — Vorgang {ShortenTechnicalId(entry.CorrelationId)}"
            : $"Technische Kennung: Vorgang {ShortenTechnicalId(entry.CorrelationId)}";
        return $"[{entry.TimestampUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}] {tool}: {outcome}{error}\nRepository: {entry.CanonicalRepositoryAddress}\n{technicalDetail}";
    }

    private static string ShortenTechnicalId(string id)
        => id.Length <= 8 ? id : id[..8] + "…";

    // Die deutschen Anzeigenamen kommen aus der einzigen verbindlichen Quelle
    // (ProjectOrchestrationAuditDisplayNames): Nur so findet der Auditfilter dieselben
    // übersetzten Begriffe, die hier angezeigt werden.
    private static string FormatAuditToolName(string toolName)
        => ProjectOrchestrationAuditDisplayNames.FormatToolName(toolName);

    private static string FormatAuditOutcome(string outcome)
        => ProjectOrchestrationAuditDisplayNames.FormatOutcome(outcome);

    private async Task CreateWorkItemAsync(CancellationToken ct)
    {
        if (_projectId == Guid.Empty)
            return;

        try
        {
            var workItem = await _workItemService.CreateAsync(
                _projectId,
                "Neue Aufgabe",
                string.Empty,
                SelectedRepository?.Id,
                ct);

            WorkItems.Add(workItem);
            UpdateWorkItemViews();

            OpenWorkItem(workItem.Id);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Erstellen einer Aufgabe.");
            SetError(ex);
        }
    }

    private async Task SaveProjectAsync(CancellationToken ct)
    {
        try
        {
            if (_projectId == Guid.Empty)
            {
                await _projectService.CreateAsync(ProjectName.Trim(), ProjectDescription?.Trim(), ct);
                try
                {
                    await (RefreshProjectListCallback?.Invoke() ?? Task.CompletedTask);
                }
                catch (Exception callbackEx)
                {
                    _logger.LogError(callbackEx, "Fehler im RefreshProjectListCallback nach Projekterstellung.");
                }
                BackAction?.Invoke();
            }
            else
            {
                await _projectService.UpdateAsync(_projectId, ProjectName.Trim(), ProjectDescription?.Trim(), ct);
                try
                {
                    await (RefreshProjectListCallback?.Invoke() ?? Task.CompletedTask);
                }
                catch (Exception callbackEx)
                {
                    _logger.LogError(callbackEx, "Fehler im RefreshProjectListCallback nach Projektaktualisierung.");
                }
                await LoadAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Speichern des Projekts {ProjektId}.", _projectId);
            SetError(ex);
        }
    }

    private async Task DeleteProjectAsync(CancellationToken ct)
    {
        if (_projectId == Guid.Empty)
            return;

        if (!_dialogService.ConfirmDialog("Soll das Projekt wirklich gelöscht werden?", "Löschen bestätigen"))
            return;

        try
        {
            await _projectService.DeleteAsync(_projectId, ct);
            try
            {
                await (RefreshProjectListCallback?.Invoke() ?? Task.CompletedTask);
            }
            catch (Exception callbackEx)
            {
                _logger.LogError(callbackEx, "Fehler im RefreshProjectListCallback nach Projektlöschung.");
            }
            BackAction?.Invoke();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Löschen des Projekts {ProjektId}.", _projectId);
            SetError(ex);
        }
    }

    private async Task AssignRepositoryAsync(CancellationToken ct)
    {
        if (_projectId == Guid.Empty)
            return;

        try
        {
            var vm = _serviceProvider.GetRequiredService<RepositoryAssignViewModel>();
            await vm.LoadAsync(ct);
            var confirmed = _dialogService.RepositoryAssignDialog(vm);

            if (_disposed || ct.IsCancellationRequested)
                return;

            if (confirmed && vm.SelectedRepository is { } repo && vm.SelectedScmPlugin is { } scmPlugin)
            {
                var gitRepository = await _projectService.AddRepositoryAsync(
                    _projectId,
                    scmPlugin.PluginPrefix,
                    repo.Url,
                    repo.Name,
                    vm.DefaultSourceBranchName,
                    ct);

                await _projectService.SaveRepositoryWorkingDirectoryAsync(gitRepository.Id, vm.SelectedWorkingDirectory, ct);

                if (!_disposed && !ct.IsCancellationRequested)
                    await LoadAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Zuweisen des Repositories.");
            SetError(ex);
        }
    }

    private void OpenRepository()
    {
        if (_selectedRepository == null)
            return;

        try
        {
            var url = _selectedRepository.RepositoryUrl;
            if (!string.IsNullOrWhiteSpace(url))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Öffnen der Repository-URL.");
            SetError(ex);
        }
    }

    /// <summary>Entfernt die Zuordnung des ausgewählten Repositories zu diesem Projekt nach
    /// Rückbestätigung. Dies ist der Auflösungsweg für Mehrfachzuordnungs-Konflikte: Nach dem
    /// Entfernen wird die Konfliktmarkierung service-seitig neu bewertet.</summary>
    private async Task RemoveRepositoryAssignmentAsync(CancellationToken ct)
    {
        if (_selectedRepository == null)
            return;

        var repository = _selectedRepository;
        if (!_dialogService.ConfirmDialog(
                $"Soll die Zuordnung des Repositorys '{repository.RepositoryName}' zu diesem Projekt wirklich entfernt werden? Das Repository selbst bleibt bestehen.",
                "Zuordnung entfernen"))
            return;

        try
        {
            await _projectService.RemoveRepositoryAsync(repository.Id, ct);
            if (!_disposed && !ct.IsCancellationRequested)
                await LoadAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Entfernen der Repository-Zuordnung {RepositoryId}.", repository.Id);
            SetError(ex);
        }
    }

    private async Task WorkingDirectoryEditAsync(CancellationToken ct)
    {
        if (_selectedRepository == null)
            return;

        var repository = _selectedRepository;

        try
        {
            var gitPlugin = _pluginManager.GetSourceCodeManagementPlugins()
                .FirstOrDefault(p => string.Equals(p.PluginPrefix, repository.PluginType, StringComparison.OrdinalIgnoreCase));

            var vm = _serviceProvider.GetRequiredService<WorkingDirectoryEditViewModel>();
            await vm.LoadAsync(gitPlugin, repository.RepositoryUrl, repository.StartConfiguration?.WorkingDirectoryRelativePath, ct);

            var confirmed = _dialogService.WorkingDirectoryEditDialog(vm);

            if (_disposed || ct.IsCancellationRequested)
                return;

            if (confirmed)
            {
                await _projectService.SaveRepositoryWorkingDirectoryAsync(repository.Id, vm.SelectedWorkingDirectory, ct);

                if (!_disposed && !ct.IsCancellationRequested)
                    await LoadAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Bearbeiten des Arbeitsverzeichnisses für Repository {RepositoryId}.", repository.Id);
            SetError(ex);
        }
    }

    private async Task EditSourceBranchAsync(CancellationToken ct)
    {
        if (_selectedRepository == null)
            return;

        var repository = _selectedRepository;
        _sourceBranchNameBeforeEdit = SelectedRepositorySourceBranchName;
        SourceBranchInputError = null;
        IsEditingSourceBranch = true;
        IsLoadingSourceBranchesForEdit = true;

        try
        {
            var gitPlugin = _pluginManager.GetSourceCodeManagementPlugins()
                .FirstOrDefault(p => string.Equals(p.PluginPrefix, repository.PluginType, StringComparison.OrdinalIgnoreCase));

            AvailableSourceBranchesForEdit.Clear();

            if (gitPlugin != null)
            {
                var branches = await gitPlugin.GetRemoteBranchesAsync(repository.RepositoryUrl, ct);
                foreach (var branch in branches.OrderBy(b => b, StringComparer.OrdinalIgnoreCase))
                    AvailableSourceBranchesForEdit.Add(branch);
            }

            IsEditingSourceBranchManualInput = AvailableSourceBranchesForEdit.Count == 0;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Laden der verfügbaren Branches für Repository {RepositoryId}.", repository.Id);
            IsEditingSourceBranchManualInput = true;
        }
        finally
        {
            IsLoadingSourceBranchesForEdit = false;
        }
    }

    private async Task SaveSourceBranchAsync(CancellationToken ct)
    {
        if (_selectedRepository == null)
            return;

        if (!ValidateSourceBranchInput())
            return;

        var repository = _selectedRepository;

        try
        {
            var normalized = string.IsNullOrWhiteSpace(SelectedRepositorySourceBranchName)
                ? null
                : SelectedRepositorySourceBranchName.Trim();

            var updatedRepository = await _projectService.UpdateRepositorySourceBranchAsync(repository.Id, normalized, ct);

            repository.DefaultSourceBranchName = updatedRepository.DefaultSourceBranchName;
            SelectedRepositorySourceBranchName = updatedRepository.DefaultSourceBranchName;
            SourceBranchInputError = null;
            IsEditingSourceBranch = false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Speichern des Basis-Branches für Repository {RepositoryId}.", repository.Id);
            SourceBranchInputError = ex.Message;
        }
    }

    /// <summary>Persistiert die projektbezogene Backmerge-Freigabe sofort beim Umschalten der Option.</summary>
    private async Task SaveBackmergeActiveAsync(bool active)
    {
        if (_projectId == Guid.Empty)
            return;

        using var scope = _serviceProvider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppSettingService>()
            .SetBackmergeProjectEnabledAsync(_projectId, active, CancellationToken.None);
    }

    private void CancelSourceBranchEdit()
    {
        SelectedRepositorySourceBranchName = _sourceBranchNameBeforeEdit;
        SourceBranchInputError = null;
        IsEditingSourceBranch = false;
    }

    private bool ValidateSourceBranchInput()
    {
        var isValid = SourceBranchInputValidator.Validate(SelectedRepositorySourceBranchName, AvailableSourceBranchesForEdit, out var error);
        SourceBranchInputError = error;
        return isValid;
    }

    private async Task LoadInitializationScriptSuggestionsAsync(Guid repositoryId, CancellationToken ct)
    {
        var repository = Project?.Repositories.FirstOrDefault(r => r.Id == repositoryId);
        if (repository == null)
            return;

        _initializationScriptBeforeEdit = SelectedInitializationScript;
        IsEditingInitializationScript = true;
        InitializationScriptLoadingFailed = null;
        InitializationScriptSuggestions.Clear();

        var gitPlugin = _pluginManager.GetSourceCodeManagementPlugins()
            .FirstOrDefault(p => string.Equals(p.PluginPrefix, repository.PluginType, StringComparison.OrdinalIgnoreCase));

        if (gitPlugin == null || _directoryStructureService == null || string.IsNullOrWhiteSpace(repository.RepositoryUrl))
        {
            InitializationScriptLoadingFailed = true;
            return;
        }

        var result = await _directoryStructureService.GetFileLoadResultAsync(gitPlugin, repository.RepositoryUrl, ct, repository.DefaultSourceBranchName);
        ct.ThrowIfCancellationRequested();

        if (result.Status != RepositoryStructureLoadStatus.Success)
        {
            InitializationScriptLoadingFailed = true;
            return;
        }

        foreach (var entry in result.Entries
            .Where(entry => IsExecutableFile(entry.Path))
            .OrderBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase))
        {
            InitializationScriptSuggestions.Add(entry.Path);
        }

        InitializationScriptLoadingFailed = false;
    }

    private async Task SaveInitializationScriptAsync(CancellationToken ct)
    {
        if (_selectedRepository == null)
            return;

        var repository = _selectedRepository;

        try
        {
            var normalized = string.IsNullOrWhiteSpace(SelectedInitializationScript)
                ? null
                : SelectedInitializationScript.Trim();

            var updatedConfiguration = await _projectService.SaveRepositoryInitializationScriptAsync(repository.Id, normalized, ct);

            repository.InitializationConfiguration = updatedConfiguration;
            SelectedInitializationScript = updatedConfiguration?.InitializationScriptRelativePath;
            IsEditingInitializationScript = false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Speichern des Initialisierungsskripts für Repository {RepositoryId}.", repository.Id);
            SetError(ex);
        }
    }

    private void CancelInitializationScriptEdit()
    {
        SelectedInitializationScript = _initializationScriptBeforeEdit;
        IsEditingInitializationScript = false;
    }

    private static bool IsExecutableFile(string path)
    {
        var extension = Path.GetExtension(path);
        return extension is ".ps1" or ".cmd" or ".bat" or ".sh" or ".exe";
    }

    private bool FilterInitializationScriptSuggestion(object item)
    {
        if (string.IsNullOrWhiteSpace(SelectedInitializationScript))
            return true;

        return item is string path && path.Contains(SelectedInitializationScript, StringComparison.OrdinalIgnoreCase);
    }

    private void OpenWorkItem(Guid id)
    {
        var vm = _serviceProvider.GetRequiredService<TaskDetailViewModel>();
        vm.BackAction = () => NavigateBackToProjectCallback?.Invoke();
        _currentWorkItemId = id;
        vm.RefreshWorkItemListCallback = ReloadWorkItemsListAsync;
        NavigateToTaskViewCallback?.Invoke(vm);
        vm.WorkItemId = id;
    }

    private async Task ReloadWorkItemsListAsync()
    {
        var updates = await _workItemService.GetByIdAsync(_currentWorkItemId);
        if (updates is null)
            return;

        ReplaceOrAddWorkItem(updates);
        UpdateWorkItemViews();
    }

    private void ReplaceOrAddWorkItem(WorkItem workItem)
    {
        for (var i = 0; i < WorkItems.Count; i++)
        {
            if (WorkItems[i].Id == workItem.Id)
            {
                WorkItems[i] = workItem;
                return;
            }
        }
        WorkItems.Add(workItem);
    }

    private void UpdateWorkItemViews()
    {
        FilteredWorkItems.Clear();
        var source = _workItemsFilter switch
        {
            WorkItemFilterType.Active => WorkItems.Where(a => a.Status != WorkItemStatus.Archived),
            WorkItemFilterType.Archived => WorkItems.Where(a => a.Status == WorkItemStatus.Archived),
            _ => WorkItems
        };
        foreach (var workItem in source)
            FilteredWorkItems.Add(workItem);

        NotFinishedWorkItems.Clear();
        FinishedWorkItems.Clear();
        foreach (var workItem in WorkItems)
        {
            switch (workItem.Status)
            {
                case WorkItemStatus.New:
                case WorkItemStatus.Started:
                case WorkItemStatus.Waiting:
                    NotFinishedWorkItems.Add(workItem);
                    break;
                case WorkItemStatus.Completed:
                    FinishedWorkItems.Add(workItem);
                    break;
            }
        }
    }

    private async Task LoadOpenRequirementAsync(CancellationToken ct)
    {
        var repository = _selectedRepository;
        if (repository == null)
            return;

        var scmPlugins = _pluginManager.GetSourceCodeManagementPlugins();
        var gitPlugin = scmPlugins
            .FirstOrDefault(p => string.Equals(p.PluginPrefix, repository.PluginType, StringComparison.OrdinalIgnoreCase));
        if (gitPlugin == null)
            return;

        IsLoadingIssues = true;
        OpenRequirement.Clear();
        IssueSuggestions.Clear();

        try
        {
            var readyConvertedNumbers = WorkItems
                .Where(a => a.IssueReference?.IssueNumber != null)
                .Select(a => a.IssueReference!.IssueNumber!.Value)
                .ToHashSet();
            var readyConvertedAlerts = WorkItems
                .Where(a => !string.IsNullOrWhiteSpace(a.AlertReference?.SourceKey))
                .Select(a => a.AlertReference!.SourceKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var repositoryContext = new ScmRepositoryContext(
                repository.Id,
                repository.PluginType,
                string.IsNullOrWhiteSpace(repository.RepositoryName) ? repository.RepositoryUrl : repository.RepositoryName);

            var issues = await gitPlugin.GetIssuesAsync(repository.RepositoryUrl, ct);
            foreach (var issue in issues)
            {
                if (!readyConvertedNumbers.Contains(issue.Number))
                {
                    IssueSuggestions.Add(issue);
                    OpenRequirement.Add(ScmRequirement.FromIssue(issue, repositoryContext));
                }
            }

            var pullRequests = await gitPlugin.GetOpenPullRequestsAsync(repository.RepositoryUrl, ct);
            foreach (var pullRequest in pullRequests)
            {
                var repositoryId = pullRequest.RepositoryId ?? repositoryContext.RepositoryId;
                if (!PullRequestRepositoryId.TryNormalize(pullRequest.Provider, repositoryId, out var normalizedRepositoryId))
                    continue;

                var alreadyLinked = await _workItemService.IsPullRequestLinkedAsync(
                    pullRequest.Provider,
                    normalizedRepositoryId,
                    pullRequest.Number,
                    ct);
                if (!alreadyLinked)
                {
                    OpenRequirement.Add(ScmRequirement.FromPullRequest(
                        pullRequest with { RepositoryId = normalizedRepositoryId },
                        new ScmRepositoryContext(repositoryContext.GitRepositoryId, repositoryContext.PluginPrefix, normalizedRepositoryId)));
                }
            }

            if (gitPlugin is IScmAlertProvider alertProvider)
            {
                var alerts = await alertProvider.GetAlertsAsync(repository.RepositoryUrl, ct);
                foreach (var alert in alerts)
                {
                    if (!readyConvertedAlerts.Contains(alert.SourceKey))
                    {
                        OpenRequirement.Add(ScmRequirement.FromAlert(alert));
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Laden der Issues für Repository {RepositoryUrl}.", repository.RepositoryUrl);
        }
        finally
        {
            IsLoadingIssues = false;
        }
    }

    private async Task CreateWorkItemFromRequirementAsync(ScmRequirement? requirement, CancellationToken ct)
    {
        if (requirement == null)
            return;

        if (requirement.Kind == ScmRequirementKind.Issue)
        {
            await CreateWorkItemFromIssueAsync(requirement.Issue, ct);
            return;
        }

        if (requirement.Kind == ScmRequirementKind.PullRequest)
        {
            await CreateWorkItemFromPullRequestAsync(requirement, ct);
            return;
        }

        await CreateWorkItemFromAlertAsync(requirement, ct);
    }

    private async Task CreateWorkItemFromPullRequestAsync(ScmRequirement requirement, CancellationToken ct)
    {
        var pullRequest = requirement.PullRequest;
        var repositoryContext = requirement.RepositoryContext;
        if (pullRequest == null || repositoryContext == null || _projectId == Guid.Empty)
            return;

        if (!_dialogService.ConfirmDialog(
                $"Pull Request '{pullRequest.Title}' als Review-Aufgabe erstellen?",
                "Pull Request konvertieren"))
            return;

        try
        {
            var workItem = await _workItemService.CreateFromPullRequestAsync(
                _projectId,
                pullRequest,
                repositoryContext,
                ct);

            var toRemove = OpenRequirement.FirstOrDefault(a =>
                a.Kind == ScmRequirementKind.PullRequest
                && a.PullRequest?.Provider == pullRequest.Provider
                && a.PullRequest?.Number == pullRequest.Number
                && string.Equals(a.RepositoryContext?.RepositoryId, repositoryContext.RepositoryId, StringComparison.OrdinalIgnoreCase));
            if (toRemove != null)
                OpenRequirement.Remove(toRemove);

            WorkItems.Add(workItem);
            UpdateWorkItemViews();
            OpenWorkItem(workItem.Id);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Erstellen einer Aufgabe aus Pull Request #{PullRequestNumber}.", pullRequest.Number);
            SetError(ex);
        }
    }

    private async Task CreateWorkItemFromIssueAsync(Issue? issue, CancellationToken ct)
    {
        if (issue == null || _projectId == Guid.Empty)
            return;

        if (!_dialogService.ConfirmDialog(
                $"Issue '{issue.Title}' als Aufgabe erstellen?",
                "Issue konvertieren"))
            return;

        try
        {
            var workItem = await _workItemService.CreateFromIssueAsync(
                _projectId,
                issue,
                _selectedRepository?.Id,
                ct);

            var toRemove = IssueSuggestions.FirstOrDefault(i => i.Number == issue.Number);
            if (toRemove != null)
                IssueSuggestions.Remove(toRemove);
            var requirement = OpenRequirement.FirstOrDefault(a => a.Kind == ScmRequirementKind.Issue && a.Issue?.Number == issue.Number);
            if (requirement != null)
                OpenRequirement.Remove(requirement);

            WorkItems.Add(workItem);
            UpdateWorkItemViews();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Erstellen einer Aufgabe aus Issue #{IssueNumber}.", issue.Number);
            SetError(ex);
        }
    }

    private async Task CreateWorkItemFromAlertAsync(ScmRequirement requirement, CancellationToken ct)
    {
        var alert = requirement.Alert;
        if (alert == null || _projectId == Guid.Empty || _selectedRepository == null)
            return;

        if (!_dialogService.ConfirmDialog(
                $"Alert '{alert.Title}' als GitHub-Issue und Aufgabe erstellen?",
                "Alert konvertieren"))
            return;

        var conversionRegistered = false;

        try
        {
            conversionRegistered = _runningAlertConversion.Add(alert.SourceKey);
            if (!conversionRegistered)
                return;

            var existing = await _workItemService.GetByAlertSourceKeyAsync(alert.SourceKey, ct);
            if (existing != null)
            {
                RemoveOpenRequirement(alert.SourceKey);
                ReplaceOrAddWorkItem(existing);
                UpdateWorkItemViews();
                return;
            }

            var gitPlugin = _pluginManager.GetSourceCodeManagementPlugins()
                .FirstOrDefault(p => string.Equals(p.PluginPrefix, _selectedRepository.PluginType, StringComparison.OrdinalIgnoreCase));

            if (gitPlugin is not IIssueCreateProvider issueCreateProvider)
            {
                ErrorMessage = "Das ausgewählte SCM-Plugin kann keine Issues erstellen.";
                return;
            }

            if (!await issueCreateProvider.CanCreateIssueAsync(_selectedRepository.RepositoryUrl, ct))
            {
                ErrorMessage = "Für dieses Repository kann kein GitHub-Issue erstellt werden.";
                return;
            }

            var request = AlertIssueCreateMapping.BuildIssueCreateRequest(alert);
            var createdIssueResult = await issueCreateProvider.CreateIssueAsync(_selectedRepository.RepositoryUrl, request, ct);
            if (!createdIssueResult.IsSuccess || createdIssueResult.Issue == null)
            {
                ErrorMessage = createdIssueResult.ErrorMessage ?? "GitHub-Issue konnte nicht erstellt werden.";
                return;
            }

            var workItem = await _workItemService.CreateFromAlertAsync(
                _projectId,
                alert,
                createdIssueResult.Issue,
                _selectedRepository.Id,
                _selectedRepository.PluginType,
                _selectedRepository.RepositoryUrl,
                ct);

            RemoveOpenRequirement(alert.SourceKey);

            ReplaceOrAddWorkItem(workItem);
            UpdateWorkItemViews();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Erstellen einer Aufgabe aus Alert {SourceKey}.", alert.SourceKey);
            SetError(ex);
        }
        finally
        {
            if (conversionRegistered)
                _runningAlertConversion.Remove(alert.SourceKey);
        }
    }

    private void RemoveOpenRequirement(string sourceKey)
    {
        var toRemove = OpenRequirement.FirstOrDefault(a => string.Equals(a.SourceKey, sourceKey, StringComparison.OrdinalIgnoreCase));
        if (toRemove != null)
            OpenRequirement.Remove(toRemove);
    }

    private void UpdateCanLoadIssues()
    {
        LoadCanRequirement = _selectedRepository != null
            && _pluginManager.GetSourceCodeManagementPlugins()
                .Any(p => string.Equals(p.PluginPrefix, _selectedRepository.PluginType, StringComparison.OrdinalIgnoreCase));
    }

    private void SetError(Exception ex) => SetError(ref _errorMessage, nameof(ErrorMessage), ex);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _orchestrationRefreshTimer.Stop();
        _orchestrationRefreshTimer.Tick -= OnOrchestrationRefreshTimerTick;
        _orchestrationRefreshCts.Cancel();
        _orchestrationRefreshCts.Dispose();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
    }
}
