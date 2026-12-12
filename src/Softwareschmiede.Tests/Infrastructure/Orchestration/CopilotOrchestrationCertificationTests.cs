using System.Text.Json;
using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Zertifizierungstests der Copilot-Orchestrierung. Der reale Modell-/CLI-Lauf ist bewusst umgebungsgesteuert und gehört zur OS-interface-Lane.</summary>
public sealed class CopilotOrchestrationCertificationTests
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };

    /// <summary>Eine nicht unterstützte moderne MCP-Discover-Antwort des kontrollierten Servers muss die Zertifizierung vor einem Copilot-/Modellstart fail-closed abbrechen.</summary>
    [Fact]
    public async Task Certification_FailsClosed_WhenModernMcpVersionIsUnsupported()
    {
        var certifier = new CopilotOrchestrationCertifier(new CopilotOrchestrationCertificationOptions
        {
            SimulateUnsupportedDiscoverVersion = true,
        });

        var report = await certifier.CertifyAsync(TestContext.Current.CancellationToken);

        report.Succeeded.Should().BeFalse();
        report.FailedChecks.Should().Contain(check => check.Id == "mcp-modern-discover");
        report.Checks.Should().NotContain(check => check.Id == "initialize-version",
            "ein ungeeigneter kontrollierter MCP-Server darf gar nicht erst zu einem realen Agentenstart führen");
    }

    /// <summary>Realer Zertifizierungslauf gegen die installierte Copilot CLI 1.0.125. Er wird nur mit
    /// `SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION=1` ausgeführt, damit die reguläre Suite keinen Modellverbrauch erzeugt.</summary>
    [Fact]
    [Trait("Category", "OsInterface")]
    public async Task RealCopilotCli_OrchestrationCertification_Succeeds()
    {
        Assert.SkipUnless(string.Equals(Environment.GetEnvironmentVariable("SWS_RUN_REAL_COPILOT_ORCHESTRATION_CERTIFICATION"), "1", StringComparison.Ordinal),
            "Realer Copilot-Zertifizierungslauf ist wegen Modell-/CLI-Abhängigkeit explizit aktivierbar.");

        var certifier = new CopilotOrchestrationCertifier();
        var report = await certifier.CertifyAsync(TestContext.Current.CancellationToken);
        var reportJson = JsonSerializer.Serialize(report, ReportJsonOptions);
        var outputPath = Environment.GetEnvironmentVariable("SWS_COPILOT_ORCHESTRATION_CERTIFICATION_REPORT");
        if (!string.IsNullOrWhiteSpace(outputPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            await File.WriteAllTextAsync(outputPath, reportJson, TestContext.Current.CancellationToken);
        }

        report.AgentVersion.Should().Be(CopilotOrchestrationPlugin.CertifiedVersion);
        report.Succeeded.Should().BeTrue("fehlgeschlagene Prüfpunkte: " + string.Join(" | ",
            report.FailedChecks.Select(check => check.Id + ": " + check.Detail)));
    }
}
