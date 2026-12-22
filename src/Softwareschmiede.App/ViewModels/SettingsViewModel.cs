using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.App.Services;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Application.Services.Updates;
using Softwareschmiede.Domain.Entities;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.Domain.ValueObjects;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Infrastructure.Orchestration;
using System.Threading;
using System.Windows.Input;

namespace Softwareschmiede.App.ViewModels;

/// <summary>ViewModel für die Einstellungsseite.</summary>
public sealed class SettingsViewModel : ViewModelBase, IDisposable
{
    private const string CodexPluginPrefix = "Softwareschmiede.Codex";
    private const string GitHubPluginPrefix = "Softwareschmiede.GitHub";
    private const string GitHubAgentTokenFieldKey = "AgentToken";
    private const string CommandLineParameterKey = "CommandLineParameters";
    private const string ParallelLimitGroupName = "Ausführungsbegrenzung";

    // Windows-Umgebungsvariablen haben die Form %NAME%. Nach der Expansion verbleibende Vorkommen
    // sind nicht auflösbar; sie werden als Fehler statt als literaler Verzeichnisname interpretiert,
    // weil beides Zeichen-für-Zeichen ununterscheidbar ist und ein Tippfehler sonst still ein reales
    // "%NAME%"-Verzeichnis erzeugen würde. Der Variablenname ist nicht auf Wortzeichen beschränkt —
    // bereits die Standardvariable %ProgramFiles(x86)% enthält Klammern; erkannt wird daher jedes
    // vollständige Prozent-Paar. Einzelne Prozentzeichen ohne schließendes Paar (z. B. „100%" oder
    // „C:\50% Rabatt\daten.db") erzeugen keinen Treffer und bleiben zulässig.
    private static readonly Regex UnexpandedEnvironmentVariablePattern = new(
        @"%[^%]+%",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Host-seitig deklariertes Limit-Feld für KI-Plugins; persistiert über
    /// <see cref="ScmEventExecutionLimitService.PluginLimitKey(string)"/> in <see cref="AppSettingService"/>,
    /// nicht über den pluginseitigen Credential Store.</summary>
    private static readonly PluginSettingField HostParallelLimitField = new(
        "ParallelLimit",
        "Maximale parallele Ausführungen",
        PluginSettingFieldType.Integer,
        Placeholder: "unbegrenzt",
        Description: "Ganzzahl ≥ 1; leer = unbegrenzt. Begrenzt die laufenden CLI-Ausführungen dieses KI-Plugins zusätzlich zum globalen Limit in „Aufgaben ausführen“.");

    private readonly AppSettingService _settingService;
    private readonly WorkingDirectorySettingsService _workingDirectoryService;
    private readonly DarkModeService _darkModeService;
    private readonly IPluginManager _pluginManager;
    private readonly PluginActivationService _pluginActivationService;
    private readonly PluginSettingsService _pluginSettingsService;
    private readonly PromptTemplateService _promptTemplatesService;
    private readonly ProjectService _projectService;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly IDialogService _dialogService;
    private readonly IServiceProvider _serviceProvider;
    private readonly RemoteStatusConnectionInfo _remoteStatusInfo;
    private readonly ICredentialStore _credentialStore;
    private readonly IDatabasePathConfigurationService _databasePathConfigurationService;
    private readonly IDatabasePathSwitchService _databasePathSwitchService;
    private readonly IApplicationRestartService _applicationRestartService;
    private readonly IGitHubAppAdminService? _gitHubAppAdminService;
    private readonly ScmProcessingModeService? _processingModeService;
    private readonly OrchestrationPromptService? _orchestrationPromptService;
    private readonly IOrchestrationPluginCertificationService? _orchestrationPluginCertificationService;
    private readonly SmartOrchestrationRuntimeStatus? _smartOrchestrationRuntimeStatus;
    private readonly List<Guid> _deletedPromptTemplatesIds = [];

    private string? _workingDirectory;
    private string _designMode;
    private string? _defaultAiPlugin;
    private IGitPlugin? _defaultScmPlugin;
    private NotificationMode _notificationMode;
    private bool _isLoading;
    private string? _errorMessage;
    private string? _successMessage;
    private PluginActivationEntry? _selectedPlugin;
    private IReadOnlyList<PluginSettingGroupEntry> _selectedPluginSettings = [];
    private bool _isScmAiPluginContentVisible;
    private bool _isIdePluginContentVisible;
    private List<string> _idePluginOrder = [];
    private PluginActivationEntry? _selectedIdePlugin;
    private IReadOnlyList<PluginSettingGroupEntry>? _selectedIdePluginSettings;
    private bool _isScmMonitoringEnabled = true;
    private bool _isScmTaskCompletionEnabled = true;
    private string _scmTaskCompletionWaitMinutes = AppSettingService.ScmTaskCompletionDefaultWaitMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private string _scmTriggerKeyword = ScmEventValidationService.DefaultTriggerKeyword;
    private string _scmDelayKeyword = ScmDelayDirective.DefaultDelayKeyword;
    private string _maxParallelExecutions = string.Empty;
    private bool _isIssuePreparationEnabled;
    private bool _isIssuePreparationCommentEnabled = true;
    private IssuePreparationAiPluginOption? _selectedIssuePreparationAiPlugin;
    private readonly Dictionary<string, string?> _aiPluginParallelLimit = new(StringComparer.Ordinal);
    private string _scmPromptAppendixGeneral = string.Empty;
    private string _scmPromptAppendixIssue = string.Empty;
    private string _scmPromptAppendixIssueComment = string.Empty;
    private string _scmPromptAppendixPullRequest = string.Empty;
    private string _scmPromptAppendixPullRequestComment = string.Empty;
    private UpdateModeOption? _selectedUpdateMode = UpdateModeOption.ForMode(UpdateMode.CheckOnly);
    private UpdatePathOption? _selectedUpdatePath = UpdatePathOption.ForPath(null);
    private ScmBackmergeModeOption? _selectedBackmergeMode = ScmBackmergeModeOption.ForMode(ScmBackmergeMode.Disabled);
    private ScmAccountModeOption? _selectedAccountMode = ScmAccountModeOption.ForMode(ScmAccountMode.UserAccount);
    private ScmObservationModeOption? _selectedObservationMode = ScmObservationModeOption.ForMode(ScmObservationMode.InboxPull);
    private ScmProcessingModeOption? _selectedProcessingMode = ScmProcessingModeOption.Classic;
    private ScmProcessingMode _persistedProcessingMode = ScmProcessingMode.ClassicMonitoring;
    private string _persistedOrchestrationPluginId = AppSettingService.DefaultOrchestrationPluginId;
    private OrchestrationPluginSelectionOption? _selectedOrchestrationPlugin;
    private string _globalOrchestrationPrompt = string.Empty;
    private string _persistedGlobalOrchestrationPrompt = string.Empty;
    private string _processingModeHintText = string.Empty;
    private bool _isProcessingModeWarning;
    private string _smartOrchestrationGateText = string.Empty;
    private string? _smartOrchestrationGateDiagnosticsText;
    private string _smartOrchestrationRuntimeErrorText = string.Empty;
    private string _orchestrationTransitionStatusText = string.Empty;
    private bool _isOrchestrationCompletionVisible;
    private string _orchestrationPluginExplanationText = string.Empty;
    private bool _isCertificationProbeRunning;
    private bool _isPluginSwitchTransitionRunning;
    private bool _isActivationPrecheckRunning;
    private bool _certificationProbeCancelRequested;
    private bool _certificationProbeActuallyStarted;
    private bool _isDevinExecutablePathOnlyRenewal;
    private CancellationTokenSource? _probeGateCancellation;
    private string _effectiveProcessingModeStatusText = string.Empty;
    private string _globalOrchestrationPromptByteCountText = FormatOrchestrationPromptByteCount(0);
    private ScmTaskCompletionCheckModeOption? _selectedScmTaskCompletionCheckmode = ScmTaskCompletionCheckModeOption.ForMode(ScmTaskCompletionCheckMode.EventDriven);
    private bool _isScmBackmergeDraftActivation;
    private bool _isScmBackmergeAdminMerge;
    private bool _isRemoteStatusEnabled;
    private string _remoteStatusUrl = string.Empty;
    private string _remoteStatusInstanceName = string.Empty;
    private string _remoteStatusInstanceId = string.Empty;
    private string _remoteStatusToken = string.Empty;
    private string _remoteStatusSmartToken = string.Empty;
    private string _remoteStatusConnectionText = "deaktiviert";
    private bool _isGitHubAppSetupIncomplete;
    private const string ObservationModeNeutralHint = "Diese App fragt GitHub und andere Anbieter regelmäßig selbst ab. Ereignisse, die zusätzlich über eine GitHub-App eintreffen, werden automatisch nur einmal bearbeitet.";
    private bool _gitHubAppSetupConfirmed;
    private string _observationModeHintText = ObservationModeNeutralHint;
    private bool _isObservationModeWarning;
    private string _gitHubAppSetupStatusText = "Die GitHub-App-Einrichtung wurde noch nicht geprüft.";
    private string _gitHubAppMigrationSummaryText = "Die Migrationsdiagnose wurde noch nicht geladen.";
    private string _gitHubAppMigrationManualText = string.Empty;
    private bool _isGitHubAppMigrationManualVisible;
    private DatabasePathModeOption? _selectedDatabasePathMode = DatabasePathModeOption.ForMode(DatabasePathMode.Automatic);
    private string? _customDatabasePath;
    private string? _effectiveDatabasePath;

    /// <summary>Wird direkt nach erfolgreichem Speichern der Update--Einstellungen mit dem gespeicherten Snapshot ausgelöst.</summary>
    public event EventHandler<UpdateSettings>? UpdateSettingsSaved;

    /// <summary>Feste Auswahlliste der Update-Modi (Steuerwert + Anzeige-Label).</summary>
    public IReadOnlyList<UpdateModeOption> UpdateModeOptions => UpdateModeOption.All;

    /// <summary>Aktuell ausgewählte Update-Modus-Option aus <see cref="UpdateModeOptions"/>.</summary>
    public UpdateModeOption? SelectedUpdateMode
    {
        get => _selectedUpdateMode;
        set => SetProperty(ref _selectedUpdateMode, value);
    }

    /// <summary>Feste Auswahlliste der Update-Pfade (Steuerwert + Anzeige-Label).</summary>
    public IReadOnlyList<UpdatePathOption> UpdatePathOptions => UpdatePathOption.All;

    /// <summary>Aktuell ausgewählte Update-Pfad-Option aus <see cref="UpdatePathOptions"/>.</summary>
    public UpdatePathOption? SelectedUpdatePath
    {
        get => _selectedUpdatePath;
        set
        {
            if (SetProperty(ref _selectedUpdatePath, value))
                OnPropertyChanged(nameof(DerivedUpdateChannel));
        }
    }

    /// <summary>Schreibgeschützter Anzeigetext des aus der Pfad-Auswahl resultierenden exklusiven UpdateChannels.</summary>
    public string DerivedUpdateChannel
        => UpdatePathChannelResolver.ResolveChannel(SelectedUpdatePath?.Path) == UpdateChannel.ReleaseCandidate
            ? UpdatePathText.ChannelReleaseCandidate
            : UpdatePathText.ChannelStable;

    /// <summary>Feste Auswahlliste der Datenbankpfad-Modi (Steuerwert + Anzeige-Label).</summary>
    public IReadOnlyList<DatabasePathModeOption> DatabasePathModeOptions => DatabasePathModeOption.All;

    /// <summary>Aktuell ausgewählte Datenbankpfad-Modus-Option aus <see cref="DatabasePathModeOptions"/>.</summary>
    public DatabasePathModeOption? SelectedDatabasePathMode
    {
        get => _selectedDatabasePathMode;
        set
        {
            if (SetProperty(ref _selectedDatabasePathMode, value))
                OnPropertyChanged(nameof(IsCustomDatabasePathEnabled));
        }
    }

    /// <summary>Konfigurierter spezifischer Datenbankpfad (nur wirksam im Modus <see cref="DatabasePathMode.Custom"/>).</summary>
    public string? CustomDatabasePath
    {
        get => _customDatabasePath;
        set => SetProperty(ref _customDatabasePath, value);
    }

    /// <summary>Aktuell wirksamer Datenbankpfad (schreibgeschützte Anzeige — auch im automatischen Modus).</summary>
    public string? EffectiveDatabasePath
    {
        get => _effectiveDatabasePath;
        private set => SetProperty(ref _effectiveDatabasePath, value);
    }

    /// <summary>Steuert die Enabled-Eigenschaft der Pfad-TextBox je nach gewähltem Modus.</summary>
    public bool IsCustomDatabasePathEnabled => SelectedDatabasePathMode?.Mode == DatabasePathMode.Custom;

    /// <summary>Feste Auswahlliste der Backmerge-Modi (Steuerwert + Anzeige-Label).</summary>
    public IReadOnlyList<ScmBackmergeModeOption> BackmergeModeOptions => ScmBackmergeModeOption.All;

    /// <summary>Aktuell ausgewählte Backmerge-Modus-Option aus <see cref="BackmergeModeOptions"/>.</summary>
    public ScmBackmergeModeOption? SelectedBackmergeMode
    {
        get => _selectedBackmergeMode;
        set
        {
            if (!SetProperty(ref _selectedBackmergeMode, value)) return;
            OnPropertyChanged(nameof(IsProcessRunsFieldEnabled));
            OnPropertyChanged(nameof(ProcessRunsStatusText));
        }
    }

    /// <summary>Feste Auswahlliste der SCM-Überwachungsmodi (Steuerwert + Anzeige-Label).</summary>
    public IReadOnlyList<ScmAccountModeOption> AccountModeOptions => ScmAccountModeOption.All;

    /// <summary>Aktuell ausgewählte Überwachungsmodus-Option aus <see cref="AccountModeOptions"/>.</summary>
    public ScmAccountModeOption? SelectedAccountMode
    {
        get => _selectedAccountMode;
        set
        {
            if (SetProperty(ref _selectedAccountMode, value))
                OnPropertyChanged(nameof(IsTriggerKeywordVisible));
        }
    }

    /// <summary>Feste Auswahlliste der globalen SCM-Verarbeitungsmodi (Steuerwert + Anzeige-Label).</summary>
    public IReadOnlyList<ScmProcessingModeOption> ProcessingModeOptions => ScmProcessingModeOption.All;

    /// <summary>Zertifizierte Orchestrierungs-Plugin-Auswahl: die versionsfeste GitHub Copilot CLI
    /// und die probezertifizierte Devin-Option.</summary>
    public ObservableCollection<OrchestrationPluginSelectionOption> OrchestrationPluginOptions { get; } = [];

    /// <summary>Aktuell ausgewählter globaler Verarbeitungsmodus.</summary>
    public ScmProcessingModeOption? SelectedProcessingMode
    {
        get => _selectedProcessingMode;
        set
        {
            if (!SetProperty(ref _selectedProcessingMode, value)) return;
            OnPropertyChanged(nameof(IsClassicMonitoringSelected));
            OnPropertyChanged(nameof(IsSmartOrchestrationSelected));
            OnPropertyChanged(nameof(IsMonitoringModeEnabled));
            OnPropertyChanged(nameof(IsTriggerKeywordVisible));
            OnPropertyChanged(nameof(IsDelayKeywordVisible));
            OnPropertyChanged(nameof(IsPromptAppendVisible));
            OnPropertyChanged(nameof(IsClassicExecutionOptionsVisible));
            OnPropertyChanged(nameof(WorkItemsExecuteStatusText));
            UpdateProcessingModeHint();
        }
    }

    /// <summary>Aktuell ausgewähltes Orchestrierungs-Plugin.</summary>
    public OrchestrationPluginSelectionOption? SelectedOrchestrationPlugin
    {
        get => _selectedOrchestrationPlugin;
        set
        {
            if (SetProperty(ref _selectedOrchestrationPlugin, value))
                UpdateProcessingModeHint();
        }
    }

    /// <summary>Globaler Orchestrierungs-Prompt (eigene persistente Entität; niemals AppSetting.Value).</summary>
    public string GlobalOrchestrationPrompt
    {
        get => _globalOrchestrationPrompt;
        set
        {
            if (!SetProperty(ref _globalOrchestrationPrompt, value)) return;
            GlobalOrchestrationPromptByteCountText = FormatOrchestrationPromptByteCount(System.Text.Encoding.UTF8.GetByteCount(value ?? string.Empty));
        }
    }

    private static string FormatOrchestrationPromptByteCount(int bytes)
        => $"{bytes:N0} / {OrchestrationPromptValidator.MaximumUtf8Bytes:N0} UTF-8-Bytes";

    /// <summary>Aktuelle UTF-8-Größe des globalen Orchestrierungs-Prompts als laienverständliche
    /// Vorabinformation zur harten 64-KiB-Grenze.</summary>
    public string GlobalOrchestrationPromptByteCountText
    {
        get => _globalOrchestrationPromptByteCountText;
        private set => SetProperty(ref _globalOrchestrationPromptByteCountText, value);
    }

    /// <summary>Ob die klassischen Überwachungsdimensionen Kontomodus, Keyword und Pull-/Inbox-Beobachtung
    /// aktuell anwendbar sind.</summary>
    public bool IsClassicMonitoringSelected => SelectedProcessingMode?.Mode != ScmProcessingMode.SmartOrchestration;

    /// <summary>Ob die smarten Orchestrierungsoptionen aktuell anwendbar sind.</summary>
    public bool IsSmartOrchestrationSelected => SelectedProcessingMode?.Mode == ScmProcessingMode.SmartOrchestration;

    /// <summary>Laienverständlicher Status-/Erklärtext zum Verarbeitungsmodus, inklusive offenem
    /// smarten Laufzeitfehler und ohne jeden Fallback.</summary>
    public string ProcessingModeHintText
    {
        get => _processingModeHintText;
        private set => SetProperty(ref _processingModeHintText, value);
    }

    /// <summary>Ob der Verarbeitungsmodus-Hinweis eine Warnung ist.</summary>
    public bool IsProcessingModeWarning
    {
        get => _isProcessingModeWarning;
        private set => SetProperty(ref _isProcessingModeWarning, value);
    }

    /// <summary>Voraussetzungen bzw. verständliche Verweigerungsgründe der smarten Aktivierung.</summary>
    public string SmartOrchestrationGateText
    {
        get => _smartOrchestrationGateText;
        private set => SetProperty(ref _smartOrchestrationGateText, value);
    }

    /// <summary>Optionale geheimnisfreie Support-Diagnose zur Gate-Verweigerung (z. B. die
    /// strukturierte Prüfpunkt-ID der fehlgeschlagenen Plugin-Kompatibilitätsprobe). Sie ist
    /// bewusst nicht Teil der primären Anwendermeldung und bleibt bei Gate-Gründen ohne
    /// Zertifizierungsbezug leer.</summary>
    public string? SmartOrchestrationGateDiagnosticsText
    {
        get => _smartOrchestrationGateDiagnosticsText;
        private set => SetProperty(ref _smartOrchestrationGateDiagnosticsText, value);
    }

    /// <summary>Aktuell offener smarter Laufzeitfehler ohne klassischen Fallback.</summary>
    public string SmartOrchestrationRuntimeErrorText
    {
        get => _smartOrchestrationRuntimeErrorText;
        private set => SetProperty(ref _smartOrchestrationRuntimeErrorText, value);
    }

    /// <summary>Sichtbarer Übergangszustand eines kontrollierten Orchestrierungsabschlusses.</summary>
    public string OrchestrationTransitionStatusText
    {
        get => _orchestrationTransitionStatusText;
        private set => SetProperty(ref _orchestrationTransitionStatusText, value);
    }

    /// <summary>Ob aktuell mindestens ein Orchestrierungsabschluss angezeigt werden muss.</summary>
    public bool IsOrchestrationCompletionVisible
    {
        get => _isOrchestrationCompletionVisible;
        private set => SetProperty(ref _isOrchestrationCompletionVisible, value);
    }

    /// <summary>Pluginabhängiger verständlicher Erklärtext zum ausgewählten Orchestrierungs-Plugin
    /// (Zertifizierungsart, Berechtigungsmodus, Umgang mit benutzerbezogener Konfiguration).</summary>
    public string OrchestrationPluginExplanationText
    {
        get => _orchestrationPluginExplanationText;
        private set => SetProperty(ref _orchestrationPluginExplanationText, value);
    }

    /// <summary>Gut sichtbare Statuszeile des tatsächlich wirksamen (gespeicherten) Verarbeitungsmodus,
    /// im smarten Modus inklusive Plugin-Anzeigename. Sie folgt ausschließlich dem persistierten
    /// Stand — nicht der gerade gewählten, möglicherweise noch nicht wirksamen ComboBox-Auswahl —
    /// und aktualisiert sich beim Laden sowie nach jedem erfolgreichen Speichern. Nach einem
    /// Abbruch oder einer Verweigerung bleibt so erkennbar, welche Auswahl wirklich gilt.</summary>
    public string EffectiveProcessingModeStatusText
    {
        get => _effectiveProcessingModeStatusText;
        private set => SetProperty(ref _effectiveProcessingModeStatusText, value);
    }

    private void UpdateEffectiveProcessingModeStatusText()
    {
        EffectiveProcessingModeStatusText = _persistedProcessingMode == ScmProcessingMode.SmartOrchestration
            ? "Aktuell wirksam (gespeichert): Smarte Orchestrierung — Plugin: " + OrchestrationPluginDisplayNames.Resolve(_persistedOrchestrationPluginId)
            : "Aktuell wirksam (gespeichert): Klassische Überwachung";
    }

    /// <summary>Ob gerade eine Zertifizierungsprobe des Orchestrierungs-Plugins läuft. Nur in dieser
    /// echten Probefase ist die Schaltfläche `Probe abbrechen` sichtbar und wirksam; sobald die
    /// Gate-Validierung abgeschlossen ist und der Pluginwechsel in die koordinierte Beendigung
    /// übergeht, endet dieser Zustand — ein späterer Abbruchklick kann den atomaren Wechsel dann
    /// nicht mehr halb abbrechen.</summary>
    public bool IsCertificationProbeRunning
    {
        get => _isCertificationProbeRunning;
        private set
        {
            if (!SetProperty(ref _isCertificationProbeRunning, value)) return;
            OnPropertyChanged(nameof(IsOrchestrationPluginSelectionEnabled));
            OnPropertyChanged(nameof(CertificationProbeWaitText));
            OnPropertyChanged(nameof(IsOrchestrationWaitStateVisible));
            // Der Abbruchbutton wird zusammen mit diesem Zustand ein-/ausgeblendet und besitzt ein
            // zustandsabhängiges CanExecute. Die WPF-Requery darf dafür nicht auf ein späteres
            // zufälliges Eingabeereignis warten.
            RelayCommand.Refresh();
        }
    }

    /// <summary>Ob gerade die Übergangsphase eines Pluginwechsels im aktiven smarten Modus läuft
    /// (koordinierte Beendigung bestehender Sessions, atomare Umschreibung, Wiederanstoß). Dieser
    /// Zustand ist richtungsunabhängig — er erscheint auch beim Wechsel weg von Devin — und besitzt
    /// bewusst keine Abbruchschaltfläche, weil der mehrstufige Übergang nicht mehr halb abgebrochen
    /// werden darf.</summary>
    public bool IsPluginSwitchTransitionRunning
    {
        get => _isPluginSwitchTransitionRunning;
        private set
        {
            if (!SetProperty(ref _isPluginSwitchTransitionRunning, value)) return;
            OnPropertyChanged(nameof(IsOrchestrationPluginSelectionEnabled));
            OnPropertyChanged(nameof(CertificationProbeWaitText));
            OnPropertyChanged(nameof(IsOrchestrationWaitStateVisible));
            RelayCommand.Refresh();
        }
    }

    /// <summary>Ob gerade die vorgeschalteten billigen Vorprüfungen der Aktivierung laufen
    /// (GitHub-App-Anbindung, Migrationsdiagnose, Repository-Mehrfachzuordnungen), bevor die
    /// eigentliche Plugin-Kompatibilitätsprobe überhaupt startet. Dieser Zustand ist bewusst
    /// vom Probe-Zustand getrennt: Er besitzt keine Abbruchschaltfläche und darf nicht als
    /// laufende Probe dargestellt werden, weil eine frühe Verweigerung die Probe aus
    /// Zeitersparnis gar nicht startet.</summary>
    public bool IsActivationPrecheckRunning
    {
        get => _isActivationPrecheckRunning;
        private set
        {
            if (!SetProperty(ref _isActivationPrecheckRunning, value)) return;
            OnPropertyChanged(nameof(IsOrchestrationPluginSelectionEnabled));
            OnPropertyChanged(nameof(CertificationProbeWaitText));
            OnPropertyChanged(nameof(IsOrchestrationWaitStateVisible));
            RelayCommand.Refresh();
        }
    }

    /// <summary>Ob der kombinierte Wartebereich (Vorprüfung, Probe oder Pluginwechsel-Übergang) sichtbar ist.</summary>
    public bool IsOrchestrationWaitStateVisible => IsActivationPrecheckRunning || IsCertificationProbeRunning || IsPluginSwitchTransitionRunning;

    /// <summary>Ob die Plugin-Auswahl aktuell verändert werden darf (nicht während einer laufenden
    /// Vorprüfung, Probe oder eines laufenden Pluginwechsel-Übergangs).</summary>
    public bool IsOrchestrationPluginSelectionEnabled => !IsActivationPrecheckRunning && !IsCertificationProbeRunning && !IsPluginSwitchTransitionRunning;

    /// <summary>Verständlicher Wartezustandstext der laufenden Phase: während der echten Probe die
    /// ehrliche Probenachricht, während der anschließenden Beendigungs-/Übergangsphase ein neutraler
    /// Übergangstext ohne falsche Probezusage und ohne falsche exakte Obergrenze.</summary>
    public string CertificationProbeWaitText
    {
        get
        {
            if (IsCertificationProbeRunning)
            {
                if (_certificationProbeCancelRequested)
                    return "Die Probe wird abgebrochen. Bitte warten Sie, bis der laufende Probe-Durchlauf beendet ist. Es wird kein Ergebnis übernommen.";
                // Die reine Pfadänderung ist kein Pluginwechsel: Die Abbruchentscheidung während
                // der Probe ist nur dann informiert möglich, wenn der Text den Grund (geänderte
                // Installation) und die Folge (kontrollierter Neuaufbau aller Sessions) benennt.
                if (_isDevinExecutablePathOnlyRenewal)
                {
                    return "Die Aktivierungsprobe läuft, weil Sie die Devin-Installation geändert haben: Die neue Installation wird mit genau einem Probe-Durchlauf geprüft. Das kann bis zu ca. 3 Minuten dauern. Nach bestandener Prüfung werden die Orchestrierungs-Sessions kontrolliert beendet und mit der neuen Installation neu aufgebaut; nicht abgeschlossene Arbeit bleibt erhalten. Speichern und Pluginwechsel sind in dieser Zeit gesperrt.";
                }
                return "Die Aktivierungsprobe läuft: Die Installation wird mit genau einem Probe-Durchlauf geprüft. Das kann bis zu ca. 3 Minuten dauern. Speichern und Pluginwechsel sind in dieser Zeit gesperrt.";
            }

            if (IsActivationPrecheckRunning)
            {
                // Ehrliche Vorprüfungsphase: Die teure Devin-Probe läuft hier noch nicht — sie
                // startet erst, wenn die schnellen Voraussetzungsprüfungen keine Verweigerung
                // ergeben. Die Abbruchschaltfläche gehört ausschließlich der Probe an.
                return "Die Aktivierungsprüfung läuft: Zuerst werden die Voraussetzungen geprüft (GitHub-App-Anbindung, Migration und Repository-Zuordnungen). Die Aktivierungsprobe Ihrer Devin-Installation startet erst danach. Speichern und Pluginwechsel sind in dieser Zeit gesperrt.";
            }

            if (IsPluginSwitchTransitionRunning)
            {
                // Die reine Pfadänderung ist kein Pluginwechsel: Die Anwenderin hat bewusst nur
                // die Installation geändert und darf nicht den Eindruck eines Fehlverhaltens
                // oder einer Fehlbedienung erhalten.
                if (_isDevinExecutablePathOnlyRenewal)
                {
                    return "Die Devin-Installation wurde geändert. Zuerst wird die neue Installation geprüft. Danach werden die bestehenden Orchestrierungs-Sessions kontrolliert beendet und mit der neuen Installation neu aufgebaut; nicht abgeschlossene Arbeit bleibt erhalten. Das kann je nach Anzahl der aktiven Sessions einige Zeit dauern. Der Vorgang kann nicht mehr abgebrochen werden; Speichern und Pluginwechsel sind in dieser Zeit gesperrt.";
                }
                // Neutraler Text für den gesamten sichtbaren Wechsel: Er gilt bereits ab dem
                // Start des Vorgangs, also auch während der vorgeschalteten Voraussetzungsprüfung
                // (Gate/Zertifizierung), und darf daher nicht behaupten, die Beendigung der
                // Sessions laufe bereits. Keine falsche exakte Obergrenze.
                return "Der Pluginwechsel läuft. Zuerst werden die Voraussetzungen geprüft. Danach werden bestehende Sessions kontrolliert beendet und die Projekte unter der neuen Auswahl wieder angestoßen. Das kann je nach Anzahl der aktiven Sessions einige Zeit dauern. Der Vorgang kann nicht mehr abgebrochen werden; Speichern und Pluginwechsel sind in dieser Zeit gesperrt.";
            }

            return string.Empty;
        }
    }

    /// <summary>Bricht die laufende Zertifizierungsprobe kontrolliert ab. Es wird kein Ergebnis
    /// übernommen und die bisherige Auswahl bleibt unverändert.</summary>
    public ICommand CancelCertificationProbeCommand { get; private set; } = null!;

    private async Task RefreshOrchestrationTransitionStatusAsync(CancellationToken ct)
    {
        var completing = (await _projectService.GetAllAsync(ct))
            .Any(x => x.OrchestrationTransitionState == ProjectOrchestrationTransitionState.Completing);
        OrchestrationTransitionStatusText = completing
            ? ScmProcessingModeService.GetTransitionStateText(ProjectOrchestrationTransitionState.Completing)
            : string.Empty;
        IsOrchestrationCompletionVisible = completing;
    }

    /// <summary>Requirement-gerechtes Anzeigelabel einer Katalogoption: versionsfeste Plugins tragen
    /// ihre zertifizierte Version im Label; kompatibilitätsbasiert zertifizierte Plugins (Devin) werden
    /// bewusst ohne Versionslabel angezeigt, weil keine feste Version die Freigabe trägt.</summary>
    private static string BuildOrchestrationPluginLabel(OrchestrationPluginOption plugin)
        => plugin.IsVersionPinned && !string.IsNullOrWhiteSpace(plugin.CertifiedVersion)
            ? $"{plugin.DisplayName} ({plugin.CertifiedVersion})"
            : plugin.DisplayName;

    private bool IsDevinPluginSelected => string.Equals(SelectedOrchestrationPlugin?.PluginId, "devin-acp", StringComparison.Ordinal);

    /// <summary>Verständlicher pluginabhängiger Erklärtext ohne interne IDs und ohne Geheimnisse.</summary>
    private string BuildOrchestrationPluginExplanationText()
    {
        if (IsDevinPluginSelected)
        {
            // Kurze, einzeln erfassbare Zeilen statt Fließtext; ohne Fachjargon, aber mit allen
            // sicherheitsrelevanten Aussagen (Probe, eingeschränkte Werkzeuge, Umgang mit der
            // eigenen Devin-Konfiguration, kontrollierter Neuaufbau).
            return "Beim Speichern prüft eine Aktivierungsprobe Ihre Devin-Installation — genau ein kontrollierter Probe-Durchlauf, bis zu ca. 3 Minuten.\n"
                + "Devin darf dabei nur die Werkzeuge der Softwareschmiede verwenden. Der Zugriff auf lokale Dateien, Programme und die Suche ist gesperrt.\n"
                + "Ihre eigene Devin-Konfiguration (eigene MCP-Server, Regeln und Skills) bleibt unverändert. Sie wird bei jeder Prüfung ohne geheime Inhalte aufgelistet. Nutzt sie einen Namen, den die Softwareschmiede selbst benötigt, wird die Aktivierung verweigert.\n"
                + "Nach einem Update der Devin CLI oder einem Pluginwechsel wird die Session neu aufgebaut.";
        }

        return "Nur erfolgreich zertifizierte Plugin-Versionen sind zulässig. Für die GitHub Copilot CLI ist ausschließlich die native Installation in der zertifizierten Version freigegeben; npm-/cmd-Shims werden nicht akzeptiert.";
    }

    private void CancelCertificationProbe()
    {
        if (!IsCertificationProbeRunning || _certificationProbeCancelRequested)
            return;
        _certificationProbeCancelRequested = true;
        OnPropertyChanged(nameof(CertificationProbeWaitText));
        // Der erste Klick macht den Button sofort unausführbar — nicht erst bei der nächsten
        // zufälligen CommandManager-Requery.
        RelayCommand.Refresh();
        // Der Abbruch wirkt in jedem Fall — auch wenn die teure Probe noch gar nicht gestartet
        // ist und die billigen Gate-Vorprüfungen (GitHub-App-Status, Migrationsdiagnose) noch
        // laufen: Das gate-eigene Token wird der gesamten Gate-/Probephase mitgegeben und beendet
        // den Moduswechsel kontrolliert ohne Ergebnis. Nach dem verbindlichen Gate-Erfolg ist die
        // Abbruchschaltfläche bereits verschwunden, sodass dieses Token den atomaren Pluginwechsel
        // niemals erreichen kann. Zusätzlich wird eine bereits laufende geteilte Probe über ihren
        // probe-eigenen Token abgebrochen.
        try { _probeGateCancellation?.Cancel(); }
        catch (ObjectDisposedException) { }
        _orchestrationPluginCertificationService?.CancelActiveProbe();
    }

    private void UpdateProcessingModeHint()
    {
        if (!IsSmartOrchestrationSelected)
        {
            IsProcessingModeWarning = false;
            SmartOrchestrationGateText = string.Empty;
            SmartOrchestrationGateDiagnosticsText = null;
            SmartOrchestrationRuntimeErrorText = string.Empty;
            OrchestrationPluginExplanationText = string.Empty;
            ProcessingModeHintText = "Eingehende SCM-Ereignisse werden wie bisher klassisch überwacht und einzeln als Aufgaben verarbeitet. Beobachtungsweg, Kontomodus, Keyword und Prompt-Anhänge bleiben wirksam.";
            return;
        }

        IsProcessingModeWarning = false;
        SmartOrchestrationGateDiagnosticsText = null;
        SmartOrchestrationGateText = IsDevinPluginSelected
            ? "Voraussetzungen beim Speichern: vollständig eingerichtete und migrierte GitHub-App, keine Repository-Mehrfachzuordnungen, ein im Abschnitt „Remote-Übersicht“ hinterlegtes Token für die smarte Orchestrierung mit gelingendem Probe-Abruf sowie eine bestandene Aktivierungsprobe der installierten Devin CLI. Bei Verweigerung bleibt der bisher wirksame Modus unverändert."
            : "Voraussetzungen beim Speichern: vollständig eingerichtete und migrierte GitHub-App, keine Repository-Mehrfachzuordnungen, ein im Abschnitt „Remote-Übersicht“ hinterlegtes Token für die smarte Orchestrierung mit gelingendem Probe-Abruf sowie die zertifizierte native GitHub Copilot CLI. Bei Verweigerung bleibt der bisher wirksame Modus unverändert.";
        OrchestrationPluginExplanationText = BuildOrchestrationPluginExplanationText();
        ProcessingModeHintText = IsDevinPluginSelected
            ? "Eingehende SCM-Ereignisse werden projektverankert durch die Devin CLI orchestriert. Klassischer Pull-/Inbox-Abruf, Kontomodus, Trigger-Keyword und klassische Prompt-Anhänge sind in diesem Modus vollständig außer Kraft — auch bei einem Serverausfall gibt es keinen Fallback."
            : "Eingehende SCM-Ereignisse werden projektverankert durch die GitHub Copilot CLI orchestriert. Klassischer Pull-/Inbox-Abruf, Kontomodus, Trigger-Keyword und klassische Prompt-Anhänge sind in diesem Modus vollständig außer Kraft — auch bei einem Serverausfall gibt es keinen Fallback.";

        UpdateSmartOrchestrationRuntimeLines();
    }

    /// <summary>Liest ausschließlich die Laufzeitdiagnose-Zeilen (Pull-/Verbindungsfehler und
    /// Quarantäne) frisch aus dem RuntimeStatus. Die Methode ist bewusst von
    /// <see cref="UpdateProcessingModeHint"/> getrennt: Sie tastet weder die Gate-Gründe noch
    /// den Modus-Hinweis an und kann daher sowohl im Verweigerungspfad als auch durch das
    /// Änderungsereignis des RuntimeStatus aufgerufen werden, ohne angezeigte
    /// Verweigerungsgründe zu überschreiben.</summary>
    private void UpdateSmartOrchestrationRuntimeLines()
    {
        // Laufzeitdiagnose beschreibt den tatsächlich wirksamen gespeicherten Modus — nicht den
        // möglicherweise ungespeicherten Auswahlentwurf in der ComboBox. Sonst würde ein bloßes
        // probehalberes Umschalten der Auswahl eine weiterhin aktive Störung falsch als gesund
        // oder bereits abgeschaltet erscheinen lassen.
        if (_persistedProcessingMode != ScmProcessingMode.SmartOrchestration)
        {
            SmartOrchestrationRuntimeErrorText = string.Empty;
            return;
        }

        var runtimeError = _smartOrchestrationRuntimeStatus?.Snapshot();
        // Pull-/Verbindungsdiagnose und Quarantänezustand sind unabhängige Fehlerquellen und
        // werden nebeneinander sichtbar geführt: Das Entstehen oder Verschwinden des einen
        // Zustands darf den anderen niemals verdecken oder löschen.
        var runtimeLines = new List<string>();
        if (runtimeError?.HasError == true)
        {
            var since = runtimeError.SinceUtc?.ToLocalTime().ToString("g") ?? "unbekannt";
            // Geheimnisfreier Plugin-Kontext der Laufzeitzeile: bevorzugt der gemeldete aktive
            // Kontext, sonst die zuletzt verbindlich persistierte Auswahl (Legacy/Default = Copilot).
            var pluginDisplay = runtimeError.ActivePluginDisplayName
                ?? OrchestrationPluginDisplayNames.Resolve(_persistedOrchestrationPluginId);
            runtimeLines.Add($"Plugin: {pluginDisplay} — Offener Fehler seit {since}: {runtimeError.ErrorMessage}");
        }
        if (runtimeError?.HasQuarantine == true)
        {
            var quarantineSince = runtimeError.QuarantineSinceUtc?.ToLocalTime().ToString("g") ?? "unbekannt";
            runtimeLines.Add($"Quarantäne seit {quarantineSince}: {runtimeError.QuarantineMessage}");
        }
        if (runtimeError?.HasHostContinuity == true)
        {
            var continuitySince = runtimeError.HostContinuitySinceUtc?.ToLocalTime().ToString("g") ?? "unbekannt";
            runtimeLines.Add($"Verarbeitungsunterbrechung — erkannt seit {continuitySince}: {runtimeError.HostContinuityMessage}");
        }
        if (runtimeError?.HasAssignmentProblems == true)
        {
            var assignmentSince = runtimeError.AssignmentSinceUtc?.ToLocalTime().ToString("g") ?? "unbekannt";
            runtimeLines.Add($"Nicht zugeordnete Ereignisse — erkannt seit {assignmentSince}. Diese Ereignisse werden nicht verarbeitet (es entsteht keine Aufgabe und keine KI-Ausführung), solange die Zuordnung fehlt: {runtimeError.AssignmentMessage}");
        }
        SmartOrchestrationRuntimeErrorText = string.Join(Environment.NewLine, runtimeLines);
    }

    /// <summary>Live-Aktualisierung der Laufzeitdiagnose-Zeilen bei einer echten Zustandsänderung
    /// des RuntimeStatus (neuer oder gelöschter Pull-Fehler, entstehende oder aufgehobene
    /// Quarantäne). Das Ereignis kann auf einem Hintergrundthread feuern; WPF marshaliert
    /// skalare Property-Änderungen der Bindung selbständig. Die Aktualisierung berührt nur die
    /// Laufzeitzeilen — niemals die gerade angezeigten Gate-/Verweigerungsgründe.</summary>
    private void OnSmartOrchestrationRuntimeStatusChanged(object? sender, EventArgs e)
    {
        UpdateSmartOrchestrationRuntimeLines();
        OnPropertyChanged(nameof(WorkItemsExecuteStatusText));
    }

    /// <summary>Feste Auswahlliste der SCM-Beobachtungsmodi (Steuerwert + Anzeige-Label).</summary>
    public IReadOnlyList<ScmObservationModeOption> ObservationModeOptions => ScmObservationModeOption.All;

    /// <summary>Aktuell ausgewählte Beobachtungsmodus-Option aus <see cref="ObservationModeOptions"/>.</summary>
    public ScmObservationModeOption? SelectedObservationMode
    {
        get => _selectedObservationMode;
        set
        {
            if (SetProperty(ref _selectedObservationMode, value))
                UpdateObservationModeHint();
        }
    }

    /// <summary>Laienverständlicher Erklärtext zum gewählten Beobachtungsmodus und seiner
    /// derzeitigen Wirksamkeit (bestätigte oder fehlende GitHub-App-Einrichtung).</summary>
    public string ObservationModeHintText
    {
        get => _observationModeHintText;
        private set => SetProperty(ref _observationModeHintText, value);
    }

    /// <summary>Ob der Hinweistext eine Warnung darstellt (GitHub-App-Modus ohne bestätigte Einrichtung).</summary>
    public bool IsObservationModeWarning
    {
        get => _isObservationModeWarning;
        private set => SetProperty(ref _isObservationModeWarning, value);
    }

    private void UpdateObservationModeHint()
    {
        if (SelectedObservationMode?.Mode == ScmObservationMode.GitHubApp)
        {
            if (_gitHubAppSetupConfirmed)
            {
                IsObservationModeWarning = false;
                ObservationModeHintText = "Die GitHub-App ist vollständig eingerichtet. Der regelmäßige Abruf durch diese App ist für GitHub abgeschaltet; andere Anbieter (z. B. BitBucket) werden weiterhin regelmäßig abgefragt.";
            }
            else
            {
                IsObservationModeWarning = true;
                ObservationModeHintText = "Die GitHub-App-Einrichtung ist noch nicht bestätigt. Der bisherige regelmäßige Abruf bleibt deshalb aktiv, damit keine Ereignisse verloren gehen. Richten Sie die GitHub-App über „GitHub-App einrichten…“ vollständig ein.";
            }
        }
        else
        {
            IsObservationModeWarning = false;
            ObservationModeHintText = ObservationModeNeutralHint;
        }
    }

    /// <summary>Feste Auswahlliste der Prüfmodi der SCM-Abschlussüberwachung (Steuerwert + Anzeige-Label).</summary>
    public IReadOnlyList<ScmTaskCompletionCheckModeOption> ScmTaskCompletionCheckmodeOptions => ScmTaskCompletionCheckModeOption.All;

    /// <summary>Aktuell ausgewählte Prüfmodus-Option aus <see cref="ScmTaskCompletionCheckmodeOptions"/>.</summary>
    public ScmTaskCompletionCheckModeOption? SelectedScmTaskCompletionCheckmode
    {
        get => _selectedScmTaskCompletionCheckmode;
        set => SetProperty(ref _selectedScmTaskCompletionCheckmode, value);
    }

    /// <summary>Gibt an, ob Draft-Backmerge-Pull-Requests vor dem Merge automatisch aktiviert werden.</summary>
    public bool IsScmBackmergeDraftActivation
    {
        get => _isScmBackmergeDraftActivation;
        set => SetProperty(ref _isScmBackmergeDraftActivation, value);
    }

    /// <summary>Gibt an, ob nach einem blockierten regulären Merge ein Admin-Merge-Fallback erlaubt ist.</summary>
    public bool IsScmBackmergeAdminMerge
    {
        get => _isScmBackmergeAdminMerge;
        set => SetProperty(ref _isScmBackmergeAdminMerge, value);
    }

    /// <summary>Arbeitsverzeichnis für Repository-Klone.</summary>
    public string? WorkingDirectory
    {
        get => _workingDirectory;
        set => SetProperty(ref _workingDirectory, value);
    }

    /// <summary>Aktuell gewählter Design-Modus (z. B. "Hell", "Dunkel", "System").</summary>
    public string DesignMode
    {
        get => _designMode;
        set => SetProperty(ref _designMode, value);
    }

    /// <summary>Alle verfügbaren Design-Modi.</summary>
    /// <value>Die Liste der vom Dark-Mode-Service bereitgestellten Modi.</value>
    public IEnumerable<string> DesignModes => _darkModeService.GetAvailableModes();

    /// <summary>Standard-KI-Plugin-Prefix.</summary>
    public string? DefaultAiPlugin
    {
        get => _defaultAiPlugin;
        set => SetProperty(ref _defaultAiPlugin, value);
    }

    /// <summary>Alle verfügbaren SCM-Plugins.</summary>
    public IReadOnlyList<IGitPlugin> ScmPlugins { get; private set; } = [];

    /// <summary>Alle verfügbaren KI-Plugins.</summary>
    public IReadOnlyList<IAiPlugin> AiPlugins { get; private set; } = [];

    /// <summary>Aktuell gewähltes Standard-SCM-Plugin.</summary>
    public IGitPlugin? DefaultScmPlugin
    {
        get => _defaultScmPlugin;
        set => SetProperty(ref _defaultScmPlugin, value);
    }

    /// <summary>Benachrichtigungsmodus.</summary>
    public NotificationMode NotificationMode
    {
        get => _notificationMode;
        set => SetProperty(ref _notificationMode, value);
    }

    /// <summary>Gibt an, ob Daten geladen werden.</summary>
    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>Fehlermeldung.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    /// <summary>Erfolgsmeldung nach dem Speichern.</summary>
    public string? SuccessMessage
    {
        get => _successMessage;
        private set => SetProperty(ref _successMessage, value);
    }

    /// <summary>SCM-Plugins mit Aktivierungsstatus für das Plugins-Register.</summary>
    public ObservableCollection<PluginActivationEntry> SourceCodeManagementPlugins { get; } = [];

    /// <summary>KI-Plugins mit Aktivierungsstatus für das Plugins-Register.</summary>
    public ObservableCollection<PluginActivationEntry> DevelopmentAutomationPlugins { get; } = [];

    /// <summary>Im Plugins-Register ausgewählter Eintrag.</summary>
    public PluginActivationEntry? SelectedPlugin
    {
        get => _selectedPlugin;
        private set => SetProperty(ref _selectedPlugin, value);
    }

    /// <summary>Einstellungsgruppen des im Plugins-Register ausgewählten Plugins.</summary>
    public IReadOnlyList<PluginSettingGroupEntry> SelectedPluginSettings
    {
        get => _selectedPluginSettings;
        private set => SetProperty(ref _selectedPluginSettings, value);
    }

    /// <summary>Gibt an, ob im Inhaltsbereich die Einstellungen des ausgewählten SCM-/KI-Plugins angezeigt werden (exklusiv zu <see cref="IsIdePluginContentVisible"/>).</summary>
    public bool IsScmAiPluginContentVisible
    {
        get => _isScmAiPluginContentVisible;
        private set => SetProperty(ref _isScmAiPluginContentVisible, value);
    }

    /// <summary>Gibt an, ob im Inhaltsbereich die Einstellungen des ausgewählten IDE-Plugins angezeigt werden (exklusiv zu <see cref="IsScmAiPluginContentVisible"/>).</summary>
    public bool IsIdePluginContentVisible
    {
        get => _isIdePluginContentVisible;
        private set => SetProperty(ref _isIdePluginContentVisible, value);
    }

    /// <summary>Alle verfügbaren IDE-Plugins.</summary>
    public IReadOnlyList<IIdePlugin> IdePlugins { get; private set; } = [];

    /// <summary>IDE-Plugins mit Aktivierungsstatus für das Plugins-Register.</summary>
    public ObservableCollection<PluginActivationEntry> DevelopmentEnvironmentPlugins { get; } = [];

    /// <summary>Aktuell höchstpriorisiertes IDE-Plugin gemäß <see cref="IdePluginOrder"/>.</summary>
    public string? DefaultIdePlugin => IdePluginOrder.FirstOrDefault();

    /// <summary>Reihenfolge der IDE-Plugin-Prefixe (aus Setting <c>plugins.ide.order</c>).</summary>
    public List<string> IdePluginOrder
    {
        get => _idePluginOrder;
        private set => SetProperty(ref _idePluginOrder, value);
    }

    /// <summary>Im IDE-Plugins-Register ausgewählter Eintrag.</summary>
    public PluginActivationEntry? SelectedIdePlugin
    {
        get => _selectedIdePlugin;
        private set => SetProperty(ref _selectedIdePlugin, value);
    }

    /// <summary>Einstellungsgruppen des im IDE-Plugins-Register ausgewählten Plugins.</summary>
    public IReadOnlyList<PluginSettingGroupEntry>? SelectedIdePluginSettings
    {
        get => _selectedIdePluginSettings;
        private set => SetProperty(ref _selectedIdePluginSettings, value);
    }

    /// <summary>Gibt an, ob die SCM-Ereignisüberwachung aktiviert ist (Laufzeit-Schalter, ohne Neustart wirksam).</summary>
    public bool IsScmMonitoringEnabled
    {
        get => _isScmMonitoringEnabled;
        set
        {
            if (!SetProperty(ref _isScmMonitoringEnabled, value)) return;
            OnPropertyChanged(nameof(IsMonitoringModeEnabled));
            OnPropertyChanged(nameof(IsTriggerKeywordVisible));
            OnPropertyChanged(nameof(IsDelayKeywordVisible));
            OnPropertyChanged(nameof(IsPromptAppendVisible));
            OnPropertyChanged(nameof(WorkItemsExecuteStatusText));
        }
    }

    /// <summary>Gibt an, ob die Abschlussüberwachung von Aufgaben mit SCM-Referenz aktiviert ist (Laufzeit-Schalter, ohne Neustart wirksam).</summary>
    public bool IsScmTaskCompletionEnabled
    {
        get => _isScmTaskCompletionEnabled;
        set
        {
            if (!SetProperty(ref _isScmTaskCompletionEnabled, value)) return;
            OnPropertyChanged(nameof(IsTaskCompletionFieldEnabled));
            OnPropertyChanged(nameof(WorkItemsExitStatusText));
        }
    }

    /// <summary>Der Kontomodus ist nur bei aktivierter klassischer Ereignisüberwachung bedienbar;
    /// im smarten Modus ist er keine anwenderwirksame Dimension.</summary>
    public bool IsMonitoringModeEnabled => IsScmMonitoringEnabled && IsClassicMonitoringSelected;

    /// <summary>Das Trigger-Keyword wird nur bei aktivierter klassischer Ereignisüberwachung im Benutzerkonto-Modus benötigt.</summary>
    public bool IsTriggerKeywordVisible => IsScmMonitoringEnabled && IsClassicMonitoringSelected && SelectedAccountMode?.Mode == ScmAccountMode.UserAccount;

    /// <summary>Das Verzögerungs-Keyword ist in beiden Kontomodi der klassischen Überwachung wirksam;
    /// im smarten Modus existiert keine Keyword-Auslösung.</summary>
    public bool IsDelayKeywordVisible => IsScmMonitoringEnabled && IsClassicMonitoringSelected;

    /// <summary>Die klassischen Prompt-Anhänge sind nur bei aktivierter klassischer Ereignisüberwachung relevant.</summary>
    public bool IsPromptAppendVisible => IsScmMonitoringEnabled && IsClassicMonitoringSelected;

    /// <summary>Der klassische Überwachungsschalter und die klassischen Ausführungsoptionen sind
    /// im smarten Modus keine anwenderwirksamen Einstellungen; der smarte Consumer-Pull wird
    /// ausschließlich über den Verarbeitungsmodus gesteuert.</summary>
    public bool IsClassicExecutionOptionsVisible => IsClassicMonitoringSelected;

    /// <summary>Prüfmodus und Wartezeit sind nur bei aktivierter Abschlussüberwachung bedienbar.</summary>
    public bool IsTaskCompletionFieldEnabled => IsScmTaskCompletionEnabled;

    /// <summary>Die Backmerge-Optionen sind nur bei aktiviertem Backmerge-Modus bedienbar.</summary>
    public bool IsProcessRunsFieldEnabled => SelectedBackmergeMode?.Mode != ScmBackmergeMode.Disabled;

    /// <summary>Statuszeile des „Aufgaben ausführen“-Bereichs im Ausklapp-Header.</summary>
    public string WorkItemsExecuteStatusText => _persistedProcessingMode == ScmProcessingMode.SmartOrchestration
        ? _smartOrchestrationRuntimeStatus?.Snapshot().HasHostContinuity == true
            ? "aktiviert (smart) — Verarbeitungsunterbrechung"
            : "aktiviert (smart)"
        : IsScmMonitoringEnabled ? "aktiviert" : "deaktiviert";

    /// <summary>Statuszeile des „Aufgaben beenden“-Bereichs im Ausklapp-Header.</summary>
    public string WorkItemsExitStatusText => IsScmTaskCompletionEnabled ? "aktiviert" : "deaktiviert";

    /// <summary>Statuszeile des „Prozessabläufe“-Bereichs im Ausklapp-Header.</summary>
    public string ProcessRunsStatusText => SelectedBackmergeMode?.Mode != ScmBackmergeMode.Disabled ? "aktiviert" : "deaktiviert";

    /// <summary>Gibt an, ob die Remote-Übersicht (Status-Relay) aktiviert ist (Laufzeit-Schalter, ohne Neustart wirksam).</summary>
    public bool IsRemoteStatusEnabled
    {
        get => _isRemoteStatusEnabled;
        set
        {
            if (!SetProperty(ref _isRemoteStatusEnabled, value)) return;
            OnPropertyChanged(nameof(IsRemoteStatusFieldEnabled));
            OnPropertyChanged(nameof(RemoteStatusHeaderStatusText));
        }
    }

    /// <summary>Basis-URL des Status-Servers (z. B. <c>http://localhost:5055</c> oder <c>https://status.example.org</c>).</summary>
    public string RemoteStatusUrl
    {
        get => _remoteStatusUrl;
        set => SetProperty(ref _remoteStatusUrl, value);
    }

    /// <summary>Optionaler Anzeigename dieser Instanz auf der Status-Seite.</summary>
    public string RemoteStatusInstanceName
    {
        get => _remoteStatusInstanceName;
        set => SetProperty(ref _remoteStatusInstanceName, value);
    }

    /// <summary>Die systemseitig vergebene Instanz-ID (read-only Anzeige).</summary>
    public string RemoteStatusInstanceId
    {
        get => _remoteStatusInstanceId;
        private set => SetProperty(ref _remoteStatusInstanceId, value);
    }

    /// <summary>Das Relay-Zugangstoken; wird im CredentialStore persistiert und über die PasswordBox eingegeben.</summary>
    public string RemoteStatusToken
    {
        get => _remoteStatusToken;
        set
        {
            if (!SetProperty(ref _remoteStatusToken, value)) return;
            OnPropertyChanged(nameof(HasRemoteStatusToken));
        }
    }

    /// <summary>Ob ein Relay-Token bekannt ist (gespeichert oder frisch eingegeben);
    /// steuert den „bereits gespeichert"-Indikator neben der PasswordBox.</summary>
    public bool HasRemoteStatusToken => !string.IsNullOrEmpty(RemoteStatusToken);

    /// <summary>Das dedizierte Token für die smarte Orchestrierung (Zwei-Token-Modell);
    /// wird im CredentialStore persistiert und über die PasswordBox eingegeben.</summary>
    public string RemoteStatusSmartToken
    {
        get => _remoteStatusSmartToken;
        set
        {
            if (!SetProperty(ref _remoteStatusSmartToken, value)) return;
            OnPropertyChanged(nameof(HasRemoteStatusSmartToken));
        }
    }

    /// <summary>Ob ein Token für die smarte Orchestrierung bekannt ist (gespeichert oder frisch
    /// eingegeben); steuert den „bereits gespeichert"-Indikator neben der PasswordBox.</summary>
    public bool HasRemoteStatusSmartToken => !string.IsNullOrEmpty(RemoteStatusSmartToken);

    /// <summary>Verständliche Statuszeile der Relay-Verbindung (aus <see cref="RemoteStatusConnectionInfo"/>).</summary>
    public string RemoteStatusConnectionText
    {
        get => _remoteStatusConnectionText;
        private set => SetProperty(ref _remoteStatusConnectionText, value);
    }

    /// <summary><see langword="true"/>, wenn der Verbindungsstatus einen Fehler meldet
    /// (für die farbliche Hervorhebung der Statuszeile).</summary>
    public bool IsRemoteStatusConnectionError
        => _remoteStatusInfo.State is RemoteStatusConnectionState.Error
            or RemoteStatusConnectionState.ConfigurationError;

    /// <summary>URL-/Token-/Namens-Felder sind nur bei aktivierter Remote-Übersicht bedienbar
    /// (gesperrt statt ausgeblendet — Instanz-ID und Verbindungsstatus bleiben sichtbar).</summary>
    public bool IsRemoteStatusFieldEnabled => IsRemoteStatusEnabled;

    /// <summary>Statuszeile des „Remote-Übersicht“-Bereichs im Ausklapp-Header.</summary>
    public string RemoteStatusHeaderStatusText => IsRemoteStatusEnabled ? "aktiviert" : "deaktiviert";

    /// <summary>Ob die serverseitige GitHub-App-Einrichtung fehlt oder unvollständig ist;
    /// steuert das Ausrufezeichen in den Remote-Übersichts-Einstellungen.</summary>
    public bool IsGitHubAppSetupIncomplete
    {
        get => _isGitHubAppSetupIncomplete;
        private set => SetProperty(ref _isGitHubAppSetupIncomplete, value);
    }

    /// <summary>Laienverständlicher Statustext zur serverseitigen GitHub-App-Einrichtung.</summary>
    public string GitHubAppSetupStatusText
    {
        get => _gitHubAppSetupStatusText;
        private set => SetProperty(ref _gitHubAppSetupStatusText, value);
    }

    /// <summary>Flache, benutzerlesbare Ereignisdiagnose der GitHub-App-Migration.</summary>
    public ObservableCollection<SettingsGitHubAppMigrationItem> GitHubAppMigrationEventItems { get; } = [];

    /// <summary>Zusammenfassung, ob die GitHub-App für den erweiterten Ereignisempfang migriert ist.</summary>
    public string GitHubAppMigrationSummaryText
    {
        get => _gitHubAppMigrationSummaryText;
        private set => SetProperty(ref _gitHubAppMigrationSummaryText, value);
    }

    /// <summary>Manueller Migrationsweg in nummerierten Schritten.</summary>
    public string GitHubAppMigrationManualText
    {
        get => _gitHubAppMigrationManualText;
        private set => SetProperty(ref _gitHubAppMigrationManualText, value);
    }

    /// <summary>Ob der Migrationsweg und die Detaildiagnose angezeigt werden sollen.</summary>
    public bool IsGitHubAppMigrationManualVisible
    {
        get => _isGitHubAppMigrationManualVisible;
        private set => SetProperty(ref _isGitHubAppMigrationManualVisible, value);
    }

    /// <summary>Wartezeit in Minuten zwischen dem erkannten Referenz-Schluss und dem automatischen Beenden der Aufgabe.</summary>
    public string ScmTaskCompletionWaitMinutes
    {
        get => _scmTaskCompletionWaitMinutes;
        set => SetProperty(ref _scmTaskCompletionWaitMinutes, value);
    }

    /// <summary>Das Trigger-Keyword, mit dem SCM-Ereignisse markiert werden (Standard: <c>$Softwareschmiede</c>).</summary>
    public string ScmTriggerKeyword
    {
        get => _scmTriggerKeyword;
        set => SetProperty(ref _scmTriggerKeyword, value);
    }

    /// <summary>Das Verzögerungs-Keyword, mit dem SCM-Ereignisse eine zeitversetzte Ausführung
    /// anfordern (Standard: <c>#verzögert</c>).</summary>
    public string ScmDelayKeyword
    {
        get => _scmDelayKeyword;
        set => SetProperty(ref _scmDelayKeyword, value);
    }

    /// <summary>Globales Limit paralleler CLI-Ausführungen für SCM-Ereignisse
    /// (leer = unbegrenzt; gültig: Ganzzahl ≥ 1).</summary>
    public string MaxParallelExecutions
    {
        get => _maxParallelExecutions;
        set => SetProperty(ref _maxParallelExecutions, value);
    }

    /// <summary>Gibt an, ob die automatische Issue-Aufbereitung aktiviert ist (Laufzeit-Schalter).</summary>
    public bool IsIssuePreparationEnabled
    {
        get => _isIssuePreparationEnabled;
        set
        {
            if (!SetProperty(ref _isIssuePreparationEnabled, value)) return;
            OnPropertyChanged(nameof(IsIssuePreparationFieldEnabled));
            OnPropertyChanged(nameof(IssuePreparationStatusText));
        }
    }

    /// <summary>Gibt an, ob die Analyseergebnisse zusätzlich als Issue-Kommentar dokumentiert werden.</summary>
    public bool IsIssuePreparationCommentEnabled
    {
        get => _isIssuePreparationCommentEnabled;
        set => SetProperty(ref _isIssuePreparationCommentEnabled, value);
    }

    /// <summary>Ausgewähltes Funktions-Plugin der Issue-Aufbereitung
    /// (<see cref="IssuePreparationAiPluginOption.PluginPrefix"/> = <c>null</c> bedeutet:
    /// Fallback auf die globale Standard-CLI).</summary>
    public IssuePreparationAiPluginOption? SelectedIssuePreparationAiPlugin
    {
        get => _selectedIssuePreparationAiPlugin;
        set => SetProperty(ref _selectedIssuePreparationAiPlugin, value);
    }

    /// <summary>Verfügbare KI-Plugin-Auswahl für die Aufbereitung, beginnend mit dem
    /// Standard-Eintrag für den Fallback auf die globale Standard-CLI.</summary>
    public ObservableCollection<IssuePreparationAiPluginOption> IssuePreparationAiPluginOptions { get; } = [];

    /// <summary>Überwachte Repositories mit Aufbereitungs-Auswahl (persistiertes Flag
    /// <see cref="GitRepository.IssuePreparationEnabled"/>).</summary>
    public ObservableCollection<IssuePreparationRepositoryEntry> IssuePreparationRepositories { get; } = [];

    /// <summary>Die Detail-Felder der Aufbereitung sind nur bei aktivierter Funktion bedienbar.</summary>
    public bool IsIssuePreparationFieldEnabled => IsIssuePreparationEnabled;

    /// <summary>Statuszeile des „Issue-Aufbereitung“-Bereichs im Ausklapp-Header.</summary>
    public string IssuePreparationStatusText => IsIssuePreparationEnabled ? "aktiviert" : "deaktiviert";

    /// <summary>Prompt-Anhang, der bei jeder SCM-Ereignisart an den Prompt angehängt wird (leer = keiner).</summary>
    public string ScmPromptAppendixGeneral
    {
        get => _scmPromptAppendixGeneral;
        set => SetProperty(ref _scmPromptAppendixGeneral, value);
    }

    /// <summary>Prompt-Anhang für SCM-Ereignisse aus Issue-Beschreibungen (leer = keiner).</summary>
    public string ScmPromptAppendixIssue
    {
        get => _scmPromptAppendixIssue;
        set => SetProperty(ref _scmPromptAppendixIssue, value);
    }

    /// <summary>Prompt-Anhang für SCM-Ereignisse aus Kommentaren auf Issues (leer = keiner).</summary>
    public string ScmPromptAppendixIssueComment
    {
        get => _scmPromptAppendixIssueComment;
        set => SetProperty(ref _scmPromptAppendixIssueComment, value);
    }

    /// <summary>Prompt-Anhang für SCM-Ereignisse aus Pull-Request-Beschreibungen (leer = keiner).</summary>
    public string ScmPromptAppendixPullRequest
    {
        get => _scmPromptAppendixPullRequest;
        set => SetProperty(ref _scmPromptAppendixPullRequest, value);
    }

    /// <summary>Prompt-Anhang für SCM-Ereignisse aus Kommentaren und Reviews auf Pull Requests (leer = keiner).</summary>
    public string ScmPromptAppendixPullRequestComment
    {
        get => _scmPromptAppendixPullRequestComment;
        set => SetProperty(ref _scmPromptAppendixPullRequestComment, value);
    }

    /// <summary>Editierbare Promptvorlagen.</summary>
    public ObservableCollection<PromptTemplateEntry> PromptTemplates { get; } = [];

    /// <summary>Lädt alle Einstellungen.</summary>
    public ICommand LoadCommand { get; }

    /// <summary>Speichert alle Einstellungen.</summary>
    public ICommand SaveCommand { get; }

    /// <summary>Verwirft alle nicht gespeicherten Einstellungen.</summary>
    public ICommand DiscardCommand { get; }

    /// <summary>Wird ausgelöst wenn der Nutzer ein SCM-Plugin wählt. Lädt die Einstellungsgruppen des Plugins.</summary>
    public ICommand ScmPluginSelectedCommand { get; }

    /// <summary>Wird ausgelöst wenn der Nutzer ein KI-Plugin wählt. Lädt die Einstellungsgruppen des Plugins.</summary>
    public ICommand AiPluginSelectedCommand { get; }

    /// <summary>Wird ausgelöst wenn der Nutzer im Plugins-Register einen Listeneintrag wählt. Lädt dessen Einstellungsgruppen.</summary>
    public ICommand PluginSelectedCommand { get; }

    /// <summary>Wird ausgelöst wenn der Nutzer im IDE-Plugins-Register einen Listeneintrag wählt. Lädt dessen Einstellungsgruppen.</summary>
    public ICommand IdePluginSelectedCommand { get; }

    /// <summary>Verschiebt das ausgewählte IDE-Plugin in der Reihenfolge nach oben.</summary>
    public ICommand IdePluginMoveUpCommand { get; }

    /// <summary>Verschiebt das ausgewählte IDE-Plugin in der Reihenfolge nach unten.</summary>
    public ICommand IdePluginMoveDownCommand { get; }

    /// <summary>Fügt eine neue Promptvorlage hinzu.</summary>
    public ICommand AddPromptTemplateCommand { get; }

    /// <summary>Entfernt eine Promptvorlage aus der Liste.</summary>
    public ICommand DeletePromptTemplateCommand { get; }

    /// <summary>Öffnet das nicht-modale Konsolentestfenster (Diagnose-Werkzeug für das CLI-Ausgabe-Replay).</summary>
    public ICommand OpenConsoleTestCommand { get; }

    /// <summary>Öffnet den geführten Wizard zur GitHub-App-Einrichtung auf dem Status-Server.</summary>
    public ICommand OpenGitHubAppSetupWizardCommand { get; }

    /// <inheritdoc cref="SettingsViewModel"/>
    public SettingsViewModel(
        AppSettingService settingService,
        WorkingDirectorySettingsService workingDirectoryService,
        DarkModeService darkModeService,
        IPluginManager pluginManager,
        PluginActivationService pluginActivationService,
        PluginSettingsService pluginSettingsService,
        PromptTemplateService promptTemplatesService,
        ProjectService projectService,
        ILogger<SettingsViewModel> logger,
        IDialogService dialogService,
        IServiceProvider serviceProvider,
        RemoteStatusConnectionInfo remoteStatusInfo,
        ICredentialStore credentialStore,
        IDatabasePathConfigurationService databasePathConfigurationService,
        IDatabasePathSwitchService databasePathSwitchService,
        IApplicationRestartService applicationRestartService,
        IGitHubAppAdminService? gitHubAppAdminService = null,
        ScmProcessingModeService? processingModeService = null,
        OrchestrationPromptService? orchestrationPromptService = null,
        IOrchestrationPluginCertificationService? orchestrationPluginCertificationService = null,
        SmartOrchestrationRuntimeStatus? smartOrchestrationRuntimeStatus = null)
    {
        _settingService = settingService;
        _workingDirectoryService = workingDirectoryService;
        _darkModeService = darkModeService;
        _pluginManager = pluginManager;
        _pluginActivationService = pluginActivationService;
        _pluginSettingsService = pluginSettingsService;
        _promptTemplatesService = promptTemplatesService;
        _projectService = projectService;
        _logger = logger;
        _dialogService = dialogService;
        _serviceProvider = serviceProvider;
        _remoteStatusInfo = remoteStatusInfo;
        _credentialStore = credentialStore;
        _databasePathConfigurationService = databasePathConfigurationService;
        _databasePathSwitchService = databasePathSwitchService;
        _applicationRestartService = applicationRestartService;
        _gitHubAppAdminService = gitHubAppAdminService;
        _processingModeService = processingModeService;
        _orchestrationPromptService = orchestrationPromptService;
        _orchestrationPluginCertificationService = orchestrationPluginCertificationService;
        _smartOrchestrationRuntimeStatus = smartOrchestrationRuntimeStatus;

        _designMode = darkModeService.Current;
        _darkModeService.ModeChanged += OnDarkModeChanged;
        _remoteStatusConnectionText = _remoteStatusInfo.BuildStatusText();
        _remoteStatusInfo.StateChanged += OnRemoteStatusStateChanged;
        // Live-Anzeige der Laufzeitdiagnose: Der RuntimeStatus besitzt ein echtes
        // Änderungsereignis; die geöffneten Einstellungen folgen neu entstehenden oder
        // verschwindenden Pull-Fehlern und Quarantänen damit ohne erneutes Laden.
        if (_smartOrchestrationRuntimeStatus is not null)
            _smartOrchestrationRuntimeStatus.Changed += OnSmartOrchestrationRuntimeStatusChanged;

        LoadCommand = new AsyncRelayCommand(LoadAsync);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => !IsCertificationProbeRunning && !IsPluginSwitchTransitionRunning);
        // „Verwerfen“ lädt alle Werte neu und darf deshalb niemals concurrent zu einer laufenden
        // Probe oder einem laufenden Übergang starten — sonst überschreibt der Reload die gerade
        // im Speichervorgang ermittelten Zustände. Das CanExecute-Gate entspricht exakt dem des
        // SaveCommand; die zustandsabhängige RelayCommand.Refresh()-Requery gilt damit automatisch.
        DiscardCommand = new AsyncRelayCommand(DiscardAsync, () => !IsCertificationProbeRunning && !IsPluginSwitchTransitionRunning);
        CancelCertificationProbeCommand = new RelayCommand(
            CancelCertificationProbe,
            () => IsCertificationProbeRunning && !_certificationProbeCancelRequested);
        ScmPluginSelectedCommand = new RelayCommand<IGitPlugin>(SelectPluginByReference);
        AiPluginSelectedCommand = new RelayCommand<IAiPlugin>(SelectPluginByReference);
        PluginSelectedCommand = new RelayCommand<PluginActivationEntry>(entry =>
        {
            if (entry is not null)
                LoadSelectedPluginSettings(entry);
        });
        IdePluginSelectedCommand = new RelayCommand<PluginActivationEntry>(entry =>
        {
            if (entry is not null)
                LoadSelectedIdePluginSettings(entry);
        });
        IdePluginMoveUpCommand = new RelayCommand<PluginActivationEntry>(entry => MoveIdePlugin(entry, -1), entry => CanMoveIdePlugin(entry, -1));
        IdePluginMoveDownCommand = new RelayCommand<PluginActivationEntry>(entry => MoveIdePlugin(entry, 1), entry => CanMoveIdePlugin(entry, 1));
        AddPromptTemplateCommand = new RelayCommand(AddPromptTemplate);
        DeletePromptTemplateCommand = new RelayCommand<PromptTemplateEntry>(DeletePromptTemplate, entry => entry is not null);
        OpenConsoleTestCommand = new AsyncRelayCommand(OpenConsoleTestAsync);
        OpenGitHubAppSetupWizardCommand = new AsyncRelayCommand(OpenGitHubAppSetupWizardAsync);
        UpdateProcessingModeHint();
    }

