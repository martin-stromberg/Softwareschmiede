using System.Reflection;
using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Infrastructure.Orchestration.Mcp;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Architekturtests der verbindlichen Nicht-Ziele der smarten Orchestrierung:
/// kein Session-zu-Session-Kanal, kein Werkzeug-/Hostpfad für fremde SessionIds und keine
/// anwendungseigene Langzeitkomprimierung des Orchestrierungskontexts. Diese Tests ergänzen
/// die Laufzeittests bewusst um eine Negative-Architekturprobe, damit spätere gut gemeinte
/// Erweiterungen die Produktgrenze nicht unbemerkt aufweichen.</summary>
public sealed class OrchestrationNonGoalArchitectureTests
{
    /// <summary>Der gesamte MCP-Werkzeugvertrag enthält außer dem kontrollierten
    /// <c>send_prompt</c> keinen Sitzungskommunikations- oder Fremdsitzungszugriff: kein
    /// Session-Parameter, kein Session-Listing, kein Laden, Weiterleiten oder Übernehmen
    /// fremder Sessions.</summary>
    [Fact]
    public void McpToolContract_HasNoSessionToSessionOrForeignSessionSurface()
    {
        var toolNames = McpToolContract.Tools.Select(x => x.Name).ToArray();
        toolNames.Should().Contain("send_prompt", "dies ist der einzige zulässige kontrollierte kommunikative Fernwirkungsweg");
        toolNames.Should().NotContain(x => x.Contains("session", StringComparison.OrdinalIgnoreCase),
            "der Werkzeugvertrag darf keine Session-zu-Session- oder Session-Verwaltungsfähigkeit besitzen");
        foreach (var tool in McpToolContract.Tools)
        {
            tool.Parameters.Should().NotContain(x => x.Name.Contains("session", StringComparison.OrdinalIgnoreCase),
                $"das Werkzeug '{tool.Name}' darf keine frei wählbare oder fremde SessionId akzeptieren");
        }
    }

    /// <summary>Die öffentliche Host-/Manager-Oberfläche kennt keinen Pfad zum Laden,
    /// Anhängen oder Adressieren einer extern übergebenen Session. Der einzige Ladevorgang
    /// bleibt intern an die am eigenen Projekt persistierte SessionId gebunden.</summary>
    [Fact]
    public void HostAndManagerPublicSurface_AcceptNoForeignSessionIdOrLoadCommand()
    {
        foreach (var type in new[] { typeof(ProjectOrchestrationSessionHost), typeof(ProjectOrchestrationSessionManager) })
        {
            var publicMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            publicMethods.Should().NotContain(
                x => x.Name.Contains("load", StringComparison.OrdinalIgnoreCase)
                     || x.Name.Contains("attach", StringComparison.OrdinalIgnoreCase)
                     || x.Name.Contains("join", StringComparison.OrdinalIgnoreCase)
                     || x.Name.Contains("forward", StringComparison.OrdinalIgnoreCase),
                $"{type.Name} darf keinen öffentlichen Lade-/Anhängepfad für fremde Sessions anbieten");
            publicMethods.SelectMany(x => x.GetParameters()).Should().NotContain(
                x => x.Name != null && x.Name.Contains("sessionId", StringComparison.OrdinalIgnoreCase),
                $"{type.Name} darf keine extern wählbare SessionId entgegennehmen");
            type.GetConstructors().SelectMany(x => x.GetParameters()).Should().NotContain(
                x => x.Name != null && x.Name.Contains("sessionId", StringComparison.OrdinalIgnoreCase),
                $"{type.Name} darf nicht mit einer fremden SessionId konstruiert werden");
        }
    }

    /// <summary>Im Orchestrierungspfad existiert keine anwendungseigene Langzeitkomprimierung.
    /// Kontextverwaltung fortgesetzter Sessions bleibt ausschließlich der jeweiligen Anbieter-CLI
    /// überlassen; die App speichert lediglich durable Verarbeitungs-/Anzeigedaten.</summary>
    [Fact]
    public void OrchestrationProductionCode_ContainsNoApplicationOwnedLongTermCompression()
    {
        var root = LocateRepositoryRoot();
        var directories = new[]
        {
            Path.Combine(root, "src", "Softwareschmiede", "Application", "Services"),
            Path.Combine(root, "src", "Softwareschmiede", "Infrastructure", "Orchestration"),
            Path.Combine(root, "plugins", "Softwareschmiede.Plugin.GitHubCopilot"),
        };
        var forbiddenTerms = new[]
        {
            "compress", "compression", "compact", "compaction", "summarize", "summarization",
            "zusammenfass", "komprim",
        };
        var orchestrationFiles = directories
            .Where(Directory.Exists)
            .SelectMany(x => Directory.GetFiles(x, "*Orchestration*.cs", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Path.Combine(root, "src", "Softwareschmiede", "Infrastructure", "Orchestration"), "*.cs", SearchOption.AllDirectories))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        orchestrationFiles.Should().NotBeEmpty();

        foreach (var file in orchestrationFiles)
        {
            var text = File.ReadAllText(file);
            foreach (var term in forbiddenTerms)
            {
                text.IndexOf(term, StringComparison.OrdinalIgnoreCase).Should().BeNegative(
                    $"{Path.GetFileName(file)} darf keine anwendungseigene Kontextkomprimierung implementieren");
            }
        }
    }

    private static string LocateRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Softwareschmiede.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Der Repository-Stamm mit Softwareschmiede.slnx wurde nicht gefunden.");
    }
}
