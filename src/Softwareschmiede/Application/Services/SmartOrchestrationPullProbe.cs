using Microsoft.Extensions.Logging;
using Softwareschmiede.Domain.Interfaces;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Application.Services;

/// <summary>Der Ausgang eines Probe-Abrufs der Pending-Schnittstelle der smarten Orchestrierung.</summary>
public enum SmartOrchestrationPullProbeOutcome
{
    /// <summary>Der Abruf ist protokollkompatibel möglich — die Abholfähigkeit ist nachgewiesen.</summary>
    Success,

    /// <summary>Die Verbindung ist nicht vollständig konfiguriert (Remote-Status deaktiviert,
    /// URL fehlt/ungültig oder kein Relay-Token hinterlegt) — ein Abruf ist strukturell unmöglich.</summary>
    NotConfigured,

    /// <summary>Der Server hat den Probe-Abruf dauerhaft abgelehnt (HTTP 400/401/403 —
    /// z. B. Token nicht für die Consumer-Art der smarten Orchestrierung registriert oder
    /// widerrufen). Die Ablehnung heilt nicht durch Wiederholung, sondern nur durch eine
    /// Token-/Konfigurationskorrektur.</summary>
    PermanentFailure,

    /// <summary>Der Server ist derzeit nicht erreichbar oder antwortet mit einem temporären
    /// Fehler — die Abholfähigkeit kann jetzt nicht nachgewiesen werden, ohne dass eine
    /// dauerhafte Ablehnung vorläge.</summary>
    TransientFailure,
}

/// <summary>Ergebnis eines Probe-Abrufs. <paramref name="Detail"/> trägt die geheimnisfreie
/// konkrete Ursache (inkl. serverseitigem Fehlerdetail bei permanenten Ablehnungen) und ist
/// bei <see cref="SmartOrchestrationPullProbeOutcome.Success"/> <see langword="null"/>.</summary>
/// <param name="Outcome">Der Ausgang der Probe.</param>
/// <param name="Detail">Die geheimnisfreie konkrete Ursache oder <see langword="null"/>.</param>
public sealed record SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome Outcome, string? Detail)
{
    /// <summary>Erfolgreiche Probe.</summary>
    public static readonly SmartOrchestrationPullProbeResult Successful = new(SmartOrchestrationPullProbeOutcome.Success, null);
}

/// <summary>Abstraktion des Probe-Abrufs der Abholfähigkeit der smarten Orchestrierung —
/// für die Aktivierungszertifizierung und deren Tests.</summary>
public interface ISmartOrchestrationPullProbe
{
    /// <summary>Führt den Probe-Abruf aus.</summary>
    /// <param name="ct">Abbruchtoken.</param>
    /// <returns>Das klassifizierte Probeergebnis; niemals <see langword="null"/>.</returns>
    Task<SmartOrchestrationPullProbeResult> ProbeAsync(CancellationToken ct = default);
}