    private async Task OpenConsoleTestAsync(CancellationToken ct)
    {
        try
        {
            var viewModel = _serviceProvider.GetRequiredService<ConsoleTestViewModel>();
            await _dialogService.ShowConsoleTestDialogAsync(viewModel, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Das Konsolentestfenster konnte nicht geöffnet werden.");
            ErrorMessage = $"Konsolentestfenster konnte nicht geöffnet werden: {ex.Message}";
        }
    }

    private async Task OpenGitHubAppSetupWizardAsync(CancellationToken ct)
    {
        try
        {
            ErrorMessage = null;
            var viewModel = _serviceProvider.GetRequiredService<GitHubAppSetupWizardViewModel>();
            var saved = await _dialogService.ShowGitHubAppSetupWizardAsync(viewModel, ct);
            if (!saved)
                return;

            await RefreshGitHubAppSetupStatusAsync(ct);
            SuccessMessage = IsGitHubAppSetupIncomplete
                ? "Die GitHub-App-Daten wurden übertragen, aber der Server meldet noch keine vollständige Einrichtung."
                : "Die GitHub-App-Anbindung wurde erfolgreich auf dem Status-Server eingerichtet.";
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Der Wizard zur GitHub-App-Einrichtung konnte nicht geöffnet werden.");
            ErrorMessage = $"Der Wizard zur GitHub-App-Einrichtung konnte nicht geöffnet werden: {ex.Message}";
        }
    }

    private async Task RefreshGitHubAppSetupStatusAsync(CancellationToken ct)
    {
        if (_gitHubAppAdminService is null)
            return;

        var result = await _gitHubAppAdminService.GetStatusAsync(ct);
        if (result.Success && result.Value is not null)
        {
            var status = result.Value;
            _gitHubAppSetupConfirmed = status.IsComplete;
            IsGitHubAppSetupIncomplete = !status.IsComplete;
            GitHubAppSetupStatusText = status.IsComplete
                ? "Die GitHub-App-Anbindung ist auf dem Status-Server vollständig eingerichtet."
                : status.TotalCount == 0
                    ? "Auf dem Status-Server ist noch keine GitHub-App eingerichtet."
                    : "Die GitHub-App-Anbindung auf dem Status-Server ist unvollständig.";
            UpdateObservationModeHint();
            await RefreshGitHubAppMigrationDiagnosticsAsync(ct);
            return;
        }

        // Ein unbekannter oder nicht abfragbarer Serverzustand wird nicht fälschlich als
        // unvollständige GitHub-App-Konfiguration markiert; der Hinweis erklärt stattdessen,
        // warum der Status gerade nicht festgestellt werden kann.
        _gitHubAppSetupConfirmed = false;
        IsGitHubAppSetupIncomplete = false;
        GitHubAppSetupStatusText = result.ErrorMessage
            ?? "Der Einrichtungsstatus der GitHub-App kann derzeit nicht abgefragt werden.";
        GitHubAppMigrationEventItems.Clear();
        GitHubAppMigrationSummaryText = "Die Migrationsdiagnose kann ohne Einrichtungsstatus nicht geladen werden.";
        GitHubAppMigrationManualText = string.Empty;
        IsGitHubAppMigrationManualVisible = false;
        UpdateObservationModeHint();
    }

    private async Task RefreshGitHubAppMigrationDiagnosticsAsync(CancellationToken ct)
    {
        if (_gitHubAppAdminService is null)
            return;

        var result = await _gitHubAppAdminService.GetMigrationDiagnosticsAsync(ct);
        GitHubAppMigrationEventItems.Clear();
        if (!result.Success || result.Value is null)
        {
            GitHubAppMigrationSummaryText = result.ErrorMessage
                ?? "Die Migrationsdiagnose der GitHub-App kann derzeit nicht abgefragt werden.";
            GitHubAppMigrationManualText = string.Empty;
            IsGitHubAppMigrationManualVisible = false;
            return;
        }

        var diagnostics = result.Value;
        foreach (var connection in diagnostics.Connections)
            foreach (var eventType in connection.EventTypes)
                GitHubAppMigrationEventItems.Add(new SettingsGitHubAppMigrationItem(
                    connection.Name,
                    eventType.EventType,
                    eventType.CanDeliver,
                    eventType.MissingRequirements));

        if (diagnostics.Connections.Length == 0)
        {
            GitHubAppMigrationSummaryText = "Ohne serverseitige GitHub-App-Anbindung kann keine Ereignismigration geprüft werden.";
            GitHubAppMigrationManualText = string.Empty;
            IsGitHubAppMigrationManualVisible = false;
            return;
        }

        var requiresMigration = diagnostics.Connections.Any(connection => connection.RequiresMigration);
        var metadataErrors = diagnostics.Connections
            .Where(connection => !string.IsNullOrWhiteSpace(connection.MetadataError))
            .Select(connection => $"{connection.Name}: {connection.MetadataError}")
            .ToArray();
        GitHubAppMigrationSummaryText = requiresMigration
            ? "Die GitHub-App ist noch nicht für alle erweiterten Ereignisse migriert. Die fehlenden Berechtigungen und Webhook-Abonnements sind unten aufgeführt."
                + (metadataErrors.Length == 0 ? string.Empty : " Metadatenhinweis: " + string.Join(" ", metadataErrors))
            : "Die GitHub-App ist für alle erweiterten Ereignisse migriert und kann sie zustellen.";

        GitHubAppMigrationManualText = string.Join(
            Environment.NewLine,
            diagnostics.ManualSteps.Select((step, index) => $"{index + 1}. {step}"));
        IsGitHubAppMigrationManualVisible = requiresMigration;
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        IsLoading = true;
        ErrorMessage = null;

        try
        {
            _workingDirectory = await _workingDirectoryService.GetWorkingDirectoryAsync(ct);
            OnPropertyChanged(nameof(WorkingDirectory));

            _defaultAiPlugin = await _settingService.GetSettingAsync(AppSettingService.DefaultAiPluginKey, ct);
            OnPropertyChanged(nameof(DefaultAiPlugin));

            var savedMode = await _settingService.GetSettingAsync(AppSettingService.DesignModeKey, ct);
            _designMode = savedMode ?? _darkModeService.Current;
            OnPropertyChanged(nameof(DesignMode));

            ScmPlugins = _pluginManager.GetSourceCodeManagementPlugins();
            OnPropertyChanged(nameof(ScmPlugins));

            AiPlugins = _pluginManager.GetDevelopmentAutomationPlugins();
            OnPropertyChanged(nameof(AiPlugins));

            IdePlugins = _pluginManager.GetIdePlugins();
            OnPropertyChanged(nameof(IdePlugins));

            await LoadPluginActivationAsync(ct);
            await LoadIdePluginActivationAsync(ct);

            var savedScmPluginName = await _settingService.GetSettingAsync(AppSettingService.DefaultScmPluginKey, ct);
            _defaultScmPlugin = ScmPlugins.FirstOrDefault(p => p.PluginName == savedScmPluginName)
                ?? ScmPlugins.FirstOrDefault();
            OnPropertyChanged(nameof(DefaultScmPlugin));

            await LoadPromptTemplatesAsync(ct);

            IsScmMonitoringEnabled = await _settingService.GetScmMonitoringEnabledAsync(ct);
            IsScmTaskCompletionEnabled = await _settingService.GetScmTaskCompletionEnabledAsync(ct);

            // Remote-Übersicht: Schalter, Server-URL, Anzeigename, Instanz-ID und Token;
            // die Instanz-ID wird bei aktivierter Übersicht systemseitig erzeugt.
            IsRemoteStatusEnabled = await _settingService.GetRemoteStatusEnabledAsync(ct);
            RemoteStatusUrl = await _settingService.GetRemoteStatusUrlAsync(ct) ?? string.Empty;
            RemoteStatusInstanceName = await _settingService.GetRemoteStatusInstanceNameAsync(ct) ?? string.Empty;
            RemoteStatusInstanceId = IsRemoteStatusEnabled
                ? await _settingService.GetOrCreateRemoteStatusInstanceIdAsync(ct)
                : (await _settingService.GetSettingAsync(AppSettingService.RemoteStatusInstanceIdKey, ct)) ?? string.Empty;
            RemoteStatusToken = _credentialStore.GetCredential(
                AppSettingService.RemoteStatusRelayTokenCredentialTarget) ?? string.Empty;
            RemoteStatusSmartToken = _credentialStore.GetCredential(
                AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget) ?? string.Empty;
            RemoteStatusConnectionText = _remoteStatusInfo.BuildStatusText();
            ScmTaskCompletionWaitMinutes = (await _settingService.GetScmTaskCompletionWaitMinutesAsync(ct))
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
            ScmTriggerKeyword = await _settingService.GetScmTriggerKeywordAsync(ct);
            ScmDelayKeyword = await _settingService.GetScmDelayKeywordAsync(ct);

            var globalLimit = await _settingService.GetIntSettingAsync(ScmEventExecutionLimitService.GlobalLimitKey, ct);
            MaxParallelExecutions = globalLimit is >= 1
                ? globalLimit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : string.Empty;

            // Issue-Aufbereitung: Funktionsschalter, Funktions-Plugin (leer = globale
            // Standard-CLI), Repository-Auswahl und Kommentar-Schalter.
            IsIssuePreparationEnabled = await _settingService.GetScmIssuePreparationEnabledAsync(ct);
            IsIssuePreparationCommentEnabled = await _settingService.GetScmIssuePreparationCommentEnabledAsync(ct);
            var preparationPrefix = await _settingService.GetScmIssuePreparationPluginPrefixAsync(ct);
            IssuePreparationAiPluginOptions.Clear();
            IssuePreparationAiPluginOptions.Add(IssuePreparationAiPluginOption.Default);
            foreach (var aiPlugin in AiPlugins)
                IssuePreparationAiPluginOptions.Add(new IssuePreparationAiPluginOption(aiPlugin.PluginPrefix, aiPlugin.PluginName));
            SelectedIssuePreparationAiPlugin = IssuePreparationAiPluginOptions
                .FirstOrDefault(x => string.Equals(x.PluginPrefix, preparationPrefix, StringComparison.Ordinal))
                ?? IssuePreparationAiPluginOption.Default;

            IssuePreparationRepositories.Clear();
            foreach (var repository in await _projectService.GetAllRepositoriesAsync(ct))
                IssuePreparationRepositories.Add(new IssuePreparationRepositoryEntry(repository, repository.IssuePreparationEnabled));
            _aiPluginParallelLimit.Clear();
            var pluginLimitValues = await _settingService.GetSettingsAsync(
                AiPlugins.Select(x => ScmEventExecutionLimitService.PluginLimitKey(x.PluginPrefix)).ToList(), ct);
            foreach (var aiPlugin in AiPlugins)
                _aiPluginParallelLimit[aiPlugin.PluginPrefix] =
                    pluginLimitValues.GetValueOrDefault(ScmEventExecutionLimitService.PluginLimitKey(aiPlugin.PluginPrefix));

            var promptAppend = await _settingService.GetScmPromptAppendicesAsync(ct);
            ScmPromptAppendixGeneral = promptAppend.GetValueOrDefault(AppSettingService.ScmPromptAppendGeneralKey) ?? string.Empty;
            ScmPromptAppendixIssue = promptAppend.GetValueOrDefault(AppSettingService.ScmPromptAppendIssueKey) ?? string.Empty;
            ScmPromptAppendixIssueComment = promptAppend.GetValueOrDefault(AppSettingService.ScmPromptAppendIssueCommentKey) ?? string.Empty;
            ScmPromptAppendixPullRequest = promptAppend.GetValueOrDefault(AppSettingService.ScmPromptAppendPullRequestKey) ?? string.Empty;
            ScmPromptAppendixPullRequestComment = promptAppend.GetValueOrDefault(AppSettingService.ScmPromptAppendPullRequestCommentKey) ?? string.Empty;

            // Die öffentlichen Setter benachrichtigen die abgeleiteten Anzeige-Properties
            // (Sichtbarkeit, Enabled, Panel-Status) — nach „Verwerfen“ bleibt die UI sonst
            // auf dem Stand der verworfenen Auswahl.
            SelectedBackmergeMode = ScmBackmergeModeOption.ForMode(await _settingService.GetScmBackmergeModeAsync(ct));
            SelectedAccountMode = ScmAccountModeOption.ForMode(await _settingService.GetScmAccountModeAsync(ct));
            SelectedObservationMode = ScmObservationModeOption.ForMode(await _settingService.GetScmObservationModeAsync(ct));

            // Globaler Verarbeitungsmodus, zertifizierter Plugin-Katalog und globaler
            // Orchestrierungs-Prompt. Der interne Testschalter der Schritte 1–6 wird hier nicht
            // mehr als anwenderwirksame Einstellung angezeigt; die Migration schreibt klassisch.
            _persistedProcessingMode = await _settingService.GetScmProcessingModeAsync(ct);
            OnPropertyChanged(nameof(WorkItemsExecuteStatusText));
            SelectedProcessingMode = ScmProcessingModeOption.ForMode(_persistedProcessingMode);
            _persistedOrchestrationPluginId = await _settingService.GetScmOrchestrationPluginIdAsync(ct);
            _smartOrchestrationRuntimeStatus?.SetActivePlugin(_persistedOrchestrationPluginId);
            OrchestrationPluginOptions.Clear();
            var certifiedPlugins = _orchestrationPluginCertificationService?.GetCertifiedPlugins()
                ?? [new OrchestrationPluginOption(AppSettingService.DefaultOrchestrationPluginId, "GitHub Copilot CLI", "1.0.125")];
            foreach (var plugin in certifiedPlugins)
                OrchestrationPluginOptions.Add(new OrchestrationPluginSelectionOption(plugin.PluginId, BuildOrchestrationPluginLabel(plugin)));
            if (OrchestrationPluginOptions.All(x => x.PluginId != _persistedOrchestrationPluginId))
            {
                var persistedDisplayName = OrchestrationPluginDisplayNames.Resolve(_persistedOrchestrationPluginId);
                var orphanedLabel = string.Equals(persistedDisplayName, _persistedOrchestrationPluginId, StringComparison.Ordinal)
                    ? "Unbekannte frühere Auswahl (nicht zertifiziert)"
                    : "Nicht zertifiziert: " + persistedDisplayName;
                OrchestrationPluginOptions.Add(new OrchestrationPluginSelectionOption(_persistedOrchestrationPluginId, orphanedLabel));
            }
            SelectedOrchestrationPlugin = OrchestrationPluginOptions.FirstOrDefault(x => x.PluginId == _persistedOrchestrationPluginId)
                ?? OrchestrationPluginOptions.FirstOrDefault();
            GlobalOrchestrationPrompt = _orchestrationPromptService is null
                ? string.Empty
                : await _orchestrationPromptService.GetAsync(ct);
            _persistedGlobalOrchestrationPrompt = GlobalOrchestrationPrompt ?? string.Empty;
            UpdateProcessingModeHint();
            UpdateEffectiveProcessingModeStatusText();
            await RefreshOrchestrationTransitionStatusAsync(ct);

            SelectedScmTaskCompletionCheckmode = ScmTaskCompletionCheckModeOption.ForMode(
                await _settingService.GetScmTaskCompletionCheckModeAsync(ct));
            IsScmBackmergeDraftActivation = await _settingService.GetScmBackmergeDraftActivationAsync(ct);
            IsScmBackmergeAdminMerge = await _settingService.GetScmBackmergeAdminMergeAsync(ct);

            var updateSettings = await _settingService.GetUpdateSettingsAsync(ct);
            _selectedUpdateMode = UpdateModeOption.ForMode(updateSettings.Mode);
            OnPropertyChanged(nameof(SelectedUpdateMode));
            SelectedUpdatePath = UpdatePathOption.ForPath(updateSettings.UpdatePath);

            // Datenbankpfad: Modus und konfigurierten Pfad aus der Bootstrap-Konfiguration lesen,
            // den wirksamen Pfad mit denselben Eingaben wie beim Start auflösen.
            var databasePathConfiguration = _databasePathConfigurationService.Load();
            SelectedDatabasePathMode = DatabasePathModeOption.ForMode(databasePathConfiguration.Mode);
            CustomDatabasePath = databasePathConfiguration.CustomPath;
            EffectiveDatabasePath = _databasePathConfigurationService.GetEffectiveDatabasePath();

            await RefreshGitHubAppSetupStatusAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Laden der Einstellungen.");
            ErrorMessage = $"Fehler beim Laden: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        ErrorMessage = null;
        SuccessMessage = null;
        // Die Abbruch-Attribution gilt ausschließlich der Probe des aktuellen Speichervorgangs:
        // Sie wird zu Beginn jedes Saves zurückgesetzt, damit ein späterer, anderweitig
        // verursachter OperationCanceledException niemals als Probe-Abbruch fehlinterpretiert wird.
        _certificationProbeCancelRequested = false;
        var devinSessionRenewalSaved = false;
        var globalOrchestrationPromptChanged = false;

        try
        {
            if (!ValidateRequiredFields())
                return;

            if (SelectedUpdateMode is not { Mode: var updateMode })
            {
                ErrorMessage = "Der ausgewählte Update-Modus ist ungültig.";
                return;
            }

            if (SelectedUpdatePath is not { Path: var updatePath })
            {
                ErrorMessage = "Der ausgewählte Update-Pfad ist ungültig.";
                return;
            }

            if (SelectedBackmergeMode is not { Mode: var backmergeMode })
            {
                ErrorMessage = "Der ausgewählte Backmerge-Modus ist ungültig.";
                return;
            }

            if (SelectedAccountMode is not { Mode: var accountMode })
            {
                ErrorMessage = "Der ausgewählte Überwachungsmodus ist ungültig.";
                return;
            }

            if (SelectedObservationMode is not { Mode: var observationMode })
            {
                ErrorMessage = "Der ausgewählte Beobachtungsmodus ist ungültig.";
                return;
            }

            if (SelectedScmTaskCompletionCheckmode is not { Mode: var checkMode })
            {
                ErrorMessage = "Der ausgewählte Prüfmodus ist ungültig.";
                return;
            }

            if (SelectedDatabasePathMode is not { Mode: var databasePathMode })
            {
                ErrorMessage = "Der ausgewählte Datenbankpfad-Modus ist ungültig.";
                return;
            }

            if (!ValidateCustomDatabasePath(databasePathMode))
                return;

            if (SelectedProcessingMode is not { Mode: var processingMode })
            {
                ErrorMessage = "Der ausgewählte Verarbeitungsmodus ist ungültig.";
                return;
            }

            var orchestrationPluginId = SelectedOrchestrationPlugin?.PluginId ?? AppSettingService.DefaultOrchestrationPluginId;
            if (processingMode == ScmProcessingMode.SmartOrchestration && string.IsNullOrWhiteSpace(orchestrationPluginId))
            {
                ErrorMessage = "Für die Smarte Orchestrierung muss ein zertifiziertes Orchestrierungs-Plugin ausgewählt sein.";
                return;
            }

            try
            {
                OrchestrationPromptValidator.Validate(GlobalOrchestrationPrompt);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ErrorMessage = ex.Message;
                return;
            }

            // Das smarte Aktivierungs-Gating wird vor dem ersten Schreiben anderer Einstellungen
            // geprüft, damit eine Verweigerung nicht als halb gespeicherter Einstellungsdialog
            // erscheint. Der eigentliche Moduswechsel erfolgt ausschließlich über den zentralen
            // Fachdienst (inkl. Watermark und kontrolliertem Abschluss).
            if (_processingModeService is not null)
            {
                // Der im selben Speichervorgang wirksam werdende Devin-Executable-Pfad: Nur wenn
                // gerade die Devin-Plugin-Einstellungen im Dialog ausgewählt sind, werden ihre
                // Formularwerte in diesem Vorgang überhaupt persistiert (SavePluginSettingsAsync
                // speichert ausschließlich das ausgewählte Plugin). Dann muss die Probe zwingend
                // diesen noch ungespeicherten Zielwert prüfen — niemals den alten persistierten
                // Stand. null bedeutet: In diesem Speichervorgang wird der Pfad nicht verändert.
                string? devinExecutablePathOverride = null;
                if (_selectedPlugin is not null
                    && string.Equals(_selectedPlugin.Plugin.PluginPrefix, "Softwareschmiede.Devin", StringComparison.Ordinal))
                {
                    var devinPathEntry = _selectedPluginSettings
                        .SelectMany(g => g.Entries)
                        .FirstOrDefault(e => string.Equals(e.Field.Key, "ExecutablePath", StringComparison.Ordinal));
                    if (devinPathEntry is not null)
                        devinExecutablePathOverride = devinPathEntry.Value ?? string.Empty;
                }

                // Sichtbarer Zertifizierungs-Wartezustand: Die Devin-Aktivierungsprobe kann wegen des
                // einen kontrollierten Probe-Modellturns bis zu ca. 3 Minuten dauern. In dieser Zeit
                // sind Speichern und Pluginwechsel deaktiviert; allein die explizite Schaltfläche
                // `Probe abbrechen` beendet die Probe kontrolliert ohne Ergebnis. Der Zustand
                // wird nur aktiviert, wenn das Gate für diesen Speichervorgang tatsächlich erforderlich
                // ist — analog der requiresGate-Logik des Fachdienstes (Moduswechsel in smart,
                // Pluginwechsel im bereits wirksamen smarten Modus oder eine reine Pfadänderung
                // der wirksamen Devin-Executable). Bleibt der bereits wirksame smarte Devin-Modus
                // einschließlich des Pfads unverändert, läuft keine Probe; ein Wartehinweis samt
                // Abbruchschaltfläche wäre dort eine Scheinaktion. Bis der Fachdienst den
                // tatsächlichen Probestart meldet, erscheint nur die neutrale Vorprüfungsphase —
                // die Abbruchschaltfläche gehört ausschließlich der echten Probefase an: Sobald
                // das Gate verbindlich erfolgreich ist, meldet der Fachdienst den Phasenübergang
                // und der neutrale, nicht mehr abbruchbare Übergangszustand der koordinierten
                // Beendigung tritt an ihre Stelle.
                var gateRequired = _persistedProcessingMode != ScmProcessingMode.SmartOrchestration
                    || !string.Equals(_persistedOrchestrationPluginId, orchestrationPluginId, StringComparison.Ordinal);
                var devinExecutablePathChangedForSave = false;
                if (devinExecutablePathOverride is not null && IsDevinPluginSelected)
                {
                    // Reine Pfadänderung im wirksamen smarten Devin-Modus: Die künftig wirksame
                    // Installation ist nicht die zuletzt geprüfte. Der Vergleichsstand ist exakt
                    // der persistierte Credential-Wert, den SavePluginSettingsAsync anschließend
                    // mit dem Formularwert überschreibt.
                    var persistedDevinPath = _credentialStore.GetCredential(DevinOrchestrationSettingKeys.ConfiguredExecutablePathSettingKey) ?? string.Empty;
                    devinExecutablePathChangedForSave = !string.Equals(persistedDevinPath, devinExecutablePathOverride, StringComparison.Ordinal);
                    gateRequired = gateRequired || devinExecutablePathChangedForSave;
                }
                // Die reine Pfadänderung bei unveränderter Plugin-Auswahl ist fachlich kein
                // Pluginwechsel: Der Übergang ist derselbe kontrollierte Neuaufbau, aber alle
                // anwendersichtigen Texte des Vorgangs (Probe, Übergang, Fehler) müssen die
                // tatsächliche Ursache benennen, statt einen Wechsel des Plugins zu behaupten.
                var isDevinExecutablePathOnlyRenewal = devinExecutablePathChangedForSave
                    && processingMode == ScmProcessingMode.SmartOrchestration
                    && _persistedProcessingMode == ScmProcessingMode.SmartOrchestration
                    && string.Equals(_persistedOrchestrationPluginId, orchestrationPluginId, StringComparison.Ordinal);
                _isDevinExecutablePathOnlyRenewal = isDevinExecutablePathOnlyRenewal;
                var probeWaitState = processingMode == ScmProcessingMode.SmartOrchestration && IsDevinPluginSelected && gateRequired;
                // Der neutrale Übergangs-Wartezustand gilt für jeden Pluginwechsel im bereits
                // wirksamen smarten Modus — in beiden Richtungen, unabhängig davon, ob das
                // Ziel-Plugin Devin ist. Er erscheint von Beginn des Wechselvorgangs an; während
                // einer etwaig vorgeschalteten Devin-Probe überlagert die Probeanzeige ihn textlich.
                var pluginSwitchInActiveSmartModeForWait = processingMode == ScmProcessingMode.SmartOrchestration
                    && _persistedProcessingMode == ScmProcessingMode.SmartOrchestration
                    && (!string.Equals(_persistedOrchestrationPluginId, orchestrationPluginId, StringComparison.Ordinal)
                        || devinExecutablePathChangedForSave);
                if (probeWaitState)
                {
                    _certificationProbeCancelRequested = false;
                    _certificationProbeActuallyStarted = false;
                    // Bis zum gemeldeten Probestart läuft nur die neutrale Vorprüfungsphase —
                    // die Probe selbst (und damit ihre Abbruchschaltfläche) beginnt erst mit der
                    // CertificationProbeStarted-Phasenmeldung des Fachdienstes.
                    IsActivationPrecheckRunning = true;
                }
                if (pluginSwitchInActiveSmartModeForWait)
                    IsPluginSwitchTransitionRunning = true;

                // Phasenrückmeldung des Fachdienstes: Erst nachdem die Gate-Validierung verbindlich
                // erfolgreich abgeschlossen ist, beginnt die koordinierte Beendigung. Genau dort endet
                // die abbruchbare Probefase — die Abbruchschaltfläche verschwindet und kann den
                // atomaren Pluginwechsel nicht mehr halb abbrechen. Der Wechsel in den
                // Übergangszustand erfolgt vor dem Verlassen des Probezustands, damit der
                // Wartebereich niemals zwischendurch einbricht. Die Progress-Instanz führt die
                // Meldung auf dem UI-Thread aus (Erzeugung hier im UI-Kontext); die aktive-Flagge
                // verhindert, dass eine verspätet zugestellte Meldung nach dem Abschluss des
                // Vorgangs noch einen verwaisten Wartezustand hinterlässt.
                var modeChangeActive = true;
                var phaseProgress = new Progress<ScmProcessingModeChangePhase>(phase =>
                {
                    if (!Volatile.Read(ref modeChangeActive))
                        return;
                    if (phase == ScmProcessingModeChangePhase.CertificationProbeStarted)
                    {
                        // Der Probestart ist nur dann ein sichtbarer Probe-Wartezustand, wenn
                        // dieser Vorgang überhaupt den Devin-Probepfad gebunden hat: Der Fachdienst
                        // meldet den Start der Plugin-Validierung pluginneutral — auch die billige
                        // Validierung eines Nicht-Devin-Zielplugins im Wechsel weg von Devin ist
                        // fachlich eine „Probe", aber niemals die minutenlange Devin-Aktivierungsprobe,
                        // für die Wartezustand und Abbruchschaltfläche existieren. Für sie darf
                        // zu keinem Zeitpunkt ein Probe-Zustand vorgetäuscht werden.
                        if (!probeWaitState)
                            return;
                        // Erst jetzt — mit dem verbindlich gemeldeten tatsächlichen Probestart —
                        // erscheint der Probe-Wartezustand samt Abbruchschaltfläche. Die zuvor
                        // angezeigte neutrale Vorprüfungsphase endet genau hier.
                        _certificationProbeActuallyStarted = true;
                        IsActivationPrecheckRunning = false;
                        IsCertificationProbeRunning = true;
                        return;
                    }
                    if (phase != ScmProcessingModeChangePhase.PluginSwitchTermination)
                        return;
                    // Mit dem verbindlichen Gate-Erfolg endet die Probe-Attribution endgültig:
                    // Ein ab hier auftretender OperationCanceledException stammt nicht mehr aus
                    // der Probe-Abbruchschaltfläche und darf nicht als Probe-Abbruch gemeldet werden.
                    _certificationProbeCancelRequested = false;
                    IsPluginSwitchTransitionRunning = true;
                    IsActivationPrecheckRunning = false;
                    IsCertificationProbeRunning = false;
                });

                // Das gate-eigene Abbruchtoken der Aktivierungs-Gate-/Probephase: Es wird zusätzlich
                // zum äußeren Token an den Moduswechsel gereicht und ausschließlich dort innerhalb
                // der Gate-Validierung beobachtet. Dadurch wirkt der Abbruchklick auch dann, wenn die
                // teure Probe noch nicht gestartet ist (billige Vorprüfungen laufen noch) — und er
                // kann nach dem verbindlichen Gate-Erfolg den atomaren Pluginwechsel niemals erreichen,
                // weil der Fachdienst das Token nur der Gate-Phase mitgibt.
                _probeGateCancellation?.Dispose();
                _probeGateCancellation = new CancellationTokenSource();

                ScmProcessingModeChangeResult modeChange;
                try
                {
                    modeChange = await _processingModeService.ChangeModeAsync(processingMode, orchestrationPluginId, phaseProgress, ct, _probeGateCancellation.Token, devinExecutablePathOverride);
                }
                catch (OperationCanceledException) when (_certificationProbeCancelRequested)
                {
                    // Verständlicher Reset nach dem expliziten Probe-Abbruch: Der Moduswechsel ist der
                    // erste Schreibschritt, daher wurde noch keine Einstellung übernommen; die bisher
                    // wirksame Auswahl bleibt unverändert und ein erneutes Speichern startet eine neue Probe.
                    // Der bewusste Abbruch der Anwenderin ist kein Fehler — er wird deshalb über den
                    // neutralen Bestätigungskanal statt als rote Fehlermeldung angezeigt. Die
                    // Benennung folgt ehrlich der tatsächlich erreichten Phase: War die Probe noch
                    // gar nicht gestartet (Vorprüfungen liefen noch), wurde keine Probe abgebrochen.
                    SuccessMessage = _certificationProbeActuallyStarted
                        ? "Die Aktivierungsprobe wurde abgebrochen. Es wurde nichts gespeichert — die bisher wirksame Auswahl bleibt unverändert. Sie können die Probe jederzeit erneut starten, indem Sie wieder speichern."
                        : "Die Aktivierungsprüfung wurde abgebrochen, bevor die eigentliche Probe Ihrer Devin-Installation gestartet ist. Es wurde nichts gespeichert — die bisher wirksame Auswahl bleibt unverändert. Sie können die Prüfung jederzeit erneut starten, indem Sie wieder speichern.";
                    return;
                }
                finally
                {
                    Volatile.Write(ref modeChangeActive, false);
                    IsCertificationProbeRunning = false;
                    IsActivationPrecheckRunning = false;
                    IsPluginSwitchTransitionRunning = false;
                    _isDevinExecutablePathOnlyRenewal = false;
                    _probeGateCancellation.Dispose();
                    _probeGateCancellation = null;
                }

                if (!modeChange.Succeeded)
                {
                    // Die vollständigen Verweigerungsgründe stehen entdoppelt an genau einer Stelle:
                    // inline im Abschnitt „Verarbeitungsmodus" mit einheitlichen Aufzählungspunkten ab
                    // der ersten Zeile. Das Fehlerbanner trägt nur noch die situationsabhängige
                    // Überschrift mit Verweis auf diese Stelle. Bei bereits wirksamem smartem Modus
                    // ist der fehlgeschlagene Vorgang der Pluginwechsel — die Überschrift darf dann
                    // nicht fälschlich eine fehlgeschlagene Aktivierung behaupten, denn der bestehende
                    // smarte Betrieb läuft unverändert weiter.
                    SmartOrchestrationGateText = "• " + string.Join("\n• ", modeChange.Reasons);
                    if (probeWaitState && !_certificationProbeActuallyStarted)
                    {
                        // Ehrliche Phasenbenennung bei früher Verweigerung: Die teure Probe wurde
                        // aus Zeitersparnis gar nicht gestartet, weil bereits die vorgeschalteten
                        // Voraussetzungen nicht erfüllt sind — die Installation ist damit weder
                        // geprüft noch verworfen, sondern schlicht ungeprüft geblieben.
                        SmartOrchestrationGateText += "\n• Die Aktivierungsprobe Ihrer Devin-Installation wurde aus Zeitersparnis noch nicht gestartet, weil bereits die vorgeschalteten Voraussetzungen nicht erfüllt sind. Ihre Installation wurde daher noch nicht geprüft.";
                    }
                    SmartOrchestrationGateDiagnosticsText = string.IsNullOrWhiteSpace(modeChange.CertificationCheckId)
                        ? null
                        : "Prüfpunkt der Plugin-Kompatibilitätsprobe: " + modeChange.CertificationCheckId;
                    IsProcessingModeWarning = true;
                    // Die Laufzeitdiagnose wird auch im Verweigerungspfad verbindlich frisch
                    // eingelesen: Gerade ein fehlgeschlagener Pluginwechsel ist der Moment, in dem
                    // eine Quarantäne entstanden sein kann. Die Aktualisierung berührt nur die
                    // Laufzeitzeilen — die soeben geschriebenen Verweigerungsgründe bleiben stehen.
                    UpdateSmartOrchestrationRuntimeLines();
                    var pluginSwitchInActiveSmartMode = processingMode == ScmProcessingMode.SmartOrchestration
                        && _persistedProcessingMode == ScmProcessingMode.SmartOrchestration;
                    // Die reine Pfadänderung ist kein Pluginwechsel: Die Überschrift des
                    // Fehlerbanners benennt die tatsächlich gescheiterte Änderung der
                    // Devin-Installation — die bisherige Installation läuft unverändert weiter.
                    ErrorMessage = isDevinExecutablePathOnlyRenewal
                        ? "Die Änderung der Devin-Installation konnte nicht durchgeführt werden — der bisherige smarte Betrieb mit der bisherigen Installation bleibt unverändert. Die vollständigen Gründe stehen im Abschnitt „Verarbeitungsmodus“."
                        : pluginSwitchInActiveSmartMode
                            ? "Der Wechsel des Orchestrierungs-Plugins konnte nicht durchgeführt werden — der bisherige smarte Betrieb bleibt unverändert. Die vollständigen Gründe stehen im Abschnitt „Verarbeitungsmodus“."
                            : processingMode == ScmProcessingMode.SmartOrchestration
                                ? "Die Smarte Orchestrierung kann nicht aktiviert werden. Die vollständigen Gründe stehen im Abschnitt „Verarbeitungsmodus“."
                                : "Der Verarbeitungsmodus konnte nicht gewechselt werden. Die vollständigen Gründe stehen im Abschnitt „Verarbeitungsmodus“.";
                    return;
                }

                devinSessionRenewalSaved = devinExecutablePathChangedForSave
                    && processingMode == ScmProcessingMode.SmartOrchestration
                    && _persistedProcessingMode == ScmProcessingMode.SmartOrchestration
                    && string.Equals(_persistedOrchestrationPluginId, orchestrationPluginId, StringComparison.Ordinal);

                // Nach einem erfolgreichen Wechsel sind etwaige frühere Verweigerungsgründe
                // und ihre Warnfärbung gegenstandslos: Der Gate-Bereich wird vollständig auf
                // die neutrale, aus der aktuellen Auswahl abgeleitete Voraussetzungsanzeige
                // zurückgesetzt — sonst stünden überholte Fehleraufzählungen in roter Färbung
                // unmittelbar neben der Erfolgsmeldung des Speicherns. Die Ableitung deckt
                // auch die Gate-Diagnose ab, die dabei ebenfalls entfernt wird.
                UpdateProcessingModeHint();
                _persistedProcessingMode = modeChange.EffectiveMode;
                OnPropertyChanged(nameof(WorkItemsExecuteStatusText));
                _persistedOrchestrationPluginId = orchestrationPluginId;
                if (modeChange.ControlledCompletionStarted)
                    await RefreshOrchestrationTransitionStatusAsync(ct);
            }
            else
            {
                // Test-/Fallbackpfad ohne produktive DI: Der produktive Pfad verwendet immer
                // ScmProcessingModeService und damit Gating, Watermark und kontrollierten Abschluss.
                await _settingService.SetScmProcessingModeAsync(processingMode, ct);
                await _settingService.SetScmOrchestrationPluginIdAsync(orchestrationPluginId, ct);
                _persistedProcessingMode = processingMode;
                OnPropertyChanged(nameof(WorkItemsExecuteStatusText));
                _persistedOrchestrationPluginId = orchestrationPluginId;
            }

            // Die globale Runtime-Diagnose muss unmittelbar der nun wirksamen Plugin-Auswahl
            // folgen; sonst zeigt sie bis zum erneuten Laden weiterhin das abgelöste Plugin an.
            _smartOrchestrationRuntimeStatus?.SetActivePlugin(_persistedOrchestrationPluginId);
            UpdateSmartOrchestrationRuntimeLines();
            OnPropertyChanged(nameof(WorkItemsExecuteStatusText));
            // Die Statuszeile des wirksamen gespeicherten Stands folgt dem erfolgreichen Speichern
            // unmittelbar — nach einer Verweigerung oder einem Abbruch zeigt sie weiterhin den
            // unveränderten bisherigen Stand, weil dieser Pfad dann nicht erreicht wird.
            UpdateEffectiveProcessingModeStatusText();

            if (_orchestrationPromptService is not null)
            {
                var nextGlobalOrchestrationPrompt = GlobalOrchestrationPrompt ?? string.Empty;
                globalOrchestrationPromptChanged = !string.Equals(
                    _persistedGlobalOrchestrationPrompt,
                    nextGlobalOrchestrationPrompt,
                    StringComparison.Ordinal);
                await _orchestrationPromptService.SetAsync(GlobalOrchestrationPrompt, ct);
                _persistedGlobalOrchestrationPrompt = nextGlobalOrchestrationPrompt;
            }

            var updateSettings = new UpdateSettings(updateMode, updatePath);
            await _settingService.SetUpdateSettingsAsync(updateSettings, ct);
            UpdateSettingsSaved?.Invoke(this, updateSettings);

            foreach (var entry in SourceCodeManagementPlugins.Concat(DevelopmentAutomationPlugins).Concat(DevelopmentEnvironmentPlugins))
                await _pluginActivationService.SetPluginEnabledAsync(entry.PluginPrefix, entry.IsEnabled, ct);

            await SavePluginSettingsAsync(_selectedPlugin?.Plugin, _selectedPluginSettings, ct);

            await _workingDirectoryService.SaveWorkingDirectoryAsync(_workingDirectory, ct);
            await _settingService.SetSettingAsync(AppSettingService.DefaultAiPluginKey, _defaultAiPlugin, ct);
            await _settingService.SetSettingAsync(AppSettingService.DefaultScmPluginKey, _defaultScmPlugin?.PluginName, ct);
            await SavePromptTemplatesAsync(ct);

            await _settingService.SetBoolSettingAsync(
                AppSettingService.ScmMonitoringEnabledKey,
                IsScmMonitoringEnabled,
                ct);
            await _settingService.SetBoolSettingAsync(
                AppSettingService.ScmTaskCompletionEnabledKey,
                IsScmTaskCompletionEnabled,
                ct);
            // Bei deaktivierter Abschlussüberwachung ist die Wartezeit nicht wirksam und wird
            // nicht überschrieben — ihr Feld ist dann deaktiviert und unvalidiert.
            if (IsScmTaskCompletionEnabled)
            {
                await _settingService.SetIntSettingAsync(
                    AppSettingService.ScmTaskCompletionWaitMinutesKey,
                    int.Parse(ScmTaskCompletionWaitMinutes.Trim(), System.Globalization.CultureInfo.InvariantCulture),
                    ct);
            }
            await _settingService.SetSettingAsync(
                AppSettingService.ScmTriggerKeywordKey,
                ScmTriggerKeyword.Trim(),
                ct);
            await _settingService.SetSettingAsync(
                AppSettingService.ScmDelayKeywordKey,
                ScmDelayKeyword.Trim(),
                ct);
            await _settingService.SetSettingAsync(
                ScmEventExecutionLimitService.GlobalLimitKey,
                NullWhenEmpty(MaxParallelExecutions?.Trim()),
                ct);
            await _settingService.SetBoolSettingAsync(
                AppSettingService.ScmIssuePreparationEnabledKey,
                IsIssuePreparationEnabled,
                ct);
            await _settingService.SetBoolSettingAsync(
                AppSettingService.ScmIssuePreparationCommentEnabledKey,
                IsIssuePreparationCommentEnabled,
                ct);
            await _settingService.SetSettingAsync(
                AppSettingService.ScmIssuePreparationPluginKey,
                SelectedIssuePreparationAiPlugin?.PluginPrefix,
                ct);
            foreach (var repositoryEntry in IssuePreparationRepositories)
                await _projectService.SetIssuePreparationEnabledAsync(repositoryEntry.Repository.Id, repositoryEntry.IsSelected, ct);
            await _settingService.SetScmBackmergeModeAsync(backmergeMode, ct);
            await _settingService.SetScmAccountModeAsync(accountMode, ct);
            await _settingService.SetScmObservationModeAsync(observationMode, ct);
            await _settingService.SetScmTaskCompletionCheckModeAsync(checkMode, ct);
            await _settingService.SetScmBackmergeDraftActivationAsync(IsScmBackmergeDraftActivation, ct);
            await _settingService.SetScmBackmergeAdminMergeAsync(IsScmBackmergeAdminMerge, ct);
            await _settingService.SetSettingAsync(
                AppSettingService.ScmPromptAppendGeneralKey,
                NullWhenEmpty(ScmPromptAppendixGeneral),
                ct);
            await _settingService.SetSettingAsync(
                AppSettingService.ScmPromptAppendIssueKey,
                NullWhenEmpty(ScmPromptAppendixIssue),
                ct);
            await _settingService.SetSettingAsync(
                AppSettingService.ScmPromptAppendIssueCommentKey,
                NullWhenEmpty(ScmPromptAppendixIssueComment),
                ct);
            await _settingService.SetSettingAsync(
                AppSettingService.ScmPromptAppendPullRequestKey,
                NullWhenEmpty(ScmPromptAppendixPullRequest),
                ct);
            await _settingService.SetSettingAsync(
                AppSettingService.ScmPromptAppendPullRequestCommentKey,
                NullWhenEmpty(ScmPromptAppendixPullRequestComment),
                ct);

            // Remote-Übersicht: Schalter, URL und Anzeigename über die generische
            // Einstellungstabelle; das Relay-Token getrennt im CredentialStore.
            await _settingService.SetRemoteStatusEnabledAsync(IsRemoteStatusEnabled, ct);
            await _settingService.SetRemoteStatusUrlAsync(NullWhenEmpty(RemoteStatusUrl?.Trim()), ct);
            await _settingService.SetRemoteStatusInstanceNameAsync(NullWhenEmpty(RemoteStatusInstanceName?.Trim()), ct);
            if (IsRemoteStatusEnabled)
                RemoteStatusInstanceId = await _settingService.GetOrCreateRemoteStatusInstanceIdAsync(ct);
            if (string.IsNullOrWhiteSpace(RemoteStatusToken))
            {
                _credentialStore.DeleteCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget);
            }
            else
            {
                try
                {
                    _credentialStore.SetCredential(
                        AppSettingService.RemoteStatusRelayTokenCredentialTarget,
                        RemoteStatusToken.Trim());
                }
                catch (InvalidOperationException ex)
                {
                    _logger.LogError(ex, "Das Relay-Token der Remote-Übersicht konnte nicht gespeichert werden.");
                    ErrorMessage = $"Das Relay-Token konnte nicht gespeichert werden: {ex.Message}";
                    return;
                }
            }

            // Das dedizierte Smart-Orchestrierungs-Token folgt exakt demselben
            // Persistenzmuster wie das Haupttoken: leer = entfernen, sonst ersetzen.
            // Bekannte, dem Haupttoken-Muster entsprechende Unschärfe (bewusst akzeptiert):
            // Scheitert das Speichern eines Tokens, wurde der vorherige Teil der Einstellungen
            // bereits persistiert, der nachfolgende noch nicht — ein erneutes Speichern nach der
            // Fehlermeldung heilt den Zustand vollständig, ein inkonsistenter Endzustand
            // entsteht nicht.
            if (string.IsNullOrWhiteSpace(RemoteStatusSmartToken))
            {
                _credentialStore.DeleteCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget);
            }
            else
            {
                try
                {
                    _credentialStore.SetCredential(
                        AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget,
                        RemoteStatusSmartToken.Trim());
                }
                catch (InvalidOperationException ex)
                {
                    _logger.LogError(ex, "Das Token für die smarte Orchestrierung konnte nicht gespeichert werden.");
                    ErrorMessage = $"Das Token für die smarte Orchestrierung konnte nicht gespeichert werden: {ex.Message}";
                    return;
                }
            }

            try
            {
                await _darkModeService.SetModeAsync(DesignMode, ct);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Design-Modus konnte nicht angewendet werden.");
            }

            // Datenbankpfad-Wechsel zuletzt: Ein etwaiger Neustart beendet die Anwendung —
            // alle übrigen Einstellungen sind dann bereits persistiert.
            var databasePathSave = await ApplyDatabasePathSwitchAsync(databasePathMode, ct);
            if (!databasePathSave.CanContinue)
                return;

            await RefreshGitHubAppSetupStatusAsync(ct);
            await RefreshOrchestrationTransitionStatusAsync(ct);
            UpdateProcessingModeHint();
            var orchestrationPromptTimingHint = globalOrchestrationPromptChanged
                ? " Der geänderte globale Orchestrierungs-Prompt wirkt erst in neu gestarteten Sessions; bereits laufende Sessions arbeiten mit ihrer bisherigen Anweisung weiter."
                : string.Empty;
            SuccessMessage = (databasePathSave.SuccessMessageOverride
                ?? (devinSessionRenewalSaved
                    ? "Einstellungen gespeichert. Die bestehenden Orchestrierungs-Sessions wurden kontrolliert beendet und werden mit der neuen Devin-Executable neu aufgebaut; nicht abgeschlossene Arbeit bleibt erhalten."
                    : "Einstellungen gespeichert.")) + orchestrationPromptTimingHint;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Speichern der Einstellungen.");
            ErrorMessage = $"Fehler beim Speichern: {ex.Message}";
        }
    }

