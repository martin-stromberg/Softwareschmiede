using System.ComponentModel;
using ModelContextProtocol.Server;
using Softwareschmiede.StatusServer.Security;

namespace Softwareschmiede.StatusServer.Update;

/// <summary>MCP-Tools der Update-Steuerung des Status-Servers. Der Endpunkt ist über
/// die Admin-Maschinentoken-Middleware abgesichert (dediziertes Secret
/// <see cref="McpAdminAccessValidator.ConfigurationKey"/> — Consumer-Relay-Tokens
/// haben hier bewusst keinen Zugang, siehe die Bedrohungsbetrachtung unter
/// <c>docs/projects/projekt-ereignisverarbeitung/schritt-2-bedrohungsbetrachtung-update-trigger.md</c>).
/// Jeder Aufruf wird audit-protokolliert (Token-Fingerabdruck, Parameter, Ergebnis);
/// Installationsauslösungen unterliegen dem persistenten Stunden-Rate-Limit
/// (<see cref="UpdateTriggerRateLimiter"/>) gegen Dauer-Neustart-Schleifen.</summary>
[McpServerToolType]
public sealed class StatusServerUpdateTools
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<StatusServerUpdateTools> _logger;

    /// <summary>Erstellt die Tool-Sammlung.</summary>
    /// <param name="scopeFactory">Scope-Factory — der Update-Service ist scoped,
    /// jeder Tool-Aufruf arbeitet in einem eigenen Gültigkeitsbereich.</param>
    /// <param name="httpContextAccessor">Zugriff auf den Audit-Fingerabdruck des
    /// authentifizierten Admin-Tokens (von der Middleware im HttpContext hinterlegt).</param>
    /// <param name="logger">Der Audit-Logger.</param>
    public StatusServerUpdateTools(
        IServiceScopeFactory scopeFactory,
        IHttpContextAccessor httpContextAccessor,
        ILogger<StatusServerUpdateTools> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        ArgumentNullException.ThrowIfNull(logger);
        _scopeFactory = scopeFactory;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    /// <summary>Stößt die Update-Prüfung (inkl. Download eines gefundenen Pakets)
    /// bedarfsausgelöst an und installiert auf ausdrückliche Bestätigung.</summary>
    /// <param name="install">Bei <see langword="true"/> wird nach erfolgreicher Prüfung
    /// auch die Installation angestoßen.</param>
    /// <param name="confirmDowntime">Pflichtbestätigung für die Installation: muss
    /// <see langword="true"/> sein, wenn <paramref name="install"/> gesetzt ist — die
    /// Installation startet den Server neu.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Strukturierter Ergebnistext des ausgeführten Laufs.</returns>
    [McpServerTool(Name = "trigger_update")]
    [Description("Stößt die Update-Prüfung des Softwareschmiede-Status-Servers bedarfsausgelöst an " +
        "(Download inklusive). Mit install=true und confirmDowntime=true wird das geladene Paket " +
        "auch installiert — die Installation startet den Server neu.")]
    public async Task<string> TriggerUpdateAsync(
        bool install = false,
        bool confirmDowntime = false,
        CancellationToken cancellationToken = default)
    {
        var fingerprint = _httpContextAccessor.HttpContext?.Items[McpAdminAccessValidator.TokenFingerprintItemKey]
            as string ?? "unbekannt";
        _logger.LogInformation(
            "Audit: Update-Trigger aufgerufen — Admin-Token {TokenFingerprint}, install={Install}, confirmDowntime={ConfirmDowntime}.",
            fingerprint,
            install,
            confirmDowntime);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var updateService = scope.ServiceProvider.GetRequiredService<StatusServerUpdateService>();

        var checkResult = await updateService.CheckAndDownloadAsync(cancellationToken).ConfigureAwait(false);
        var outcomeText = $"check_outcome={checkResult.Outcome}";
        var messageText = string.IsNullOrWhiteSpace(checkResult.Message)
            ? string.Empty
            : $" check_message=\"{checkResult.Message}\"";

        if (!install)
        {
            _logger.LogInformation(
                "Audit: Update-Trigger abgeschlossen — Admin-Token {TokenFingerprint}, nur Prüfung, Ergebnis {CheckOutcome}.",
                fingerprint,
                checkResult.Outcome);
            return $"{outcomeText}{messageText} install=not-requested";
        }

        if (!confirmDowntime)
        {
            _logger.LogInformation(
                "Audit: Update-Trigger — Admin-Token {TokenFingerprint} beantragte Installation ohne Downtime-Bestätigung, abgelehnt.",
                fingerprint);
            return $"{outcomeText}{messageText} install=rejected confirmDowntime=missing " +
                "(die Installation startet den Server neu und erfordert confirmDowntime=true)";
        }

        var rateLimiter = scope.ServiceProvider.GetRequiredService<UpdateTriggerRateLimiter>();
        var reservation = await rateLimiter.TryReserveInstallStartAsync(cancellationToken).ConfigureAwait(false);
        if (reservation is null)
        {
            _logger.LogWarning(
                "Audit: Update-Trigger — Admin-Token {TokenFingerprint} überschreitet das Installations-Rate-Limit ({MaxPerHour}/Stunde), abgelehnt.",
                fingerprint,
                UpdateTriggerRateLimiter.MaxInstallStartsPerHour);
            return $"{outcomeText}{messageText} install=rejected rate_limit=exceeded " +
                $"(maximal {UpdateTriggerRateLimiter.MaxInstallStartsPerHour} Installationsauslösungen pro Stunde)";
        }

        // Bewusst losgelöst vom Request-Abbruchtoken: Bricht der MCP-Client die
        // Verbindung nach der Auslösungsentscheidung ab (oder beginnt der Server im
        // Zuge der Installation den eigenen Shutdown), darf der Installationsanlauf
        // nicht halb angestoßen in einem bibliotheksinternen Zwischenzustand enden.
        // Der Anlauf selbst ist ein kurzer, atomar wirkender Vorgang (Skriptstart);
        // die längere Prüf-/Download-Phase oben bleibt dagegen request-abbrechbar.
        var installResult = await updateService.StartInstallAsync(confirmDowntime: true, CancellationToken.None)
            .ConfigureAwait(false);
        if (installResult.Code != msTools.Updater.AutoUpdateResultCode.InstallationStarted)
        {
            // Die Reservierung wurde vorab atomar vergeben, damit gleichzeitige Aufrufe
            // das Limit nicht überschreiten. Meldet die Bibliothek eindeutig, dass kein
            // Installationsanlauf gestartet wurde, wird der Platz wieder freigegeben.
            // Bei einer Ausnahme bleibt sie dagegen vorsichtshalber bestehen, weil der
            // interne Anlaufzustand dann nicht zweifelsfrei bekannt ist (konservativ
            // höchstens eine stündliche Sperre zu viel, niemals eine Installation zu viel).
            await rateLimiter.ReleaseInstallStartAsync(reservation, CancellationToken.None).ConfigureAwait(false);
        }

        _logger.LogInformation(
            "Audit: Update-Trigger — Admin-Token {TokenFingerprint}, Installationsanlauf Ergebnis {InstallOutcome} ({InstallCode}).",
            fingerprint,
            installResult.Outcome,
            installResult.Code);
        var installMessage = string.IsNullOrWhiteSpace(installResult.Message)
            ? string.Empty
            : $" install_message=\"{installResult.Message}\"";
        return $"{outcomeText}{messageText} install_outcome={installResult.Outcome}{installMessage}";
    }
}
