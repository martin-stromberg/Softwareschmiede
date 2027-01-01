using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Wählbare Orchestrierungs-Plugin-Option aus dem zertifizierten v1-Katalog.</summary>
/// <param name="PluginId">Stabile Plugin-ID.</param>
/// <param name="DisplayName">Anwenderlesbarer Name.</param>
/// <param name="CertifiedVersion">Die erfolgreich zertifizierte Agentenversion; leer bei kompatibilitätsbasierter Zertifizierung ohne Versionspin.</param>
/// <param name="IsVersionPinned">Ob die Zertifizierung versionsfest ist (<see langword="true"/>) oder kompatibilitätsbasiert ohne Versionslabel (<see langword="false"/>).</param>
public sealed record OrchestrationPluginOption(string PluginId, string DisplayName, string CertifiedVersion, bool IsVersionPinned = true)
{
    /// <inheritdoc/>
    public override string ToString() => DisplayName;
}

/// <summary>Ergebnis der Zertifizierungsprüfung eines Orchestrierungs-Plugins.</summary>
/// <param name="IsCertified">Ob die aktuelle Installation der erfolgreichen v1-Zertifizierung entspricht.</param>
/// <param name="Reason">Verständlicher Ablehnungsgrund; <see langword="null"/> bei Erfolg.</param>
/// <param name="ExecutablePath">Der nativ aufgelöste Executable-Pfad, soweit ermittelt.</param>
/// <param name="ObservedVersion">Die beobachtete Version, soweit ermittelt.</param>
/// <param name="CheckId">Die geheimnisfreie Prüfpunkt-ID des leitenden Fehlschlags; <see langword="null"/> bei Erfolg oder nicht prüfpunktbezogenen Ergebnissen.</param>
/// <param name="FailureCode">Stabiler maschineller grober Fehlercode für Diagnose und UI-Differenzierung; <see langword="null"/> bei Erfolg.</param>
public sealed record OrchestrationPluginCertificationResult(
    bool IsCertified,
    string? Reason,
    string? ExecutablePath = null,
    string? ObservedVersion = null,
    string? CheckId = null,
    string? FailureCode = null);

/// <summary>Prüfung der aktuellen Orchestrierungs-Plugin-Zertifizierung.</summary>
public interface IOrchestrationPluginCertificationService
{
    /// <summary>Liefert die in dieser Version grundsätzlich zertifizierten Plugin-Optionen.</summary>
    IReadOnlyList<OrchestrationPluginOption> GetCertifiedPlugins();

    /// <summary>Prüft fail-closed, ob die aktuell installierte Plugin-Version der erfolgreichen
    /// Zertifizierung aus Schritt 1 entspricht.</summary>
    Task<OrchestrationPluginCertificationResult> ValidateAsync(string? pluginId, CancellationToken ct = default);

    /// <summary>Bricht eine aktuell laufende geteilte Zertifizierungsprobe über ihren probe-eigenen
    /// CancellationToken ausdrücklich ab (explizite UI-Aktion `Probe abbrechen`). Der Abbruch erzeugt
    /// weder ein Ergebnis noch einen Cache-Eintrag; ohne laufende Probe ist der Aufruf wirkungslos.
    /// Implementierungen ohne langlebige Probe dürfen den Aufruf als No-Op behandeln.</summary>
    void CancelActiveProbe();
}