    private async Task DiscardAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
    }

    /// <summary>Syntaktische Validierung des spezifischen Datenbankpfads (Pflichtfeld bei Modus
    /// Custom, absoluter Pfad, keine ungültigen Zeichen, Endung .db).</summary>
    private bool ValidateCustomDatabasePath(DatabasePathMode mode)
    {
        if (mode != DatabasePathMode.Custom)
            return true;

        var path = ExpandCustomDatabasePath(CustomDatabasePath);
        if (string.IsNullOrEmpty(path))
        {
            ErrorMessage = "Der Datenbankpfad ist bei Modus „Eigener Speicherort“ ein Pflichtfeld.";
            return false;
        }

        var unexpandedVariableMatch = UnexpandedEnvironmentVariablePattern.Match(path);
        if (unexpandedVariableMatch.Success)
        {
            ErrorMessage = $"Die Umgebungsvariable „{unexpandedVariableMatch.Value}“ ist nicht definiert oder konnte nicht aufgelöst werden. Bitte prüfen Sie den Datenbankpfad.";
            return false;
        }

        if (!Path.IsPathRooted(path))
        {
            ErrorMessage = "Der Datenbankpfad muss ein absoluter Pfad sein.";
            return false;
        }

        var invalidPathCharIndex = path.IndexOfAny(Path.GetInvalidPathChars());
        if (invalidPathCharIndex >= 0)
        {
            ErrorMessage = $"Der Datenbankpfad enthält das Zeichen „{path[invalidPathCharIndex]}“, das in Windows-Pfaden nicht erlaubt ist. Bitte entfernen oder ersetzen Sie es.";
            return false;
        }

        var fileName = Path.GetFileName(path);
        if (string.IsNullOrEmpty(fileName))
        {
            ErrorMessage = "Der Datenbankpfad enthält keinen Dateinamen. Bitte geben Sie eine Datei mit der Endung „.db“ an.";
            return false;
        }

        if (DatabaseFileNameValidator.FindInvalidFileNameCharacter(fileName) is { } invalidFileNameChar)
        {
            ErrorMessage = DatabaseFileNameValidator.BuildInvalidCharacterMessage(invalidFileNameChar);
            return false;
        }

        if (DatabaseFileNameValidator.IsReservedDeviceFileName(fileName))
        {
            ErrorMessage = DatabaseFileNameValidator.BuildReservedDeviceNameMessage(fileName);
            return false;
        }

        if (Directory.Exists(path))
        {
            ErrorMessage = $"Am Zielpfad „{path}“ existiert bereits ein Verzeichnis. Bitte wählen Sie einen anderen Speicherort oder Dateinamen.";
            return false;
        }

        try
        {
            Path.GetFullPath(path);
        }
        catch (Exception)
        {
            ErrorMessage = "Der Datenbankpfad ist ungültig.";
            return false;
        }

        if (!path.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
        {
            ErrorMessage = "Der Datenbankpfad muss auf eine Datei mit der Endung „.db“ zeigen.";
            return false;
        }

        return true;
    }

    /// <summary>Expandiert Umgebungsvariablen im eingegebenen Datenbankpfad (z. B. %LocalAppData%).</summary>
    private static string? ExpandCustomDatabasePath(string? path)
    {
        var trimmedPath = path?.Trim();
        return string.IsNullOrEmpty(trimmedPath)
            ? trimmedPath
            : Environment.ExpandEnvironmentVariables(trimmedPath);
    }

    /// <summary>Führt den Datenbankpfad-Wechsel inkl. Dialog-Orchestrierung und optionalem Neustart aus.</summary>
    /// <returns>Ob der Speichern-Fluss fortgesetzt werden kann und eine ggf. spezifischere Erfolgsmeldung.</returns>
    private async Task<(bool CanContinue, string? SuccessMessageOverride)> ApplyDatabasePathSwitchAsync(DatabasePathMode mode, CancellationToken ct)
    {
        var customPath = ExpandCustomDatabasePath(CustomDatabasePath);
        if (mode == DatabasePathMode.Custom && !string.Equals(CustomDatabasePath, customPath, StringComparison.Ordinal))
        {
            // Der aufgelöste Pfad ist der tatsächlich persistierte und später wirksame Wert —
            // die Anzeige soll nicht dauerhaft von der gespeicherten Konfiguration abweichen.
            CustomDatabasePath = customPath;
        }

        DatabasePathSwitchResult switchResult;
        try
        {
            switchResult = await _databasePathSwitchService.PrepareSwitchAsync(
                mode,
                customPath,
                copyDecisionCallback: () =>
                {
                    var decision = _dialogService.ShowDatabaseCopyDecisionDialog(
                        $"Am Zielpfad liegt noch keine Datenbank vor.\n\nSoll die bisherige Datenbank \"{EffectiveDatabasePath}\" in den neuen Pfad übernommen (kopiert) werden?\n\n" +
                        "• Übernehmen: Der bisherige Datenbestand wird beim Neustart kopiert.\n" +
                        "• Frisch starten: Es entsteht eine neue, leere Datenbank.\n" +
                        "• Abbrechen: Der Wechsel wird nicht durchgeführt.",
                        "Datenbankübernahme");
                    return Task.FromResult(decision);
                },
                ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Der Datenbankpfad-Wechsel konnte nicht vorbereitet werden.");
            ErrorMessage = "Der Datenbankpfad konnte nicht gewechselt werden. Bitte prüfen Sie die Eingabe und versuchen Sie es erneut; technische Details wurden in das Protokoll geschrieben.";
            return (false, null);
        }

        switch (switchResult.Status)
        {
            case DatabasePathSwitchStatus.NoChange:
                return (true, null);

            case DatabasePathSwitchStatus.Cancelled:
                // Konfiguration unverändert: Einstellungsfelder auf den gespeicherten Stand zurücksetzen.
                var savedConfiguration = _databasePathConfigurationService.Load();
                SelectedDatabasePathMode = DatabasePathModeOption.ForMode(savedConfiguration.Mode);
                CustomDatabasePath = savedConfiguration.CustomPath;
                return (true, "Einstellungen gespeichert. Der Datenbankpfad wurde nicht geändert.");

            case DatabasePathSwitchStatus.RestartRequired:
                // Die Konfiguration ist bereits atomar gespeichert: „Nein“ ist fachlich korrekt
                // und bedeutet kein Verwerfen, sondern Wirksamwerden beim nächsten regulären Start
                // (eine ausstehende Kopie wird dann ebenfalls abgearbeitet).
                var restartNow = _dialogService.ConfirmDialog(
                    "Die Änderung des Datenbankpfads ist gespeichert und wird erst nach einem Neustart wirksam. Dieses Fenster arbeitet bis dahin mit dem bisherigen Datenbestand.\n\nJetzt neu starten?",
                    "Neustart erforderlich");
                if (!restartNow)
                {
                    return (true, "Einstellungen gespeichert. Der neue Datenbankpfad wird beim nächsten Start der Anwendung wirksam.");
                }

                if (!_applicationRestartService.Restart())
                {
                    ErrorMessage = "Der automatische Neustart ist fehlgeschlagen. Bitte starten Sie die Anwendung manuell neu — die gespeicherte Datenbankpfad-Konfiguration wird dann wirksam.";
                    return (false, null);
                }

                return (true, null);

            default:
                // InvalidTarget und SaveFailed: Die Konfiguration ist garantiert unverändert,
                // es findet kein Neustart statt — der Anwender kann es erneut versuchen.
                if (!string.IsNullOrWhiteSpace(switchResult.TechnicalDetails))
                {
                    _logger.LogWarning(
                        "Datenbankpfad-Wechsel abgelehnt ({Status}): {TechnicalDetails}",
                        switchResult.Status,
                        switchResult.TechnicalDetails);
                }

                ErrorMessage = switchResult.ErrorMessage;
                return (false, null);
        }
    }

    private void LoadSelectedPluginSettings(PluginActivationEntry entry)
    {
        SelectedPlugin = entry;
        SelectedPluginSettings = LoadPluginSettings(entry.Plugin);
        IsScmAiPluginContentVisible = true;
        IsIdePluginContentVisible = false;
    }

    /// <summary>Sucht den zu <paramref name="plugin"/> gehörenden Aktivierungseintrag über beide Kategorien und lädt dessen Settings.</summary>
    /// <param name="plugin">Das über eine der Standard-Plugin-ComboBoxen ausgewählte Plugin.</param>
    private void SelectPluginByReference(IPlugin? plugin)
    {
        var entry = SourceCodeManagementPlugins.Concat(DevelopmentAutomationPlugins).FirstOrDefault(e => e.Plugin == plugin);
        if (entry is not null)
            LoadSelectedPluginSettings(entry);
    }

    private async Task LoadPluginActivationAsync(CancellationToken ct)
    {
        SourceCodeManagementPlugins.Clear();
        foreach (var plugin in ScmPlugins)
        {
            var enabled = await _pluginActivationService.IsPluginEnabledAsync(plugin.PluginPrefix, ct);
            SourceCodeManagementPlugins.Add(new PluginActivationEntry(plugin, enabled));
        }

        DevelopmentAutomationPlugins.Clear();
        foreach (var plugin in AiPlugins)
        {
            var enabled = await _pluginActivationService.IsPluginEnabledAsync(plugin.PluginPrefix, ct);
            DevelopmentAutomationPlugins.Add(new PluginActivationEntry(plugin, enabled));
        }
    }

    private void LoadSelectedIdePluginSettings(PluginActivationEntry entry)
    {
        SelectedIdePlugin = entry;
        SelectedIdePluginSettings = LoadPluginSettings(entry.Plugin);
        IsIdePluginContentVisible = true;
        IsScmAiPluginContentVisible = false;
    }

    private async Task LoadIdePluginActivationAsync(CancellationToken ct)
    {
        foreach (var existingEntry in DevelopmentEnvironmentPlugins)
            existingEntry.PropertyChanged -= OnIdePluginEntryPropertyChanged;
        DevelopmentEnvironmentPlugins.Clear();

        var orderSetting = await _settingService.GetSettingAsync(AppSettingService.IdePluginOrderKey, ct);
        var order = ParseIdePluginOrder(orderSetting, IdePlugins);

        foreach (var prefix in order)
        {
            var plugin = IdePlugins.FirstOrDefault(p => string.Equals(p.PluginPrefix, prefix, StringComparison.OrdinalIgnoreCase));
            if (plugin is null)
                continue;

            var enabled = await _pluginActivationService.IsPluginEnabledAsync(plugin.PluginPrefix, ct);
            var entry = new PluginActivationEntry(plugin, enabled);
            entry.PropertyChanged += OnIdePluginEntryPropertyChanged;
            DevelopmentEnvironmentPlugins.Add(entry);
        }

        IdePluginOrder = DevelopmentEnvironmentPlugins.Select(e => e.PluginPrefix).ToList();
        OnPropertyChanged(nameof(DefaultIdePlugin));
    }

    private static List<string> ParseIdePluginOrder(string? orderSetting, IReadOnlyList<IIdePlugin> availablePlugins)
    {
        var discoveryOrder = availablePlugins.Select(p => p.PluginPrefix).ToList();
        return IdePluginOrderResolver.Apply(discoveryOrder, orderSetting);
    }

    private void OnIdePluginEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.Equals(e.PropertyName, nameof(PluginActivationEntry.IsEnabled), StringComparison.Ordinal))
            return;

        if (sender is not PluginActivationEntry entry)
            return;

        if (!entry.IsEnabled && DevelopmentEnvironmentPlugins.All(p => !p.IsEnabled))
        {
            entry.IsEnabled = true;
            ErrorMessage = "Mindestens ein IDE-Plugin muss aktiv bleiben.";
        }
    }

    private bool CanMoveIdePlugin(PluginActivationEntry? entry, int direction)
    {
        if (entry is null)
            return false;

        var index = DevelopmentEnvironmentPlugins.IndexOf(entry);
        if (index < 0)
            return false;

        var targetIndex = index + direction;
        return targetIndex >= 0 && targetIndex < DevelopmentEnvironmentPlugins.Count;
    }

    private void MoveIdePlugin(PluginActivationEntry? entry, int direction)
    {
        if (!CanMoveIdePlugin(entry, direction))
            return;

        var index = DevelopmentEnvironmentPlugins.IndexOf(entry!);
        DevelopmentEnvironmentPlugins.Move(index, index + direction);

        IdePluginOrder = DevelopmentEnvironmentPlugins.Select(e => e.PluginPrefix).ToList();
        OnPropertyChanged(nameof(DefaultIdePlugin));

        PersistiereIdePluginOrderAsync().SafeFireAndForget(_logger, "SettingsViewModel.PersistiereIdePluginOrderAsync");
    }

    private async Task PersistiereIdePluginOrderAsync()
    {
        try
        {
            await _settingService.SetSettingAsync(AppSettingService.IdePluginOrderKey, string.Join(",", IdePluginOrder));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fehler beim Speichern der IDE-Plugin-Reihenfolge.");
        }
    }

    private IReadOnlyList<PluginSettingGroupEntry> LoadPluginSettings(IPlugin plugin)
    {
        var groups = plugin.GetSettingGroups()
            .Select(group => new PluginSettingGroupEntry(
                group.GroupName,
                group.Fields.Select(field => new PluginSettingEntry(
                    WithDevinExecutablePathHint(plugin, field),
                    _pluginSettingsService.GetValue(plugin, field),
                    useDefaultValue: !IsCodexCommandLineParameters(plugin, field)))
                .ToList()))
            .ToList();
        // Das Plugin-Parallel-Limit ist eine Host-Einstellung (AppEinstellung), kein
        // plugindeklariertes Credential-Store-Feld — daher wird es hier eingespeist.
        if (plugin is IAiPlugin)
            groups.Add(new PluginSettingGroupEntry(ParallelLimitGroupName,
                [new PluginSettingEntry(HostParallelLimitField,
                    _aiPluginParallelLimit.GetValueOrDefault(plugin.PluginPrefix),
                    useDefaultValue: false)]));
        return groups;
    }

    private static bool IsCodexCommandLineParameters(IPlugin plugin, PluginSettingField field) =>
        string.Equals(plugin.PluginPrefix, CodexPluginPrefix, StringComparison.Ordinal)
        && string.Equals(field.Key, CommandLineParameterKey, StringComparison.Ordinal);

    /// <summary>Trägt den Wirksamkeitshinweis der reinen Pfadänderung direkt an das
    /// Executable-Eingabefeld des Devin-Plugins: Die Anwenderin erfährt bereits vor dem
    /// Speichern, dass eine Änderung im aktiven smarten Betrieb die laufende
    /// Orchestrierungsarbeit kontrolliert neu aufbaut. Die Feldkopie behält denselben
    /// Schlüssel — Persistenz und Validierung bleiben unverändert.</summary>
    private static PluginSettingField WithDevinExecutablePathHint(IPlugin plugin, PluginSettingField field)
    {
        const string hint = "Hinweis: Im aktiven smarten Betrieb werden beim Speichern einer Änderung dieses Pfads die laufenden Orchestrierungs-Sessions kontrolliert beendet und mit der neuen Installation neu aufgebaut; nicht abgeschlossene Arbeit bleibt erhalten.";
        if (!string.Equals(plugin.PluginPrefix, "Softwareschmiede.Devin", StringComparison.Ordinal)
            || !string.Equals(field.Key, "ExecutablePath", StringComparison.Ordinal))
            return field;
        if (field.Description?.Contains("kontrolliert beendet und mit der neuen Installation", StringComparison.Ordinal) == true)
            return field;
        return field with
        {
            Description = string.IsNullOrWhiteSpace(field.Description)
                ? hint
                : field.Description + "\n" + hint,
        };
    }

    private async Task SavePluginSettingsAsync(IPlugin? plugin, IReadOnlyList<PluginSettingGroupEntry> settings, CancellationToken ct)
    {
        if (plugin is null)
            return;

        foreach (var group in settings)
        {
            foreach (var entry in group.Entries)
            {
                if (ReferenceEquals(entry.Field, HostParallelLimitField))
                {
                    var value = NullWhenEmpty(entry.Value.Trim());
                    await _settingService.SetSettingAsync(
                        ScmEventExecutionLimitService.PluginLimitKey(plugin.PluginPrefix), value, ct);
                    _aiPluginParallelLimit[plugin.PluginPrefix] = value;
                    continue;
                }
                _pluginSettingsService.SetValue(plugin, entry.Field, entry.Value);
            }
        }
    }

    private bool ValidateRequiredFields()
    {
        return ValidatePluginActivation()
            && ValidateRequiredFieldsForSettings(_selectedPluginSettings)
            && ValidatePromptTemplates()
            && ValidateScmTriggerKeyword()
            && ValidateScmDelayKeyword()
            && ValidateMaxParallelExecutions()
            && ValidateScmTaskCompletionWait()
            && ValidateScmAccountMode();
    }

    /// <summary>Im Kontomodus „Separates Konto“ ist ein effektives Agent-Token Pflicht — ein gerade
    /// eingegebener, noch ungespeicherter Wert im geöffneten GitHub-Einstellungspanel zählt bereits.</summary>
    private bool ValidateScmAccountMode()
    {
        // Der Überwachungsmodus ist nur bei aktivierter Ereignisüberwachung wirksam.
        if (!IsScmMonitoringEnabled || SelectedAccountMode?.Mode != ScmAccountMode.SeparateAccount)
            return true;

        var github = SourceCodeManagementPlugins.FirstOrDefault(x =>
            string.Equals(x.Plugin.PluginPrefix, GitHubPluginPrefix, StringComparison.Ordinal));
        var field = github?.Plugin.GetSettingGroups()
            .SelectMany(g => g.Fields)
            .FirstOrDefault(f => string.Equals(f.Key, GitHubAgentTokenFieldKey, StringComparison.Ordinal));
        var effektiv = github is null || field is null
            ? null
            : _selectedPluginSettings.SelectMany(g => g.Entries)
                .Where(e => e.Field == field)
                .Select(e => e.Value)
                .FirstOrDefault()
              ?? _pluginSettingsService.GetValue(github.Plugin, field);

        if (string.IsNullOrWhiteSpace(effektiv))
        {
            ErrorMessage = "Für den Überwachungsmodus „Separates Konto“ ist ein Personal Access Token des separaten Kontos erforderlich. Tragen Sie ihn unter Einstellungen → Plugins → GitHub → Authentifizierung im Feld „Personal Access Token des separaten Kontos“ ein.";
            return false;
        }

        return true;
    }

    /// <summary>Die Abschluss-Wartezeit muss eine nicht negative Ganzzahl in Minuten sein;
    /// bei deaktivierter Abschlussüberwachung ist das Feld deaktiviert und nicht wirksam.</summary>
    private bool ValidateScmTaskCompletionWait()
    {
        if (!IsTaskCompletionFieldEnabled)
            return true;

        if (!int.TryParse(ScmTaskCompletionWaitMinutes?.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var minutes) || minutes < 0)
        {
            ErrorMessage = $"Die Wartezeit für die SCM-Abschlussüberwachung muss eine nicht negative Ganzzahl in Minuten sein. Standard: {AppSettingService.ScmTaskCompletionDefaultWaitMinutes}";
            return false;
        }

        return true;
    }

    /// <summary>Das globale Parallel-Limit ist entweder leer (unbegrenzt) oder eine Ganzzahl ≥ 1.</summary>
    private bool ValidateMaxParallelExecutions()
    {
        var value = MaxParallelExecutions?.Trim();
        if (!string.IsNullOrEmpty(value)
            && (!int.TryParse(value, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var limit) || limit < 1))
        {
            ErrorMessage = "Das globale Limit paralleler CLI-Ausführungen muss leer (unbegrenzt) oder eine Ganzzahl größer oder gleich 1 sein.";
            return false;
        }

        return true;
    }

    /// <summary>Leere oder nur aus Leerraum bestehende Prompt-Anhänge werden nicht gespeichert (leer = nichts anhängen).</summary>
    private static string? NullWhenEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>Das Trigger-Keyword darf nicht leer sein; der Dienst fällt sonst auf den Standard
    /// zurück. Das Feld ist nur wirksam, wenn es auch sichtbar ist (aktive Überwachung im
    /// Benutzerkonto-Modus).</summary>
    private bool ValidateScmTriggerKeyword()
    {
        if (!IsTriggerKeywordVisible)
            return true;

        if (string.IsNullOrWhiteSpace(ScmTriggerKeyword))
        {
            ErrorMessage = $"Das Trigger-Keyword für SCM-Ereignisse darf nicht leer sein. Standard: {ScmEventValidationService.DefaultTriggerKeyword}";
            return false;
        }

        return true;
    }

    /// <summary>Das Verzögerungs-Keyword darf nicht leer sein; der Dienst fällt sonst auf den
    /// Standard zurück. Das Feld ist nur wirksam, wenn die Ereignisüberwachung aktiv ist.</summary>
    private bool ValidateScmDelayKeyword()
    {
        if (!IsDelayKeywordVisible)
            return true;

        if (string.IsNullOrWhiteSpace(ScmDelayKeyword))
        {
            ErrorMessage = $"Das Verzögerungs-Keyword für SCM-Ereignisse darf nicht leer sein. Standard: {ScmDelayDirective.DefaultDelayKeyword}";
            return false;
        }

        return true;
    }

    private bool ValidatePluginActivation()
    {
        if (SourceCodeManagementPlugins.Count > 0 && SourceCodeManagementPlugins.All(entry => !entry.IsEnabled))
        {
            ErrorMessage = "Mindestens ein Quellcodeverwaltungs-Plugin muss aktiv bleiben.";
            return false;
        }

        if (DevelopmentAutomationPlugins.Count > 0 && DevelopmentAutomationPlugins.All(entry => !entry.IsEnabled))
        {
            ErrorMessage = "Mindestens ein KI-Plugin muss aktiv bleiben.";
            return false;
        }

        if (DevelopmentEnvironmentPlugins.Count > 0 && DevelopmentEnvironmentPlugins.All(entry => !entry.IsEnabled))
        {
            ErrorMessage = "Mindestens ein IDE-Plugin muss aktiv bleiben.";
            return false;
        }

        return true;
    }

    private bool ValidateRequiredFieldsForSettings(IReadOnlyList<PluginSettingGroupEntry> settings)
    {
        foreach (var group in settings)
        {
            foreach (var entry in group.Entries)
            {
                if (entry.Field.IsRequired && string.IsNullOrEmpty(entry.Value))
                {
                    ErrorMessage = $"Pflichtfeld '{entry.Field.Label}' darf nicht leer sein.";
                    return false;
                }

                if (entry.Field.FieldType == PluginSettingFieldType.Integer
                    && !string.IsNullOrEmpty(entry.Value)
                    && (!int.TryParse(entry.Value, out var number)
                        || (ReferenceEquals(entry.Field, HostParallelLimitField) && number < 1)))
                {
                    ErrorMessage = ReferenceEquals(entry.Field, HostParallelLimitField)
                        ? $"Feld '{entry.Field.Label}' muss leer (unbegrenzt) oder eine Ganzzahl größer oder gleich 1 sein."
                        : $"Feld '{entry.Field.Label}' muss eine gültige Ganzzahl sein.";
                    return false;
                }

                if (entry.Field.FieldType == PluginSettingFieldType.Enum
                    && !string.IsNullOrEmpty(entry.Value)
                    && entry.Field.EnumOptions is not null
                    && !entry.Field.EnumOptions.Contains(entry.Value))
                {
                    ErrorMessage = $"Feld '{entry.Field.Label}' enthält einen ungültigen Wert.";
                    return false;
                }
            }
        }

        return true;
    }

    private async Task LoadPromptTemplatesAsync(CancellationToken ct)
    {
        var templates = await _promptTemplatesService.GetAllAsync(ct);
        PromptTemplates.Clear();
        _deletedPromptTemplatesIds.Clear();

        foreach (var template in templates)
        {
            PromptTemplates.Add(new PromptTemplateEntry(
                template.Id,
                template.Name,
                template.PromptText,
                false));
        }
    }

    private async Task SavePromptTemplatesAsync(CancellationToken ct)
    {
        foreach (var id in _deletedPromptTemplatesIds)
            await _promptTemplatesService.DeleteAsync(id, ct);

        foreach (var entry in PromptTemplates)
        {
            if (entry.IsNew)
            {
                await _promptTemplatesService.CreateAsync(entry.Name, entry.PromptText, ct);
            }
            else
            {
                await _promptTemplatesService.UpdateAsync(entry.Id, entry.Name, entry.PromptText, ct);
            }
        }

        _deletedPromptTemplatesIds.Clear();
        await LoadPromptTemplatesAsync(ct);
    }

    private bool ValidatePromptTemplates()
    {
        foreach (var template in PromptTemplates)
        {
            if (string.IsNullOrWhiteSpace(template.Name))
            {
                ErrorMessage = "Der Name einer Promptvorlage darf nicht leer sein.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(template.PromptText))
            {
                ErrorMessage = $"Der Prompttext der Vorlage '{template.Name}' darf nicht leer sein.";
                return false;
            }
        }

        return true;
    }

    private void AddPromptTemplate()
    {
        PromptTemplates.Add(new PromptTemplateEntry(Guid.NewGuid(), "Neue Promptvorlage", string.Empty, true));
    }

    private void DeletePromptTemplate(PromptTemplateEntry? entry)
    {
        if (entry is null)
            return;

        if (!entry.IsNew)
            _deletedPromptTemplatesIds.Add(entry.Id);

        PromptTemplates.Remove(entry);
    }

    private void OnDarkModeChanged(string mode) => DesignMode = mode;

    private void OnRemoteStatusStateChanged(object? sender, EventArgs e)
    {
        RemoteStatusConnectionText = _remoteStatusInfo.BuildStatusText();
        OnPropertyChanged(nameof(IsRemoteStatusConnectionError));
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _darkModeService.ModeChanged -= OnDarkModeChanged;
        _remoteStatusInfo.StateChanged -= OnRemoteStatusStateChanged;
        if (_smartOrchestrationRuntimeStatus is not null)
            _smartOrchestrationRuntimeStatus.Changed -= OnSmartOrchestrationRuntimeStatusChanged;

        foreach (var entry in DevelopmentEnvironmentPlugins)
            entry.PropertyChanged -= OnIdePluginEntryPropertyChanged;
    }
}

