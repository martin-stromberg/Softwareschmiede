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

    /// <summary>Der smarte Orchestrierungspfad liest die klassischen Prompt-Anhänge nicht:
    /// weder die Auflösungsklasse noch einer der fünf `scm.prompt.append.*`-Schlüssel darf in den
    /// produktiven Orchestrierungsdateien auftauchen. Die klassische Auswertung bleibt dem
    /// klassischen `ScmEventOrchestrator` vorbehalten.</summary>
    [Fact]
    public void SmartOrchestrationProductionCode_DoesNotReadClassicPromptAppendices()
    {
        var root = LocateRepositoryRoot();
        var files = Directory.GetFiles(Path.Combine(root, "src", "Softwareschmiede", "Application", "Services"), "*Orchestration*.cs", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(root, "src", "Softwareschmiede", "Infrastructure", "Orchestration"), "*.cs", SearchOption.AllDirectories))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        files.Should().NotBeEmpty();

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            text.Should().NotContain("ScmPromptAppend", Path.GetFileName(file) + " gehört zum smarten Pfad und darf klassische Anhänge nicht auswerten");
            text.Should().NotContain("scm.prompt.append.", Path.GetFileName(file) + " gehört zum smarten Pfad und darf klassische Anhangsschlüssel nicht lesen");
        }
    }

    /// <summary>Die deklarierte Orchestrierer-Skill-Brücke ist bewusst auf die beiden isolierten
    /// Orchestrierer-Layouts begrenzt. Worker-/Aufgaben-Plugins und allgemeine Anwendungsdienste
    /// kennen weder die Brücke noch den kanonischen Skillnamen; es entsteht keine implizite
    /// Worker-Skill-Brücke.</summary>
    [Fact]
    public void OrchestrationSkillBridge_IsNotWiredIntoWorkersOrGeneralApplicationServices()
    {
        var root = LocateRepositoryRoot();
        var applicationFiles = Directory.GetFiles(Path.Combine(root, "src", "Softwareschmiede", "Application"), "*.cs", SearchOption.AllDirectories);
        var pluginFiles = Directory.GetFiles(Path.Combine(root, "plugins"), "*.cs", SearchOption.AllDirectories)
            .Where(x => !x.Contains(Path.Combine("bin", ""), StringComparison.OrdinalIgnoreCase)
                        && !x.Contains(Path.Combine("obj", ""), StringComparison.OrdinalIgnoreCase))
            .ToArray();

        foreach (var file in applicationFiles.Concat(pluginFiles))
        {
            var text = File.ReadAllText(file);
            text.Should().NotContain("OrchestrationSkillBridge", Path.GetFileName(file) + " darf die Orchestrierer-Skill-Brücke nicht außerhalb der beiden Orchestrierer-Layout-Factories verwenden");
            text.Should().NotContain("softwareschmiede-scm-events", Path.GetFileName(file) + " darf den Orchestrierer-Skill nicht in Worker- oder allgemeine Ausführungspfade einbauen");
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
