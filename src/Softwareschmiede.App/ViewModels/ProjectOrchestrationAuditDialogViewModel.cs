using System.Collections.ObjectModel;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Softwareschmiede.App.Localization;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.App.ViewModels;

/// <summary>ViewModel der eigenständigen, menüaufgerufenen Audit-Einsicht eines Projekts.
/// Es nutzt dieselbe kuratierte Datenquelle und dieselbe Anzeigeübersetzung wie die frühere
/// Inline-Liste, entkoppelt den Abruf aber vom permanenten Projektansichts-Refresh.</summary>
public sealed class ProjectOrchestrationAuditDialogViewModel : ViewModelBase, IDisposable
{
    private readonly Guid _projectId;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<ProjectOrchestrationAuditDialogViewModel> _logger;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly object _loadSync = new();
    private bool _disposed;
    private bool _loadInProgress;
    private bool _loadQueued;
    private Task _loadTask = Task.CompletedTask;
    private string? _filterText;
    private bool _isLoading;
    private bool _hasEntries;
    private string? _errorMessage;

    /// <summary>Erstellt das ViewModel und startet den initialen Ladevorgang.</summary>
    public ProjectOrchestrationAuditDialogViewModel(
        Guid projectId,
        string projectName,
        IServiceProvider serviceProvider,
        ILogger<ProjectOrchestrationAuditDialogViewModel> logger)
    {
        _projectId = projectId;
        _serviceProvider = serviceProvider;
        _logger = logger;
        ProjectSubtitle = string.Format(UiStrings.Get("Orch_AuditDialogProjectFormat"), projectName);
        RefreshCommand = new RelayCommand(() => _ = QueueLoad());
        _ = QueueLoad();
    }

    /// <summary>Lokalisierter Projektbezug unterhalb des Dialogtitels.</summary>
    public string ProjectSubtitle { get; }

    /// <summary>Freitextfilter für Repository-, Werkzeug-, Batch- und Korrelationsbezüge im Audit.</summary>
    public string? FilterText
    {
        get => _filterText;
        set
        {
            if (SetProperty(ref _filterText, value))
                _ = QueueLoad();
        }
    }

    /// <summary>Typisierte, gefilterte Audit-Einträge ohne Zugangsdaten.</summary>
    public ObservableCollection<OrchestrationAuditDisplayItem> AuditItems { get; } = new();

    /// <summary>Gibt an, ob gerade ein Ladevorgang läuft.</summary>
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
                OnPropertyChanged(nameof(IsEmpty));
        }
    }

    /// <summary>Gibt an, die geladene gefilterte Liste Einträge enthält.</summary>
    public bool HasEntries
    {
        get => _hasEntries;
        private set
        {
            if (SetProperty(ref _hasEntries, value))
                OnPropertyChanged(nameof(IsEmpty));
        }
    }

    /// <summary>Gibt an, ob nach abgeschlossenem Laden keine Einträge angezeigt werden.</summary>
    public bool IsEmpty => !IsLoading && !HasEntries;

    /// <summary>Verständlicher Ladefehler der Audit-Einsicht; <see langword="null"/>, wenn keiner offen ist.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    /// <summary>Aktualisiert die Audit-Einsicht manuell.</summary>
    public ICommand RefreshCommand { get; }

    /// <summary>Bricht noch ausstehende Ladeanforderungen beim Schließen des Dialogs ab.</summary>
    public void Dispose()
    {
        lock (_loadSync)
        {
            _disposed = true;
            _loadQueued = false;
        }
        _disposeCts.Cancel();
        _disposeCts.Dispose();
    }

    internal Task QueueLoadForTest() => QueueLoad();

    private Task QueueLoad()
    {
        lock (_loadSync)
        {
            if (_disposed)
                return Task.CompletedTask;

            _loadQueued = true;
            if (_loadInProgress)
                return _loadTask;

            _loadInProgress = true;
            _loadTask = LoadLoopAsync();
            return _loadTask;
        }
    }

    private async Task LoadLoopAsync()
    {
        try
        {
            while (true)
            {
                lock (_loadSync)
                {
                    if (_disposed || !_loadQueued)
                    {
                        _loadInProgress = false;
                        return;
                    }

                    _loadQueued = false;
                }

                await LoadOnceAsync(_disposeCts.Token).ConfigureAwait(true);
            }
        }
        finally
        {
            lock (_loadSync)
            {
                _loadInProgress = false;
                if (!_disposed && _loadQueued)
                {
                    _loadInProgress = true;
                    _loadTask = LoadLoopAsync();
                }
            }
        }
    }

    private async Task LoadOnceAsync(CancellationToken ct)
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var insightService = scope.ServiceProvider.GetRequiredService<ProjectOrchestrationInsightService>();
            var audit = await insightService.ListAuditAsync(_projectId, FilterText, ct: ct).ConfigureAwait(true);
            DisplayListSync.SyncItems(AuditItems, audit.Select(OrchestrationAuditDisplayItem.FromDomain).ToList());
            HasEntries = AuditItems.Count > 0;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || _disposed)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Die Audit-Einsicht für Projekt {ProjektId} konnte nicht geladen werden.", _projectId);
            ErrorMessage = string.Format(UiStrings.Get("Orch_AuditLoadErrorFormat"), ex.Message);
        }
        finally
        {
            IsLoading = false;
        }
    }
}