/// <summary>Editierbarer Eintrag fuer eine Promptvorlage in den Einstellungen.</summary>
public sealed class PromptTemplateEntry : ViewModelBase
{
    private string _name;
    private string _promptText;

    /// <inheritdoc cref="PromptTemplateEntry"/>
    public PromptTemplateEntry(Guid id, string name, string promptText, bool isNew)
    {
        Id = id;
        _name = name;
        _promptText = promptText;
        IsNew = isNew;
    }

    /// <summary>ID der Promptvorlage.</summary>
    public Guid Id { get; }

    /// <summary>Gibt an, ob der Eintrag noch nicht persistiert ist.</summary>
    public bool IsNew { get; }

    /// <summary>Anzeigename.</summary>
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    /// <summary>Prompttext.</summary>
    public string PromptText
    {
        get => _promptText;
        set => SetProperty(ref _promptText, value);
    }
}

/// <summary>Auswahloption des Funktions-Plugins für die Issue-Aufbereitung.
/// <see cref="PluginPrefix"/> = <c>null</c> steht für den Standard-Eintrag
/// „Globale Standard-CLI verwenden" (Fallback-Kette der Plugin-Auflösung).</summary>
/// <param name="PluginPrefix">Der Plugin-Prefix oder <c>null</c> für die globale Standard-CLI.</param>
/// <param name="Label">Der Anzeigename der Option.</param>
public sealed record IssuePreparationAiPluginOption(string? PluginPrefix, string Label)
{
    /// <summary>Der Standard-Eintrag: Kein dediziertes Funktions-Plugin — es greift die
    /// Plugin-Auflösungskette (Projekt-Default → Global-Default → konfigurierter Standard).</summary>
    public static IssuePreparationAiPluginOption Default { get; } = new(null, "Globale Standard-CLI verwenden");

    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>Editierbarer Repository-Eintrag der Issue-Aufbereitung (persistiertes Flag
/// <see cref="GitRepository.IssuePreparationEnabled"/>). Der Anzeigename ist der
/// Repository-Name — keine internen Kennungen als Benutzereingabe.</summary>
public sealed class IssuePreparationRepositoryEntry : ViewModelBase
{
    private bool _isSelected;

    /// <inheritdoc cref="IssuePreparationRepositoryEntry"/>
    public IssuePreparationRepositoryEntry(GitRepository repository, bool isSelected)
    {
        Repository = repository;
        _isSelected = isSelected;
    }

    /// <summary>Die zugehörige Repository-Entität.</summary>
    public GitRepository Repository { get; }

    /// <summary>Anzeigename (Repository-Name).</summary>
    public string RepositoryName => Repository.RepositoryName;

    /// <summary>Gibt an, ob neu angelegte Issues dieses Repositorys aufbereitet werden.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}
