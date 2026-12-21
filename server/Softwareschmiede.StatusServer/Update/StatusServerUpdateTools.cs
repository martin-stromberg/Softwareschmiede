using System.ComponentModel;
using ModelContextProtocol.Server;

namespace Softwareschmiede.StatusServer.Update;

/// <summary>MCP-Tools der Update-Steuerung des Status-Servers. Der Endpunkt ist über
/// die Bearer-Relay-Token-Middleware abgesichert (gleiches Verfahren wie die maschinelle
/// Admin-API <c>/api/admin/github-apps</c>); die Tools selbst vertrauen der bereits
/// erfolgten Authentifizierung und lösen lediglich die bedarfsausgelöste
/// Update-Prüfung/-Installation aus. Die Installation erfordert die ausdrückliche
/// Downtime-Bestätigung des Aufrufers, weil sie den Server neu startet.</summary>
[McpServerToolType]
public sealed class StatusServerUpdateTools
{
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>Erstellt die Tool-Sammlung.</summary>
    /// <param name="scopeFactory">Scope-Factory — der Update-Service ist scoped,
    /// jeder Tool-Aufruf arbeitet in einem eigenen Gültigkeitsbereich.</param>
    public StatusServerUpdateTools(IServiceScopeFactory scopeFactory)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        _scopeFactory = scopeFactory;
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
        await using var scope = _scopeFactory.CreateAsyncScope();
        var updateService = scope.ServiceProvider.GetRequiredService<StatusServerUpdateService>();

        var checkResult = await updateService.CheckAndDownloadAsync(cancellationToken).ConfigureAwait(false);
        var outcomeText = $"check_outcome={checkResult.Outcome}";
        var messageText = string.IsNullOrWhiteSpace(checkResult.Message)
            ? string.Empty
            : $" check_message=\"{checkResult.Message}\"";

        if (!install)
            return $"{outcomeText}{messageText} install=not-requested";

        if (!confirmDowntime)
        {
            return $"{outcomeText}{messageText} install=rejected confirmDowntime=missing " +
                "(die Installation startet den Server neu und erfordert confirmDowntime=true)";
        }

        var installResult = await updateService.StartInstallAsync(confirmDowntime: true, cancellationToken)
            .ConfigureAwait(false);
        var installMessage = string.IsNullOrWhiteSpace(installResult.Message)
            ? string.Empty
            : $" install_message=\"{installResult.Message}\"";
        return $"{outcomeText}{messageText} install_outcome={installResult.Outcome}{installMessage}";
    }
}
