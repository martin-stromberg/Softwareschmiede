using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Entities;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Unit-Tests der geheimnisfreien kuratierten Ereignisdarstellung. Die Tests binden die
/// Allowlist-Auswahl, verständliche deutsche Fachbegriffe und den sicheren Umgang mit fehlenden
/// oder beschädigten Feldern, ohne je auf Rohpayloads zurückzufallen.</summary>
public sealed class ProjectOrchestrationEventTranscriptCuratorTests
{
    /// <summary>Ein vollständig normalisiertes Issue-Ereignis zeigt Art, Nummer, erlaubten Titel,
    /// Repository, Zeitpunkt und Auslöser verständlich an — aber niemals Body, Rohpayload oder
    /// darin enthaltene geheimnisartige Inhalte.</summary>
    [Fact]
    public void Curate_CompleteIssueEvent_UsesOnlyAllowlistedFields()
    {
        var secret = "ghp_secret-token-123456";
        var orchestrationEvent = CreateEvent($$"""
            {
              "EventKey":"evt-1",
              "Reference":{"Kind":"Issue","Number":42,"TitleOrName":"Raster defekt"},
              "Repository":{"FullName":"owner/repo"},
              "Sender":{"Login":"octocat"},
              "Body":"geheim {{secret}}",
              "RawPayload":"{\"token\":\"{{secret}}\"}"
            }
            """);
        orchestrationEvent.RawPayload = secret;

        var result = ProjectOrchestrationEventTranscriptCurator.Curate(orchestrationEvent);

        result.Should().Contain("Issue erstellt");
        result.Should().Contain("Issue #42");
        result.Should().Contain("Raster defekt");
        result.Should().Contain("owner/repo");
        result.Should().Contain("octocat");
        result.Should().Contain("02.01.2026 12:00:00 UTC");
        result.Should().NotContain(secret);
        result.Should().NotContain("RawPayload");
        result.Should().NotContain("Body");
    }

    /// <summary>Fehlende Felder erzeugen eine neutrale, weiterhin verständliche Zeile. Es wird weder
    /// Rohpayload noch ungeprüfter Fließtext ergänzt.</summary>
    [Fact]
    public void Curate_MissingFields_ReturnsNeutralSafeLine()
    {
        var orchestrationEvent = CreateEvent("{\"Body\":\"nicht anzeigen\",\"RawPayload\":\"nicht anzeigen\"}");

        var result = ProjectOrchestrationEventTranscriptCurator.Curate(orchestrationEvent);

        result.Should().Contain("Issue erstellt");
        result.Should().Contain("Repository-Ereignis");
        result.Should().NotContain("nicht anzeigen");
    }

    /// <summary>Beschädigtes JSON ist kein Grund für eine Payload-Ausgabe oder einen Fehler in der
    /// Verlaufsanzeige: Die Kuratierung fällt auf die ebenfalls geheimnisfreie Neutralform zurück.</summary>
    [Fact]
    public void Curate_MalformedPayload_DoesNotFallBackToRawContent()
    {
        var orchestrationEvent = CreateEvent("{kein-json secret-material");
        orchestrationEvent.Kind = string.Empty;
        orchestrationEvent.EventType = string.Empty;

        var result = ProjectOrchestrationEventTranscriptCurator.Curate(orchestrationEvent);

        result.Should().Contain("Orchestrierungsereignis");
        result.Should().NotContain("secret-material");
    }

    private static ProjectOrchestrationEvent CreateEvent(string normalizedPayload)
        => new()
        {
            ProjectId = Guid.NewGuid(),
            LocalSequence = 1,
            EventKey = "evt-1",
            EventType = "issues.opened",
            Kind = "issueOpened",
            NormalizedPayload = normalizedPayload,
            OccurredUtc = DateTimeOffset.Parse("2026-01-02T12:00:00Z"),
            IngestedUtc = DateTimeOffset.Parse("2026-01-02T12:00:01Z"),
        };
}
