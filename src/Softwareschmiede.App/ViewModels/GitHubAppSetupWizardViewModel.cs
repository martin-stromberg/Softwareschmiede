using System.Globalization;
using System.Windows.Input;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.App.ViewModels;

/// <summary>ViewModel des geführten Wizards zur Einrichtung einer GitHub-App-Anbindung
/// auf dem bereits konfigurierten Status-Server. Private Key und Webhook Secret werden nur
/// flüchtig für die Übermittlung gehalten und niemals in lokalen Einstellungen gespeichert.</summary>
public sealed class GitHubAppSetupWizardViewModel : ViewModelBase
{
    private readonly IGitHubAppAdminService _adminService;

    private int _currentStep;
    private bool _isBusy;
    private bool _canContinueToInput;
    private string _connectionStatusText = "Die Verbindung zum Status-Server wird geprüft…";
    private string _appName = string.Empty;
    private string _appIdText = string.Empty;
    private string _privateKey = string.Empty;
    private string _webhookSecret = string.Empty;
    private string _webhookUrl = string.Empty;
    private string? _errorMessage;

    /// <summary>Wird ausgelöst, wenn der Wizard geschlossen werden soll. Der boolesche Wert
    /// kennzeichnet eine erfolgreiche Übermittlung (<see langword="true"/>) oder einen Abbruch.</summary>
    public event EventHandler<bool>? CloseRequested;

    /// <summary>Erstellt das ViewModel.</summary>
    /// <param name="adminService">Der Fachdienst für die Admin-API des Status-Servers.</param>
    public GitHubAppSetupWizardViewModel(IGitHubAppAdminService adminService)
    {
        ArgumentNullException.ThrowIfNull(adminService);
        _adminService = adminService;

        NextCommand = new RelayCommand(() => CurrentStep = 1);
        BackCommand = new RelayCommand(() => CurrentStep = 0);
        CancelCommand = new RelayCommand(Cancel);
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        FinishCommand = new RelayCommand(() => CloseRequested?.Invoke(this, true));
    }

    /// <summary>Aktueller Wizard-Schritt (0 = Voraussetzungen/Erklärung, 1 = Eingabe, 2 = Ergebnis).</summary>
    public int CurrentStep
    {
        get => _currentStep;
        private set
        {
            if (!SetProperty(ref _currentStep, value)) return;
            OnPropertyChanged(nameof(IsIntroductionStep));
            OnPropertyChanged(nameof(IsInputStep));
            OnPropertyChanged(nameof(IsResultStep));
            OnPropertyChanged(nameof(IsEditingStep));
        }
    }

    /// <summary>Ob der erste geführte Schritt angezeigt wird.</summary>
    public bool IsIntroductionStep => CurrentStep == 0;

    /// <summary>Ob der Eingabeschritt angezeigt wird.</summary>
    public bool IsInputStep => CurrentStep == 1;

    /// <summary>Ob der Ergebnisschritt nach erfolgreicher Übertragung angezeigt wird.</summary>
    public bool IsResultStep => CurrentStep == 2;

    /// <summary>Ob noch einer der beiden Bearbeitungsschritte angezeigt wird.</summary>
    public bool IsEditingStep => CurrentStep is 0 or 1;

