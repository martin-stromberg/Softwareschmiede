using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Softwareschmiede.Application.Services;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Usability- und Redaktionstests der Copilot-Versionsprobe: Anwender erhalten
/// handlungsorientierte deutsche Fehlergründe; stderr, Exit-Codes, Pfade und CLR-Ausnahmetypen
/// gehören ausschließlich redigiert ins Diagnoseprotokoll, nicht in die Gate-Oberfläche.</summary>
public sealed class OrchestrationPluginCertificationVersionProbeTests
{
    /// <summary>Die kontrollierte native Test-ACP-Executable belegt den unveränderten
    /// Positivpfad: eine dreiteilige Version wird weiterhin aus stdout erkannt.</summary>
    [Fact]
    public async Task ProbeVersionAsync_ValidVersionOutput_RemainsAccepted()
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "Softwareschmiede.AcpTestServer.exe");
        File.Exists(executable).Should().BeTrue("die Test-ACP-Executable liegt dem Testhost bei");

        var result = await OrchestrationPluginCertificationService.ProbeVersionAsync(
            executable,
            NullLogger.Instance,
            TestContext.Current.CancellationToken);

        result.Success.Should().BeTrue();
        result.Version.Should().Be("3000.11.0");
        result.Error.Should().BeNull();
    }

    /// <summary>Ein nicht-nuller Exit-Code mit stderr-Techniktext erzeugt keine rohe stderr-/Exit-Code-
    /// Anzeige, sondern einen verständlichen deutschen Grund. PowerShell ist auf dem Windows-Zielsystem
    /// vorhanden und scheitert mit <c>--version</c> deterministisch als ungültiger Ausdruck.</summary>
    [Fact]
    public async Task ProbeVersionAsync_NonZeroExitWithStderr_DoesNotLeakTechnicalOutput()
    {
        var result = await OrchestrationPluginCertificationService.ProbeVersionAsync(
            "powershell.exe",
            NullLogger.Instance,
            TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("Die Copilot-Installation hat die Versionsabfrage mit einem Fehler beendet.");
        result.Error.Should().NotContain("Exit-Code");
        result.Error.Should().NotContain("Unerwartetes Token");
        result.Error.Should().NotContain("ParserError");
        result.Error.Should().NotContain("--version");
    }

    /// <summary>Eine nicht startbare Datei wird ebenfalls nicht über CLR-Ausnahmetypen oder
    /// Dateipfade erklärt; der technische Befund bleibt Diagnoseprotokoll-intern.</summary>
    [Fact]
    public async Task ProbeVersionAsync_StartFailure_DoesNotLeakExceptionTypeOrPath()
    {
        var missingExecutable = Path.Combine(Path.GetTempPath(), "sws-copilot-versionprobe-missing-" + Guid.NewGuid().ToString("N") + ".exe");

        var result = await OrchestrationPluginCertificationService.ProbeVersionAsync(
            missingExecutable,
            NullLogger.Instance,
            TestContext.Current.CancellationToken);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("Die Copilot-Versionsabfrage konnte wegen eines technischen Fehlers nicht ausgeführt werden.");
        result.Error.Should().NotContain("Win32Exception");
        result.Error.Should().NotContain(missingExecutable);
        result.Error.Should().NotContain("Datei");
    }
}
