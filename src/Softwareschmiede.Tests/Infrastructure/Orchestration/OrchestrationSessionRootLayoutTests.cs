using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Tests der plugin-spezifischen Sessionroot-Isolation mit den realen
/// Copilot-/Devin-Layout-Factories — genau dem Pfad, der beim Pluginwechsel sonst an
/// fremden nicht-leeren Projektroots scheiterte.</summary>
public sealed class OrchestrationSessionRootLayoutTests
{
    /// <summary>Copilot- und Devin-Layout koexistieren in getrennten plugin-eigenen
    /// Teilbäumen unterhalb desselben Projektcontainers und blockieren sich nicht gegenseitig.</summary>
    [Fact]
    public void PluginSessionRoots_AllowRealCopilotAndDevinLayoutsBelowSameProjectContainer()
    {
        using var directories = new TemporaryTestDirectories();
        var copilotSourceHome = directories.CreateDirectory("source-copilot");
        File.WriteAllText(Path.Combine(copilotSourceHome, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");
        var projectRoot = Path.Combine(directories.Root, "project-session");
        var copilotRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(projectRoot, "github-copilot-cli");
        var devinRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(projectRoot, "devin-acp");

        copilotRoot.Should().NotBe(devinRoot);
        copilotRoot.Should().StartWith(Path.GetFullPath(projectRoot));
        devinRoot.Should().StartWith(Path.GetFullPath(projectRoot));

        var copilotLayout = new CopilotOrchestrationLayoutFactory(copilotSourceHome).CreateOrRefresh(
            copilotRoot,
            "softwareschmiede",
            "http://127.0.0.1:43111/mcp",
            "SWS_TEST_TOKEN",
            "softwareschmiede-orchestrator",
            ["list_project_events"]);
        var devinLayout = new DevinOrchestrationLayoutFactory().CreateOrRefresh(
            devinRoot,
            "softwareschmiede",
            "http://127.0.0.1:43112/mcp",
            "SWS_TEST_TOKEN",
            ["list_project_events"]);

        File.Exists(copilotLayout.ConfigPath).Should().BeTrue();
        File.Exists(copilotLayout.McpConfigPath).Should().BeTrue();
        File.Exists(devinLayout.ConfigPath).Should().BeTrue();
        File.Exists(devinLayout.McpConfigPath).Should().BeTrue();
        Directory.EnumerateFileSystemEntries(projectRoot).Should().ContainSingle("der Projektcontainer bleibt nur gemeinsamer plugins-Container");
    }

    /// <summary>Die einmalige Legacy-Migration übernimmt den vollständigen flachen Copilot-Bestand
    /// in den plugin-eigenen Teilbaum; die reale Copilot-Factory kann ihn anschließend aktualisieren,
    /// ohne die migrierte Session-Historie zu verlieren.</summary>
    [Fact]
    public void LegacyCopilotMigration_MovesCompleteFlatLayoutIntoPluginRootAndPreservesSessionHistory()
    {
        using var directories = new TemporaryTestDirectories();
        var projectRoot = directories.CreateDirectory("project-session");
        var copilotHome = Directory.CreateDirectory(Path.Combine(projectRoot, "copilot-home"));
        File.WriteAllText(Path.Combine(copilotHome.FullName, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");
        var sessionStore = Directory.CreateDirectory(Path.Combine(copilotHome.FullName, "session-store"));
        File.WriteAllText(Path.Combine(sessionStore.FullName, "session-1.json"), """{"messages":["unverzichtbarer Verlauf"]}""");
        var cacheHome = Directory.CreateDirectory(Path.Combine(projectRoot, "copilot-cache"));
        File.WriteAllText(Path.Combine(cacheHome.FullName, "cache-entry"), "cache");
        var work = Directory.CreateDirectory(Path.Combine(projectRoot, "work"));
        File.WriteAllText(Path.Combine(work.FullName, "arbeit.txt"), "unverzichtbare Arbeitsdatei");
        File.WriteAllText(Path.Combine(projectRoot, "mcp-config.json"), """{"mcpServers":{}}""");
        var copilotRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(projectRoot, "github-copilot-cli");

        var result = OrchestrationLegacyCopilotSessionRootMigration.MigrateIfNeeded(projectRoot, copilotRoot);

        result.Status.Should().Be(OrchestrationLegacyCopilotMigrationStatus.Migrated);
        result.Warning.Should().BeNull();
        Directory.Exists(Path.Combine(projectRoot, "copilot-home")).Should().BeFalse("der flache Altbestand wurde nach erfolgreicher Kopie entfernt");
        Directory.Exists(Path.Combine(projectRoot, "copilot-cache")).Should().BeFalse();
        Directory.Exists(Path.Combine(projectRoot, "work")).Should().BeFalse();
        File.Exists(Path.Combine(projectRoot, "mcp-config.json")).Should().BeFalse();
        File.Exists(Path.Combine(copilotRoot, "copilot-home", "config.json")).Should().BeTrue();
        File.Exists(Path.Combine(copilotRoot, "copilot-home", "session-store", "session-1.json")).Should().BeTrue("die Session-Historie ist migriert");
        File.Exists(Path.Combine(copilotRoot, "work", "arbeit.txt")).Should().BeTrue("die Arbeitsdateien sind migriert");

        var sourceCopilotHome = directories.CreateDirectory("source-copilot");
        File.WriteAllText(Path.Combine(sourceCopilotHome, "config.json"), """{"lastLoggedInUser":{"host":"h","login":"u"},"loggedInUsers":[{"host":"h","login":"u"}]}""");
        var layout = new CopilotOrchestrationLayoutFactory(sourceCopilotHome).CreateOrRefresh(
            copilotRoot,
            "softwareschmiede",
            "http://127.0.0.1:43113/mcp",
            "SWS_TEST_TOKEN",
            "softwareschmiede-orchestrator",
            ["list_project_events"]);
        File.Exists(layout.ConfigPath).Should().BeTrue();
        File.Exists(Path.Combine(copilotRoot, "copilot-home", "session-store", "session-1.json")).Should().BeTrue("CreateOrRefresh aktualisiert das migrierte Layout, statt es zu verwerfen");
    }

    /// <summary>Ein bestehender nicht-leerer Copilot-Zielteilbaum ist führend. Die Migration
    /// mischt oder überschreibt niemals zwei Bestände; der flache Altbestand bleibt dann unverändert erkennbar liegen.</summary>
    [Fact]
    public void LegacyCopilotMigration_NeverOverwritesExistingNonEmptyPluginRoot()
    {
        using var directories = new TemporaryTestDirectories();
        var projectRoot = directories.CreateDirectory("project-session");
        var copilotHome = Directory.CreateDirectory(Path.Combine(projectRoot, "copilot-home"));
        File.WriteAllText(Path.Combine(copilotHome.FullName, "config.json"), "{}");
        File.WriteAllText(Path.Combine(copilotHome.FullName, "altverlauf.json"), "alt");
        var copilotRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(projectRoot, "github-copilot-cli");
        Directory.CreateDirectory(copilotRoot);
        File.WriteAllText(Path.Combine(copilotRoot, "bestehender-bestand"), "neu");

        var result = OrchestrationLegacyCopilotSessionRootMigration.MigrateIfNeeded(projectRoot, copilotRoot);

        result.Status.Should().Be(OrchestrationLegacyCopilotMigrationStatus.TargetAlreadyExists);
        result.Migrated.Should().BeFalse();
        File.ReadAllText(Path.Combine(copilotRoot, "bestehender-bestand")).Should().Be("neu");
        File.Exists(Path.Combine(copilotRoot, "copilot-home", "altverlauf.json")).Should().BeFalse("der Altbestand wurde nicht hineinkopiert");
        File.Exists(Path.Combine(projectRoot, "copilot-home", "altverlauf.json")).Should().BeTrue("der nicht migrierte Altbestand bleibt zur Diagnose erhalten");
    }

    /// <summary>Ein flacher Altbestand ohne Copilot-<c>config.json</c> ist kein eindeutig
    /// verwaltbares Legacy-Layout. Er wird fail-closed nicht übernommen; der kontrollierte
    /// Neuaufbau erfolgt mit Warnung statt mit stiller Datenmischung.</summary>
    [Fact]
    public void LegacyCopilotMigration_RejectsAmbiguousLayoutWithoutConfigAndLeavesItVisible()
    {
        using var directories = new TemporaryTestDirectories();
        var projectRoot = directories.CreateDirectory("project-session");
        var copilotHome = Directory.CreateDirectory(Path.Combine(projectRoot, "copilot-home"));
        File.WriteAllText(Path.Combine(copilotHome.FullName, "verwaist.json"), "unbekannter Bestand");
        var copilotRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(projectRoot, "github-copilot-cli");

        var result = OrchestrationLegacyCopilotSessionRootMigration.MigrateIfNeeded(projectRoot, copilotRoot);

        result.Status.Should().Be(OrchestrationLegacyCopilotMigrationStatus.RejectedAmbiguousLayout);
        result.Warning.Should().Contain("unvollständig");
        Directory.Exists(copilotRoot).Should().BeFalse("es entsteht kein teilweise migriertes Zielsessionroot");
        File.Exists(Path.Combine(projectRoot, "copilot-home", "verwaist.json")).Should().BeTrue("der mehrdeutige Altbestand bleibt sichtbar");
    }

    /// <summary>Ein Kopiabbruch erzeugt niemals ein halb migriertes Zielsessionroot: der
    /// Staging-Bestand wird aufgeräumt und der flache Altbestand bleibt unverändert liegen.</summary>
    [Fact]
    public void LegacyCopilotMigration_CopyFailureLeavesNoPartialTargetOrStaging()
    {
        using var directories = new TemporaryTestDirectories();
        var projectRoot = directories.CreateDirectory("project-session");
        var copilotHome = Directory.CreateDirectory(Path.Combine(projectRoot, "copilot-home"));
        File.WriteAllText(Path.Combine(copilotHome.FullName, "config.json"), "{}");
        var cacheHome = Directory.CreateDirectory(Path.Combine(projectRoot, "copilot-cache"));
        var lockedFile = Path.Combine(cacheHome.FullName, "gesperrt.bin");
        File.WriteAllText(lockedFile, "cache");
        var copilotRoot = OrchestrationSessionRootLayout.GetPluginSessionRoot(projectRoot, "github-copilot-cli");

        OrchestrationLegacyCopilotMigrationResult result;
        using (new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            result = OrchestrationLegacyCopilotSessionRootMigration.MigrateIfNeeded(projectRoot, copilotRoot);
        }

        result.Status.Should().Be(OrchestrationLegacyCopilotMigrationStatus.Failed);
        result.Warning.Should().Contain("kontrolliert neu aufgebaut");
        Directory.Exists(copilotRoot).Should().BeFalse();
        var pluginsDirectory = Path.GetDirectoryName(copilotRoot)!;
        Directory.Exists(pluginsDirectory).Should().BeTrue();
        Directory.EnumerateDirectories(pluginsDirectory, ".copilot-legacy-migration-*").Should().BeEmpty("Staging bleibt nach einem Kopiabbruch nicht zurück");
        File.Exists(Path.Combine(projectRoot, "copilot-home", "config.json")).Should().BeTrue();
        File.Exists(lockedFile).Should().BeTrue();
    }

    /// <summary>Eine nicht pfadsichere Plugin-ID darf niemals den gemeinsamen Container oder
    /// Traversalpfade erzeugen; sie wird bereits vor jeder Layout-Erzeugung fail-closed abgelehnt.</summary>
    [Theory]
    [InlineData("../devin-acp")]
    [InlineData("devin/acp")]
    [InlineData("devin\\acp")]
    [InlineData("")]
    public void GetPluginSessionRoot_RejectsUnsafePluginIds(string pluginId)
    {
        var act = () => OrchestrationSessionRootLayout.GetPluginSessionRoot(Path.Combine(Path.GetTempPath(), "sws-root"), pluginId);

        act.Should().Throw<InvalidOperationException>().WithMessage("*pfadsicher*");
    }

    private sealed class TemporaryTestDirectories : IDisposable
    {
        internal TemporaryTestDirectories()
        {
            Root = Path.Combine(Path.GetTempPath(), "sws-orchestration-root-layout-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal string CreateDirectory(string name)
        {
            var path = Path.Combine(Root, name);
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