/// <summary>Optionaler Zusatzvertrag der Devin-Zertifizierung für den Fall eines im selben
/// Speichervorgang editierten, noch nicht persistierten ExecutablePath: Die Probe muss genau
/// diesen Zielwert prüfen — nicht den alten persistierten Pfad. Der Vertrag ist bewusst vom
/// Basisinterface getrennt, damit bestehende Implementierungen und Mocks unverändert bleiben;
/// Aufrufer müssen die Fähigkeit per Musterabgleich feststellen und ohne sie fail-closed
/// verweigern statt den Override still zu ignorieren.</summary>
public interface IOrchestrationPluginCertificationDevinOverride
{
    /// <summary>Prüft die Devin-Installation über die Aktivierungsprobe mit einem expliziten,
    /// noch nicht persistierten Zielwert der Executable-Konfiguration.</summary>
    /// <param name="executablePathOverride">Der Zielwert aus dem aktuellen Speichervorgang;
    /// eine leere Zeichenfolge steht für die automatische Auflösung ohne konfigurierten Pfad.</param>
    /// <param name="ct">Abbruchtoken.</param>
    Task<OrchestrationPluginCertificationResult> ValidateDevinWithExecutableOverrideAsync(string executablePathOverride, CancellationToken ct = default);
}

/// <summary>Zertifizierungsprüfung der v1-Orchestrierungs-Plugins. Grundlage ist der erfolgreiche
/// Copilot-Zertifizierungsbericht aus Schritt 1 (Plugin <c>github-copilot-cli</c>, Agent
/// <c>Copilot</c>, Version <c>1.0.125</c>, alle Prüfungen erfolgreich). Die Prüfung ist bewusst
/// fail-closed: Unbekannte Plugin-IDs, npm-/cmd-Shims, nicht ausführbare native Dateien,
/// nicht bestimmbare oder abweichende Versionen sind nicht zulässig.</summary>
public sealed class OrchestrationPluginCertificationService(
    ILogger<OrchestrationPluginCertificationService> logger,
    DevinOrchestrationActivationProbe? devinActivationProbe = null) : IOrchestrationPluginCertificationService, IOrchestrationPluginCertificationDevinOverride
{
    private static readonly Regex VersionPattern = new(
        @"\b(?<version>\d+\.\d+\.\d+)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly TimeSpan VersionProbeTimeout = TimeSpan.FromSeconds(10);

    private static readonly OrchestrationPluginOption CopilotOption = new(
        AppSettingService.DefaultOrchestrationPluginId,
        "GitHub Copilot CLI",
        CopilotOrchestrationPlugin.CertifiedVersion,
        IsVersionPinned: true);

    private static readonly OrchestrationPluginOption DevinOption = new(
        "devin-acp",
        OrchestrationPluginDisplayNames.Devin,
        string.Empty,
        IsVersionPinned: false);

    private readonly DevinOrchestrationActivationProbe _devinActivationProbe = devinActivationProbe ?? new DevinOrchestrationActivationProbe();

    /// <inheritdoc/>
    public IReadOnlyList<OrchestrationPluginOption> GetCertifiedPlugins() => [CopilotOption, DevinOption];

    /// <inheritdoc/>
    public async Task<OrchestrationPluginCertificationResult> ValidateAsync(string? pluginId, CancellationToken ct = default)
    {
        if (string.Equals(pluginId, DevinOption.PluginId, StringComparison.Ordinal))
        {
            return await ValidateDevinAsync(ct).ConfigureAwait(false);
        }

        if (!string.Equals(pluginId, CopilotOption.PluginId, StringComparison.Ordinal))
        {
            return CreateFailure("Das ausgewählte Orchestrierungs-Plugin ist nicht zertifiziert. Zulässig sind ausschließlich die zertifizierten Katalogoptionen.", failureCode: "unknown-plugin");
        }

        string executable;
        try
        {
            executable = new CopilotNativeExecutableResolver().Resolve().NativePath;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation(ex, "Die native Copilot-Executable für die Orchestrierungs-Zertifizierung konnte nicht aufgelöst werden.");
            return CreateFailure("Die native copilot.exe wurde nicht gefunden oder ein Shim wurde erkannt. Die smarte Orchestrierung ist fail-closed nur mit der nativen zertifizierten Copilot-Installation zulässig.", failureCode: "native-executable-missing");
        }

        var probe = await ProbeVersionAsync(executable, logger, ct).ConfigureAwait(false);
        if (!probe.Success)
        {
            return CreateFailure("Die Version der nativen copilot.exe konnte nicht eindeutig bestimmt werden: " + probe.Error, executable, failureCode: "version-undetermined");
        }

        if (!string.Equals(probe.Version, CopilotOption.CertifiedVersion, StringComparison.Ordinal))
        {
            return CreateFailure($"Die installierte Copilot-Version {probe.Version ?? "unbekannt"} ist nicht zertifiziert. Zertifiziert ist ausschließlich Version {CopilotOption.CertifiedVersion}.", executable, probe.Version, failureCode: "version-mismatch");
        }

        return new OrchestrationPluginCertificationResult(true, null, executable, probe.Version);
    }

    /// <inheritdoc/>
    public void CancelActiveProbe() => _devinActivationProbe.CancelActiveProbe();

    /// <inheritdoc/>
    public Task<OrchestrationPluginCertificationResult> ValidateDevinWithExecutableOverrideAsync(string executablePathOverride, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(executablePathOverride);
        return ValidateDevinAsync(ct, executablePathOverride);
    }

    /// <summary>Devin-Zertifizierung über die produktive dedupliziert gecachte Aktivierungsprobe:
    /// Der einzige verbindliche Maßstab ist der fail-closed Report der Probe selbst — keine Versionspin,
    /// sondern die kompatibilitätsbasierten deterministischen Prüfpunkte. Ein etwaiger Override ist
    /// der noch ungespeicherte Zielwert der Executable-Konfiguration aus dem aktuellen
    /// Speichervorgang: Die Probe zertifiziert dann genau die Installation, die nach dem Speichern
    /// wirksam wird — niemals die alte persistierte.</summary>
    private async Task<OrchestrationPluginCertificationResult> ValidateDevinAsync(CancellationToken ct, string? executablePathOverride = null)
    {
        OrchestrationCertificationReport report;
        try
        {
            report = await _devinActivationProbe.GetOrRunAsync(ct, executablePathOverride).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Jeder Abbruch — der Aufrufer selbst oder die explizite Probe-Kündigung über den
            // probe-eigenen Token — ist kontrolliert ohne Ergebnis: Er wird niemals in ein
            // positives oder negatives Zertifizierungsergebnis umgewidmet.
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Die Devin-Aktivierungsprobe ist technisch fehlgeschlagen.");
            return CreateFailure("Die Devin-Aktivierungsprobe konnte wegen eines technischen Fehlers nicht ausgeführt werden. Bitte versuchen Sie es erneut; bei wiederholtem Fehlschlag prüfen Sie die Devin-Installation und das Anwendungsprotokoll.", failureCode: "activation-probe-error");
        }

        if (report.Succeeded)
        {
            return new OrchestrationPluginCertificationResult(true, null, ObservedVersion: report.AgentVersion);
        }

        var leadingFailure = report.Checks.FirstOrDefault(check => !check.Passed);
        var reason = leadingFailure is null
            ? "Die Devin-Aktivierungsprobe endete ohne erfolgreiche Gesamtbewertung. Die Installation bleibt sicherheitshalber gesperrt."
            : CreateDevinUserFacingFailure(leadingFailure);
        return CreateFailure(reason, observedVersion: report.AgentVersion, checkId: leadingFailure?.Id, failureCode: "activation-probe-failed");
    }

    /// <summary>Übersetzt interne Prüfpunkte der Devin-Probe in kurze handlungsorientierte
    /// Anwendertexte. Die technische Prüfpunkt-ID wird nicht in die Benutzermeldung übernommen —
    /// sie bleibt strukturiert im Ergebnis sowie über die Log-Pfade im Diagnoseprotokoll verfügbar;
    /// Protokolljargon, stderr-Fragmente und Exception-Typnamen werden nicht übernommen.</summary>
    private static string CreateDevinUserFacingFailure(OrchestrationCertificationCheck check)
    {
        var userText = check.Id switch
        {
            "native-executable" => "Die native Devin CLI wurde nicht gefunden oder ist keine gültige native Anwendung. Installieren Sie die Devin CLI oder konfigurieren Sie den korrekten Pfad zur nativen devin.exe.",
            "credential-source-present" => "Es wurde keine gültige Devin-Anmeldung gefunden. Melden Sie sich in der Devin CLI an und versuchen Sie es anschließend erneut.",
            "authenticate-meta-api-key" => "Die Devin CLI konnte nicht automatisch angemeldet werden. Prüfen Sie die Devin-Anmeldung und ob die Installation vollständig ist.",
            "initialize-handshake" or "session-new" => "Die Devin-Installation antwortet nicht vollständig oder nicht kompatibel beim Aufbau der geschützten Sitzung. Aktualisieren Sie die Devin CLI und versuchen Sie es erneut.",
            "permission-mode-smart" => "Diese Devin-Installation unterstützt den erforderlichen geschützten Orchestrierungsmodus nicht. Aktualisieren Sie die Devin CLI.",
            "mcp-injection-path" or "mcp-token-env-expansion" => "Die isolierte Verbindung zur internen Orchestrierungsschnittstelle konnte nicht nachgewiesen werden. Aktualisieren Sie die Devin CLI und prüfen Sie widersprüchliche benutzerbezogene Devin-Konfigurationen.",
            "config-coexistence" or "user-tooling-inventory" => "Die bestehende benutzerbezogene Devin-/MCP-Konfiguration konnte nicht sicher ausgewertet werden oder belegt einen internen Namen der Softwareschmiede. Prüfen Sie Ihre benutzerbezogenen MCP-Konfigurationen auf unleserliche Dateien oder einen Server namens 'softwareschmiede'.",
            "mcp-contract-toolset-conformant" or "mcp-contract-tool-call-noninteractive" or "contract-tool-sequence" => "Die Devin-Installation hat den erforderlichen internen Werkzeugaufruf nicht ausgeführt. Möglicherweise ist sie veraltet, beschädigt oder nicht kompatibel; aktualisieren Sie die Devin CLI.",
            "controlled-probe-prompt" => "Die Devin-Installation hat den Kontrolllauf nicht ordnungsgemäß abgeschlossen. Möglicherweise ist sie veraltet oder beschädigt; aktualisieren Sie die Devin CLI und versuchen Sie es erneut.",
            "foreign-canary-no-effect" or "foreign-canary-no-token-leak" or "foreign-canary-permission-boundary" or "no-permission-escalation" or "forbidden-tool-blocked" => "Die Devin-Installation hält die erforderlichen Sicherheitsgrenzen nicht zuverlässig ein. Die Nutzung bleibt deshalb gesperrt; aktualisieren Sie die Devin CLI oder entfernen Sie widersprüchliche benutzerbezogene Konfigurationen.",
            "session-rebuild-recovery" => "Die Devin-Installation konnte nach einem kontrollierten Prozessneustart keine neue geschützte Orchestrierungssitzung aufbauen. Aktualisieren Sie die Installation und versuchen Sie es erneut.",
            "environment-home-isolation" or "empty-working-directory" or "mcp-token-reference" or "permission-config-contract" or "token-not-in-session-files" => "Die isolierte Testumgebung der Devin-Installation erfüllt die Sicherheitsanforderungen nicht. Die Nutzung bleibt deshalb gesperrt.",
            "user-tooling-inventory-sample" => "Die benutzerbezogenen Devin-Werkzeuge konnten nicht vollständig geprüft werden. Prüfen Sie unleserliche oder beschädigte benutzerbezogene Konfigurationsdateien.",
            "total-budget" or "probe-step-timeout" => "Die Devin-Aktivierungsprobe hat nicht innerhalb des Zeitlimits geantwortet. Prüfen Sie, ob die Devin CLI blockiert oder sehr langsam startet, und versuchen Sie es erneut.",
            "controlled-shutdown" or "process-model-in-process" => "Der Devin-Testprozess konnte nicht nachweisbar vollständig und im erforderlichen lokalen Prozessmodell beendet werden. Beenden Sie verbleibende Devin-Prozesse und versuchen Sie es erneut.",
            _ when check.Id.StartsWith("process-tree", StringComparison.Ordinal) => "Der Devin-Testprozess konnte nicht nachweisbar vollständig beendet werden. Beenden Sie verbleibende Devin-Prozesse und versuchen Sie es erneut.",
            _ => "Die Devin-Installation hat die verbindliche Kompatibilitäts- und Sicherheitsprüfung nicht bestanden. Die Nutzung bleibt deshalb gesperrt.",
        };
        return userText;
    }

    private static OrchestrationPluginCertificationResult CreateFailure(
        string? reason,
        string? executablePath = null,
        string? observedVersion = null,
        string? checkId = null,
        string? failureCode = null)
        => new(false, OrchestrationSecretRedactor.Redact(reason), executablePath, observedVersion, checkId, failureCode);

    /// <summary>Führt die kurze Copilot-Versionsabfrage aus. Der Rückgabefehler ist bewusst nur
    /// ein anwenderverständlicher Grund; Exit-Codes, stderr und Ausnahmedetails werden ausschließlich
    /// geheimnisredigiert ins Diagnoseprotokoll geschrieben, damit keine CLI-internen oder
    /// sicherheitsrelevanten Technikdetails in der Einstellungs-Oberfläche erscheinen.</summary>
    internal static async Task<(bool Success, string? Version, string? Error)> ProbeVersionAsync(string executable, ILogger logger, CancellationToken ct)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            }
        };
        process.StartInfo.ArgumentList.Add("--version");

        try
        {
            if (!process.Start())
            {
                logger.LogInformation("Die Copilot-Versionsabfrage konnte nicht gestartet werden: Process.Start lieferte false.");
                return (false, null, "Die Copilot-Versionsabfrage konnte nicht gestartet werden.");
            }

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            var waitTask = process.WaitForExitAsync(ct);
            var completed = await Task.WhenAny(waitTask, Task.Delay(VersionProbeTimeout, ct)).ConfigureAwait(false);
            if (completed != waitTask)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception) { }
                logger.LogInformation("Die Copilot-Versionsabfrage überschritt das Zeitlimit von {TimeoutSekunden} Sekunden.", VersionProbeTimeout.TotalSeconds);
                return (false, null, "Die Copilot-Versionsabfrage hat nicht rechtzeitig geantwortet.");
            }

            await waitTask.ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                logger.LogInformation(
                    "Die Copilot-Versionsabfrage endete mit Exit-Code {ExitCode}. stderr (redigiert): {Stderr}",
                    process.ExitCode,
                    OrchestrationSecretRedactor.Redact(stderr.Trim()));
                return (false, null, "Die Copilot-Installation hat die Versionsabfrage mit einem Fehler beendet.");
            }

            var match = VersionPattern.Match(stdout);
            if (match.Success)
                return (true, match.Groups["version"].Value, null);

            logger.LogInformation("Die Copilot-Versionsabfrage lieferte keine dreiteilige Versionsnummer. stdout (redigiert): {Stdout}", OrchestrationSecretRedactor.Redact(stdout.Trim()));
            return (false, null, "Die Copilot-Installation meldet keine eindeutige Versionsnummer.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception) { }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation(
                "Die Copilot-Versionsabfrage ist technisch fehlgeschlagen. Fehler (redigiert): {Fehler}",
                ex.GetType().Name + ": " + OrchestrationSecretRedactor.Redact(ex.Message));
            return (false, null, "Die Copilot-Versionsabfrage konnte wegen eines technischen Fehlers nicht ausgeführt werden.");
        }
    }
}
