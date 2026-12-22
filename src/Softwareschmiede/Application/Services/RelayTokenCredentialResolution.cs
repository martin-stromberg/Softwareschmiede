using Softwareschmiede.Domain.Interfaces;

namespace Softwareschmiede.Application.Services;

/// <summary>Zentrale, einzige Auflösungslogik der Relay-Token-Credentials (Zwei-Token-Modell,
/// Schritt-3-Anwenderentscheidung vom 2026-12-22, Option 2). Es gibt genau zwei Tokens mit
/// sauberer Trennung — keine verstreuten Sonderfälle, kein stiller Fallback:
/// <list type="bullet">
/// <item><description>Das <b>Haupttoken</b> (<see cref="AppSettingService.RemoteStatusRelayTokenCredentialTarget"/>)
/// bedient den Snapshot-Push der Remote-Übersicht, den klassischen Arbeitsauftrags-Pull und
/// die Admin-API-Zugriffe (z. B. GitHub-App-Einrichtung/-Diagnose).</description></item>
/// <item><description>Das <b>Smart-Token</b> (<see cref="AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget"/>)
/// dient ausschließlich dem smarten Orchestrierungs-Pull — der Aktivierungsprobe
/// (<see cref="SmartOrchestrationPullProbe"/>) wie dem Laufzeit-Abruf
/// (<see cref="ScmSmartWorkOrderPullService"/>).</description></item>
/// </list>
/// Damit sind beide Verarbeitungsmodi jederzeit verlustfrei wechselbar: Das Haupttoken kann
/// dauerhaft der Consumer-Art des klassischen Pulls registriert bleiben, das Smart-Token der
/// Art „Smarte Orchestrierung" — ein Umhängen der Token-Art am Server ist im Zweitoken-Betrieb
/// nicht mehr erforderlich. Ein fehlendes Smart-Token wird niemals still durch das Haupttoken
/// ersetzt: Die Aktivierung wird ehrlich verweigert und der Laufzeitdienst meldet die fehlende
/// Hinterlegung als konfigurierbaren Zustand.
/// Alle produktiven Verbraucher beziehen ihr Token ausschließlich über diese Auflösung, damit
/// die Zuordnung „welcher Pfad nutzt welches Token" genau hier und nirgendwo sonst entschieden
/// wird.</summary>
public static class RelayTokenCredentialResolution
{
    /// <summary>Löst das Haupttoken auf: Snapshot-Push, klassischer Pull und Admin-API.</summary>
    /// <param name="credentialStore">Der CredentialStore der Installation.</param>
    /// <returns>Das hinterlegte Haupttoken oder <see langword="null"/>, wenn keines hinterlegt ist.</returns>
    public static string? ResolveMainToken(ICredentialStore credentialStore)
        => RegisterForRedaction(credentialStore.GetCredential(AppSettingService.RemoteStatusRelayTokenCredentialTarget));

    /// <summary>Löst das dedizierte Smart-Token auf: ausschließlich der smarte
    /// Orchestrierungs-Pull (Aktivierungsprobe und Laufzeit-Abruf).</summary>
    /// <param name="credentialStore">Der CredentialStore der Installation.</param>
    /// <returns>Das hinterlegte Smart-Token oder <see langword="null"/>, wenn keines hinterlegt ist.</returns>
    public static string? ResolveSmartOrchestrationToken(ICredentialStore credentialStore)
        => RegisterForRedaction(credentialStore.GetCredential(AppSettingService.RemoteStatusSmartOrchestrationTokenCredentialTarget));

    // Die Relay-Tokens werden an der einzigen Auflösungsstelle prozessweit im zentralen
    // Geheimnis-Redactor registriert: Würde ein fehlerhafter oder kompromittierter Server das
    // Token in einem Fehlertext spiegeln, stünde es sonst im Klartext in UI und Protokoll.
    // Die Registrierung ist idempotent und überlebt bewusst auch eine Token-Rotation.
    private static string? RegisterForRedaction(string? token)
    {
        Softwareschmiede.Infrastructure.Orchestration.OrchestrationSecretRedactor.RegisterProcessLifetimeSecret(token);
        return token;
    }
}
