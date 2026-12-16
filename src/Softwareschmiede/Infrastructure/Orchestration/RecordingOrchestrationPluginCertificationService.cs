using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Infrastructure.Orchestration;

/// <summary>Deterministisch steuerbarer Zertifizierungsdienst ausschließlich für den
/// Orchestrierungs-Testmodus. Er deckt beide Katalogoptionen (Copilot und Devin) ab und liest
/// Ergebnis, geheimnisfreien Grund, Prüfpunkt-ID sowie feste oder manuell gehaltene
/// Verzögerungen je Plugin bei jeder Probe erneut aus der atomar aktualisierbaren
/// Steuerdatei — ohne externe CLI und ohne Timing-Zufall. Jeder Start-/Ende-/Abbruchschritt
/// wird mit Plugin-ID ins Aufzeichnungsprotokoll geschrieben. Der manuelle Hold ist
/// cancellation-echt: Bei Abbruch endet die Probe kontrolliert ohne Ergebnis, schreibt den
/// Marker <c>certification-cancelled</c> und es folgt kein <c>certification-end</c>;
/// ein Abbruch wird weder positiv noch negativ zwischengespeichert.</summary>
public sealed class RecordingOrchestrationPluginCertificationService(
    string recordingFilePath,
    string? controlFilePath) : IOrchestrationPluginCertificationService
{
    private static readonly TimeSpan ManualHoldPollInterval = TimeSpan.FromMilliseconds(100);
    private readonly object _sync = new();

    private static readonly OrchestrationPluginOption CopilotOption = new(
        AppSettingService.DefaultOrchestrationPluginId,
        OrchestrationPluginDisplayNames.Copilot,
        CopilotOrchestrationPlugin.CertifiedVersion);

    private static readonly OrchestrationPluginOption DevinOption = new(
        "devin-acp",
        OrchestrationPluginDisplayNames.Devin,
        string.Empty);

    /// <inheritdoc/>
    public IReadOnlyList<OrchestrationPluginOption> GetCertifiedPlugins() => [CopilotOption, DevinOption];

    /// <inheritdoc/>
    public async Task<OrchestrationPluginCertificationResult> ValidateAsync(string? pluginId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pluginId)
            || (!string.Equals(pluginId, CopilotOption.PluginId, StringComparison.Ordinal)
                && !string.Equals(pluginId, DevinOption.PluginId, StringComparison.Ordinal)))
        {
            return new OrchestrationPluginCertificationResult(
                false,
                "Das ausgewählte Orchestrierungs-Plugin ist nicht zertifiziert. Zulässig sind ausschließlich die Katalogoptionen.",
                CheckId: "unknown-plugin");
        }

        var id = pluginId.Trim();
        Append($"certification-start plugin={id}");

        RecordingOrchestrationTestControl.CertificationControl control;
        try
        {
            control = controlFilePath is null
                ? new RecordingOrchestrationTestControl.CertificationControl()
                : RecordingOrchestrationTestControl.Load(controlFilePath).ForPlugin(id);
        }
        catch (InvalidOperationException ex)
        {
            // Fehlerhafte Steuerdateien sind Testsetup-Fehler: Sie werden im Aufzeichnungsprotokoll
            // sichtbar und führen fail-closed zu einer verständlichen Ablehnung statt zu einem
            // zufälligen Ergebnis.
            Append($"certification-control-error plugin={id}");
            Append($"certification-end plugin={id} result=failure checkId=control-file");
            return new OrchestrationPluginCertificationResult(false, ex.Message, CheckId: "control-file");
        }

        try
        {
            if (control.DelayMilliseconds > 0)
                await Task.Delay(control.DelayMilliseconds, ct).ConfigureAwait(false);

            if (control.ManualHold)
            {
                // Manuell gehaltene Probe: Die Steuerdatei wird zyklisch erneut gelesen, bis der
                // Test release schreibt. Cancellation gewinnt immer gegen das Warten.
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    var current = RecordingOrchestrationTestControl.Load(controlFilePath!).ForPlugin(id);
                    if (!current.ManualHold || current.Release)
                    {
                        control = current;
                        break;
                    }

                    await Task.Delay(ManualHoldPollInterval, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            Append($"certification-cancelled plugin={id}");
            throw;
        }

        var success = !string.Equals(control.Result, "failure", StringComparison.OrdinalIgnoreCase);
        if (success)
        {
            Append($"certification-end plugin={id} result=success");
            return new OrchestrationPluginCertificationResult(true, null);
        }

        var reason = string.IsNullOrWhiteSpace(control.Reason)
            ? "Die gesteuerte Testmodus-Zertifizierung ist fehlgeschlagen."
            : control.Reason;
        var checkIdSuffix = string.IsNullOrWhiteSpace(control.CheckId) ? string.Empty : $" checkId={control.CheckId}";
        Append($"certification-end plugin={id} result=failure{checkIdSuffix}");
        return new OrchestrationPluginCertificationResult(
            false,
            OrchestrationSecretRedactor.Redact(reason),
            CheckId: string.IsNullOrWhiteSpace(control.CheckId) ? null : control.CheckId);
    }

    private void Append(string text)
    {
        lock (_sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(recordingFilePath)!);
            File.AppendAllText(recordingFilePath, text + Environment.NewLine);
        }
    }
}
