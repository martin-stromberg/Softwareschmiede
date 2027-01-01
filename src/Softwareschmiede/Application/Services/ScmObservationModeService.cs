using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Enums;

namespace Softwareschmiede.Application.Services;

/// <summary>Prüft zur Laufzeit, ob der bisherige Inbox-/Pull-Abruf für einen SCM-Provider
/// durch den GitHub-App-Weg ersetzt ist. Die Ablösung gilt ausschließlich für GitHub und nur,
/// wenn der Anwender den GitHub-App-Modus gewählt hat <em>und</em> die Einrichtung über den
/// Status-Endpunkt des Status-Servers (vollständige Anbindungsdaten) bestätigt ist. Jeder
/// nicht abfragbare oder unvollständige Zustand führt konservativ zu „nicht ersetzt":
/// Der Pull-Abruf bleibt aktiv, damit keine Ereignisse verloren gehen; bei einem Serverausfall
/// oder einer nachträglich entfernten Einrichtung reaktiviert er sich dadurch von selbst.</summary>
public sealed class ScmObservationModeService(
    AppSettingService settings,
    IGitHubAppAdminService gitHubAppAdminService,
    ILogger<ScmObservationModeService> logger)
{
    /// <summary>Provider-Präfix des GitHub-Plugins; deckungsgleich mit dem Präfix, den der
    /// serverseitige Webhook-Transformer in die generischen Beobachtungen einträgt.</summary>
    public const string GitHubPluginPrefix = "Softwareschmiede.GitHub";

    /// <summary>Ermittelt, ob der Inbox-/Pull-Abruf für den Provider ruhen soll.</summary>
    /// <param name="pluginPrefix">Der Provider-Präfix des SCM-Plugins.</param>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn der GitHub-App-Weg die Beobachtung des Providers
    /// bestätigt übernommen hat; andernfalls <see langword="false"/>.</returns>
    public async Task<bool> IsInboxPullReplacedAsync(string pluginPrefix, CancellationToken ct = default)
    {
        if (!string.Equals(pluginPrefix, GitHubPluginPrefix, StringComparison.OrdinalIgnoreCase))
            return false;
        if (await settings.GetScmObservationModeAsync(ct) is not ScmObservationMode.GitHubApp)
            return false;

        var status = await gitHubAppAdminService.GetStatusAsync(ct);
        if (status.Success && status.Value is not null)
        {
            if (status.Value.IsComplete)
                return true;
            logger.LogInformation(
                "Der GitHub-App-Modus ist gewählt, aber die Einrichtung ist noch nicht vollständig bestätigt; der bisherige Abruf für GitHub bleibt aktiv.");
            return false;
        }

        logger.LogInformation(
            "Der GitHub-App-Modus ist gewählt, aber der Einrichtungsstatus kann nicht bestätigt werden ({Error}); der bisherige Abruf für GitHub bleibt aktiv.",
            status.ErrorMessage ?? status.ErrorKind.ToString());
        return false;
    }
}
