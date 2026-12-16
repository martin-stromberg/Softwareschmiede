using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Application.Services;

/// <summary>Wählbare Orchestrierungs-Plugin-Option aus dem zertifizierten v1-Katalog.</summary>
/// <param name="PluginId">Stabile Plugin-ID.</param>
/// <param name="DisplayName">Anwenderlesbarer Name.</param>
/// <param name="CertifiedVersion">Die erfolgreich zertifizierte Agentenversion.</param>
public sealed record OrchestrationPluginOption(string PluginId, string DisplayName, string CertifiedVersion)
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
public sealed record OrchestrationPluginCertificationResult(
    bool IsCertified,
    string? Reason,
    string? ExecutablePath = null,
    string? ObservedVersion = null,
    string? CheckId = null);

/// <summary>Prüfung der aktuellen Orchestrierungs-Plugin-Zertifizierung.</summary>
public interface IOrchestrationPluginCertificationService
{
    /// <summary>Liefert die in dieser Version grundsätzlich zertifizierten Plugin-Optionen.</summary>
    IReadOnlyList<OrchestrationPluginOption> GetCertifiedPlugins();

    /// <summary>Prüft fail-closed, ob die aktuell installierte Plugin-Version der erfolgreichen
    /// Zertifizierung aus Schritt 1 entspricht.</summary>
    Task<OrchestrationPluginCertificationResult> ValidateAsync(string? pluginId, CancellationToken ct = default);
}

/// <summary>Zertifizierungsprüfung der v1-Orchestrierungs-Plugins. Grundlage ist der erfolgreiche
/// Copilot-Zertifizierungsbericht aus Schritt 1 (Plugin <c>github-copilot-cli</c>, Agent
/// <c>Copilot</c>, Version <c>1.0.125</c>, alle Prüfungen erfolgreich). Die Prüfung ist bewusst
/// fail-closed: Unbekannte Plugin-IDs, npm-/cmd-Shims, nicht ausführbare native Dateien,
/// nicht bestimmbare oder abweichende Versionen sind nicht zulässig.</summary>
public sealed class OrchestrationPluginCertificationService(
    ILogger<OrchestrationPluginCertificationService> logger) : IOrchestrationPluginCertificationService
{
    private static readonly Regex VersionPattern = new(
        @"\b(?<version>\d+\.\d+\.\d+)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly TimeSpan VersionProbeTimeout = TimeSpan.FromSeconds(10);

    private static readonly OrchestrationPluginOption CopilotOption = new(
        AppSettingService.DefaultOrchestrationPluginId,
        "GitHub Copilot CLI",
        CopilotOrchestrationPlugin.CertifiedVersion);

    /// <inheritdoc/>
    public IReadOnlyList<OrchestrationPluginOption> GetCertifiedPlugins() => [CopilotOption];

    /// <inheritdoc/>
    public async Task<OrchestrationPluginCertificationResult> ValidateAsync(string? pluginId, CancellationToken ct = default)
    {
        if (!string.Equals(pluginId, CopilotOption.PluginId, StringComparison.Ordinal))
        {
            return CreateFailure("Das ausgewählte Orchestrierungs-Plugin ist nicht zertifiziert. In dieser Version ist ausschließlich die GitHub Copilot CLI zulässig.");
        }

        string executable;
        try
        {
            executable = new CopilotNativeExecutableResolver().Resolve().NativePath;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogInformation(ex, "Die native Copilot-Executable für die Orchestrierungs-Zertifizierung konnte nicht aufgelöst werden.");
            return CreateFailure("Die native copilot.exe wurde nicht gefunden oder ein Shim wurde erkannt. Die smarte Orchestrierung ist fail-closed nur mit der nativen zertifizierten Copilot-Installation zulässig.");
        }

        var probe = await ProbeVersionAsync(executable, ct).ConfigureAwait(false);
        if (!probe.Success)
        {
            return CreateFailure("Die Version der nativen copilot.exe konnte nicht eindeutig bestimmt werden: " + probe.Error, executable);
        }

        if (!string.Equals(probe.Version, CopilotOption.CertifiedVersion, StringComparison.Ordinal))
        {
            return CreateFailure($"Die installierte Copilot-Version {probe.Version ?? "unbekannt"} ist nicht zertifiziert. Zertifiziert ist ausschließlich Version {CopilotOption.CertifiedVersion}.", executable, probe.Version);
        }

        return new OrchestrationPluginCertificationResult(true, null, executable, probe.Version);
    }

    private static OrchestrationPluginCertificationResult CreateFailure(string? reason, string? executablePath = null, string? observedVersion = null)
        => new(false, OrchestrationSecretRedactor.Redact(reason), executablePath, observedVersion);

    private static async Task<(bool Success, string? Version, string? Error)> ProbeVersionAsync(string executable, CancellationToken ct)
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
                return (false, null, "Der Versionsprozess konnte nicht gestartet werden.");

            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            var waitTask = process.WaitForExitAsync(ct);
            var completed = await Task.WhenAny(waitTask, Task.Delay(VersionProbeTimeout, ct)).ConfigureAwait(false);
            if (completed != waitTask)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (Exception) { }
                return (false, null, "Die Versionsabfrage lief in ein Timeout.");
            }

            await waitTask.ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            if (process.ExitCode != 0)
                return (false, null, $"Exit-Code {process.ExitCode}: {stderr.Trim()}");

            var match = VersionPattern.Match(stdout);
            return match.Success
                ? (true, match.Groups["version"].Value, null)
                : (false, null, "Die Ausgabe enthält keine dreiteilige Versionsnummer.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception) { }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, null, ex.GetType().Name);
        }
    }
}