    /// <summary>Ob gerade geprüft oder übertragen wird.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            OnPropertyChanged(nameof(IsInputEnabled));
        }
    }

    /// <summary>Ob der Eingabeschritt geöffnet und bedient werden darf.</summary>
    public bool CanContinueToInput
    {
        get => _canContinueToInput;
        private set
        {
            if (!SetProperty(ref _canContinueToInput, value)) return;
            OnPropertyChanged(nameof(IsInputEnabled));
        }
    }

    /// <summary>Ob die Eingabefelder bedienbar sind.</summary>
    public bool IsInputEnabled => CanContinueToInput && !IsBusy;

    /// <summary>Verständlicher Text zur Remote-Status-Voraussetzung und zum serverseitigen Einrichtungsstand.</summary>
    public string ConnectionStatusText
    {
        get => _connectionStatusText;
        private set => SetProperty(ref _connectionStatusText, value);
    }

    /// <summary>Name der GitHub-App-Anbindung.</summary>
    public string AppName
    {
        get => _appName;
        set => SetProperty(ref _appName, value);
    }

    /// <summary>Numerische GitHub-App-ID als Benutzereingabe.</summary>
    public string AppIdText
    {
        get => _appIdText;
        set => SetProperty(ref _appIdText, value);
    }

    /// <summary>PEM-kodierter RSA-Private-Key; nur flüchtig bis zur Übertragung.</summary>
    public string PrivateKey
    {
        get => _privateKey;
        set => SetProperty(ref _privateKey, value);
    }

    /// <summary>Webhook Secret; nur flüchtig bis zur Übertragung.</summary>
    public string WebhookSecret
    {
        get => _webhookSecret;
        set => SetProperty(ref _webhookSecret, value);
    }

    /// <summary>Die vollständige Webhook-URL der erfolgreich gespeicherten Anbindung.</summary>
    public string WebhookUrl
    {
        get => _webhookUrl;
        private set => SetProperty(ref _webhookUrl, value);
    }

    /// <summary>Benutzerfreundliche Fehlermeldung des Wizards.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    /// <summary>Weiter zum Eingabeschritt.</summary>
    public ICommand NextCommand { get; }

    /// <summary>Zurück zum ersten Schritt.</summary>
    public ICommand BackCommand { get; }

    /// <summary>Bricht den Wizard ab und verwirft flüchtige Eingaben.</summary>
    public ICommand CancelCommand { get; }

    /// <summary>Überträgt die eingegebenen Anbindungsdaten an den Status-Server.</summary>
    public ICommand SaveCommand { get; }

    /// <summary>Schließt den Wizard nach erfolgreicher Übertragung.</summary>
    public ICommand FinishCommand { get; }

    /// <summary>Prüft die Remote-Status-Konfiguration und lädt nicht geheime Metadaten
    /// einer vorhandenen Anbindung zur Vorbefüllung von Name und App-ID.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
            return;

        IsBusy = true;
        ErrorMessage = null;
        try
        {
            var statusResult = await _adminService.GetStatusAsync(cancellationToken).ConfigureAwait(true);
            if (statusResult.Success && statusResult.Value is not null)
            {
                CanContinueToInput = true;
                var status = statusResult.Value;
                ConnectionStatusText = status.TotalCount == 0
                    ? "Auf dem Status-Server ist noch keine GitHub-App eingerichtet. Im nächsten Schritt können Sie die Daten eingeben."
                    : status.IsComplete
                        ? "Auf dem Status-Server ist bereits eine vollständige GitHub-App-Anbindung eingerichtet. Beim Speichern werden ihre Daten ersetzt."
                        : "Auf dem Status-Server ist eine GitHub-App-Anbindung vorhanden, aber unvollständig. Beim Speichern werden die fehlenden Daten ersetzt.";

                if (status.Connections.Length == 1)
                {
                    AppName = status.Connections[0].Name;
                    AppIdText = status.Connections[0].AppId.ToString(CultureInfo.InvariantCulture);
                }
            }
            else
            {
                ConnectionStatusText = statusResult.ErrorMessage
                    ?? "Die Remote-Status-Verbindung konnte nicht geprüft werden.";
                CanContinueToInput = statusResult.ErrorKind
                    is not GitHubAppAdminErrorKind.MissingRemoteConnection
                    and not GitHubAppAdminErrorKind.InvalidRemoteConnection
                    and not GitHubAppAdminErrorKind.Unauthorized;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            CanContinueToInput = false;
            ConnectionStatusText = $"Die Verbindung zum Status-Server konnte nicht geprüft werden: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Verwirft die flüchtig gehaltenen Geheimnisse, z. B. beim Schließen des Fensters.</summary>
    public void ClearSecrets()
    {
        PrivateKey = string.Empty;
        WebhookSecret = string.Empty;
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        ErrorMessage = null;
        if (!ValidateInput(out var appId))
            return;

        IsBusy = true;
        try
        {
            var input = new GitHubAppAdminConnectionInput(
                AppName.Trim(),
                appId,
                PrivateKey.Trim(),
                WebhookSecret.Trim());
            var result = await _adminService.SaveConnectionAsync(input, cancellationToken).ConfigureAwait(true);
            if (!result.Success || result.Value is null)
            {
                ErrorMessage = result.ErrorMessage
                    ?? "Die GitHub-App-Anbindung konnte nicht gespeichert werden.";
                return;
            }

            ClearSecrets();
            WebhookUrl = result.Value.WebhookUrl.AbsoluteUri;
            CurrentStep = 2;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool ValidateInput(out long appId)
    {
        appId = 0;
        if (string.IsNullOrWhiteSpace(AppName))
        {
            ErrorMessage = "Bitte geben Sie den Namen der GitHub App ein.";
            return false;
        }

        if (AppName.Trim().Length > 200)
        {
            ErrorMessage = "Der Name der GitHub App darf höchstens 200 Zeichen lang sein.";
            return false;
        }

        if (!long.TryParse(AppIdText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out appId)
            || appId <= 0)
        {
            ErrorMessage = "Bitte geben Sie die App-ID als positive Zahl ein. Sie finden sie in den Einstellungen Ihrer GitHub App.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(PrivateKey))
        {
            ErrorMessage = "Bitte fügen Sie den Private Key der GitHub App ein.";
            return false;
        }

        if (!PrivateKey.Contains("-----BEGIN", StringComparison.Ordinal)
            || !PrivateKey.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
        {
            ErrorMessage = "Der Private Key sieht nicht wie eine PEM-Datei aus. Kopieren Sie den vollständigen Inhalt der von GitHub erzeugten PEM-Datei einschließlich der BEGIN- und END-Zeilen.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(WebhookSecret))
        {
            ErrorMessage = "Bitte geben Sie das Webhook Secret ein.";
            return false;
        }

        return true;
    }

    private void Cancel()
    {
        ClearSecrets();
        CloseRequested?.Invoke(this, false);
    }
}