/// <summary>Probe-Abruf der Pending-Schnittstelle mit deklarierter Consumer-Art
/// <see cref="ScmWorkOrderConsumerKind.SmartOrchestration"/>: der End-to-End-Nachweis der
/// Abholfähigkeit für die Aktivierungszertifizierung. Die Probe löst exakt dieselbe
/// Verbindungskonfiguration auf wie der produktive Pull-Dienst und ist seitenefektfrei —
/// <c>GET /pending</c> listet ausschließlich, ohne einen Auftrag zu reservieren (kein Claim).
/// Sie verändert niemals den Verarbeitungsmodus und aktiviert keinen klassischen Fallback.</summary>
public sealed class SmartOrchestrationPullProbe(
    AppSettingService settings,
    ICredentialStore credentialStore,
    ScmWorkOrderPullClient client,
    ILogger<SmartOrchestrationPullProbe> logger) : ISmartOrchestrationPullProbe
{
    private const int ProbeMaxCount = 1;

    /// <inheritdoc/>
    public async Task<SmartOrchestrationPullProbeResult> ProbeAsync(CancellationToken ct = default)
    {
        var enabled = await settings.GetRemoteStatusEnabledAsync(ct).ConfigureAwait(false);
        var url = await settings.GetRemoteStatusUrlAsync(ct).ConfigureAwait(false);
        // Zwei-Token-Modell: Die Probe prüft exakt die Abholfähigkeit des produktiven
        // smarten Pulls — folglich mit demselben dedizierten Smart-Token, niemals mit dem
        // Haupttoken des Push-/Classic-Pfads. Ein fehlendes Smart-Token ist keine
        // Verbindungsunmöglichkeit im Netzsinne, sondern eine fehlende Hinterlegung und
        // wird als solche benannt (manueller Provisionierungspfad über die Server-Administration).
        var token = RelayTokenCredentialResolution.ResolveSmartOrchestrationToken(credentialStore);
        if (!enabled || string.IsNullOrWhiteSpace(url))
        {
            return new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.NotConfigured,
                "Die Remote-Status-Verbindung zum Status-Server ist nicht aktiviert oder es ist keine Server-URL hinterlegt.");
        }
        if (string.IsNullOrWhiteSpace(token))
        {
            return new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.NotConfigured,
                "Es ist kein Token für die smarte Orchestrierung hinterlegt. Erstellen Sie in der Administration des Status-Servers einen Token mit der Consumer-Art „Smarte Orchestrierung“ — das ist die Zweck-Kennzeichnung des Tokens in der Server-Administration — (oder stellen Sie einen vorhandenen Token auf diese Art um) und hinterlegen Sie ihn im Abschnitt „Remote-Übersicht“ der Einstellungen im Feld „Token für die smarte Orchestrierung“.");
        }
        if (!RemoteStatusUrlParser.TryCreateScmWorkOrderApiBaseUrl(url, out var apiBaseUrl, out var urlError) || apiBaseUrl is null)
        {
            return new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.NotConfigured,
                "Die Status-Server-URL kann für den Arbeitsauftrags-Abruf nicht verwendet werden: " + (urlError ?? "ungültige Adresse."));
        }

        ScmWorkOrderPendingResponse pending;
        try
        {
            pending = await client.GetPendingAsync(apiBaseUrl, token, ProbeMaxCount, ScmWorkOrderConsumerKind.SmartOrchestration, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ScmWorkOrderPullErrorClassification.IsPullCommunicationError(ex))
        {
            // HTTP 404 auf dem Pending-Endpunkt selbst bedeutet: Die Schnittstelle existiert auf
            // diesem Server nicht (falsche Server-URL, veralteter Server, Reverse-Proxy-Fehler) —
            // eine strukturell permanente Konstellation, keine vorübergehende Störung. Die
            // einzelauftragsbezogene 404-Ausnahme der Klassifizierung gilt hier nicht, weil die
            // Probe ausschließlich den Pending-Endpunkt aufruft.
            if (ex is ScmWorkOrderPullApiException { StatusCode: System.Net.HttpStatusCode.NotFound })
            {
                logger.LogWarning(ex, "Der Probe-Abruf der smarten Arbeitsaufträge hat die Pending-Schnittstelle auf dem Status-Server nicht gefunden.");
                return new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.PermanentFailure,
                    ex.Message + " Prüfen Sie im Abschnitt „Remote-Übersicht“ der Einstellungen die Server-URL und stellen Sie sicher, dass der Status-Server aktuell ist — eine veraltete Server-Version oder eine falsche Adresse stellt die Abruf-Schnittstelle für Arbeitsaufträge nicht bereit.");
            }
            if (ScmWorkOrderPullErrorClassification.IsPermanentRejection(ex))
            {
                logger.LogWarning(ex, "Der Probe-Abruf der smarten Arbeitsaufträge wurde vom Status-Server dauerhaft abgelehnt.");
                return new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.PermanentFailure, ex.Message);
            }

            logger.LogInformation(ex, "Der Probe-Abruf der smarten Arbeitsaufträge ist transient fehlgeschlagen.");
            return new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.TransientFailure, ex.Message);
        }

        if (pending.ProtocolVersion != ScmWorkOrderPullProtocolVersion.Current)
        {
            return new SmartOrchestrationPullProbeResult(SmartOrchestrationPullProbeOutcome.PermanentFailure,
                $"Der Status-Server verwendet die nicht unterstützte Arbeitsauftrags-Protokollversion {pending.ProtocolVersion} (erwartet: {ScmWorkOrderPullProtocolVersion.Current}). Ein Update der Anwendung oder des Servers ist erforderlich.");
        }

        return SmartOrchestrationPullProbeResult.Successful;
    }
}
