using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Härtung der Orchestrierer-Skill-Brücke: Budgets werden fail-closed durchgesetzt,
/// nur eindeutig app-verwaltete Spiegel (Provenienzmarker) werden ausgetauscht oder entfernt,
/// die Zielstruktur ist auf den verwalteten Pfad festgelegt und die Kohärenz des Snapshots wird
/// nach dem Kopieren gegengeprüft.</summary>
public sealed class OrchestrationSkillBridgeTests
{
    private static string TargetFor(TemporaryTestDirectories directories, string name)
        => Path.Combine(directories.CreateDirectory(name), "skills", OrchestrationSkillBridge.CanonicalSkillName);

    private static string CreateSourceSkill(TemporaryTestDirectories directories, string content = "# Testskill")
    {
        var source = directories.CreateDirectory("source-skill-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(Path.Combine(source, "SKILL.md"), content);
        return source;
    }

    /// <summary>Der Basispfad: Quelle wird gespiegelt, trägt den Provenienzmarker und ein
    /// entfernter Quellbestand entfernt genau diesen verwalteten Spiegel wieder.</summary>
    [Fact]
    public void RefreshSkillMirror_MirrorsSourceWithMarker_AndRemovesManagedMirrorWhenSourceMissing()
    {
        using var directories = new TemporaryTestDirectories();
        var source = CreateSourceSkill(directories);
        var target = TargetFor(directories, "home");

        OrchestrationSkillBridge.RefreshSkillMirror(target, source);

        File.ReadAllText(Path.Combine(target, "SKILL.md")).Should().Contain("Testskill");
        File.Exists(Path.Combine(target, OrchestrationSkillBridge.MirrorMarkerFileName)).Should().BeTrue(
            "der Spiegel trägt die app-verwaltete Provenienzmarke");

        Directory.Delete(source, recursive: true);
        OrchestrationSkillBridge.RefreshSkillMirror(target, source);
        Directory.Exists(target).Should().BeFalse("ein entfernter Quellbestand entfernt den verwalteten Spiegel");
    }

    /// <summary>Ein fremder Bestand am Ziel ohne Provenienzmarker wird niemals gelöscht oder
    /// überschrieben — weder beim Austausch noch bei fehlender Quelle.</summary>
    [Fact]
    public void RefreshSkillMirror_NeverDeletesOrReplacesForeignUnmarkedContent()
    {
        using var directories = new TemporaryTestDirectories();
        var source = CreateSourceSkill(directories);
        var target = TargetFor(directories, "home");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "fremd.txt"), "fremder Inhalt");

        var act = () => OrchestrationSkillBridge.RefreshSkillMirror(target, source);
        act.Should().Throw<InvalidOperationException>().WithMessage("*Provenienzmarker*");
        File.ReadAllText(Path.Combine(target, "fremd.txt")).Should().Be("fremder Inhalt",
            "der fremde Bestand bleibt unangetastet");

        // Auch bei fehlender Quelle wird der unmarkierte Bestand nicht entfernt.
        Directory.Delete(source, recursive: true);
        var actMissing = () => OrchestrationSkillBridge.RefreshSkillMirror(target, source);
        actMissing.Should().Throw<InvalidOperationException>();
        File.Exists(Path.Combine(target, "fremd.txt")).Should().BeTrue("auch bei fehlender Quelle wird Fremdbestand nicht gelöscht");
    }

    /// <summary>Die Budgets greifen fail-closed: Zu viele Dateien, zu großer Gesamtbestand oder
    /// zu tiefe Verschachtelung werden verständlich abgelehnt statt ins isolierte Home kopiert.</summary>
    [Fact]
    public void RefreshSkillMirror_EnforcesFileCountBudget()
    {
        using var directories = new TemporaryTestDirectories();
        var source = CreateSourceSkill(directories);
        for (var index = 0; index < OrchestrationSkillBridge.MaximumFileCount; index++)
        {
            File.WriteAllText(Path.Combine(source, $"datei-{index:00}.md"), "x");
        }

        var target = TargetFor(directories, "home");
        var act = () => OrchestrationSkillBridge.RefreshSkillMirror(target, source);
        // SKILL.md + MaximumFileCount zusätzliche Dateien = Budget + 1
        act.Should().Throw<InvalidOperationException>().WithMessage("*Dateien*");
        Directory.Exists(target).Should().BeFalse("eine budgetverletzende Quelle wird nicht ins Ziel kopiert");
    }

    /// <summary>Die Zielstruktur ist fail-closed festgelegt: Ein Ziel außerhalb des verwalteten
    /// skills/softwareschmiede-scm-events-Pfads wird abgelehnt, damit die rekursive Austausch-
    /// und Löschprimitive niemals auf unbeabsichtigte Pfade wirken kann.</summary>
    [Fact]
    public void RefreshSkillMirror_RejectsNonManagedTargetShape()
    {
        using var directories = new TemporaryTestDirectories();
        var source = CreateSourceSkill(directories);
        var foreignTarget = Path.Combine(directories.CreateDirectory("home"), "ein-anderer-ordner");

        var act = () => OrchestrationSkillBridge.RefreshSkillMirror(foreignTarget, source);
        act.Should().Throw<InvalidOperationException>().WithMessage("*verwalteten Struktur*");
    }

    /// <summary>Der Austausch erhält den Altbestand bei Kopiermängeln: Eine während des Kopiervorgangs
    /// unlesbar werdende oder inkohärente Quelle darf den bisherigen Spiegel nicht zerstören.</summary>
    [Fact]
    public void RefreshSkillMirror_KeepsPreviousMirrorWhenSourceTurnsInvalid()
    {
        using var directories = new TemporaryTestDirectories();
        var source = CreateSourceSkill(directories, "# Version-1");
        var target = TargetFor(directories, "home");
        OrchestrationSkillBridge.RefreshSkillMirror(target, source);
        File.ReadAllText(Path.Combine(target, "SKILL.md")).Should().Contain("Version-1");

        // Quelle wird zur Reparse-/Budgetverletzung umgebaut: zu tiefe Verschachtelung.
        var deep = source;
        for (var level = 0; level < OrchestrationSkillBridge.MaximumDepth + 1; level++)
        {
            deep = Path.Combine(deep, "ebene");
        }

        Directory.CreateDirectory(deep);
        File.WriteAllText(Path.Combine(deep, "tief.md"), "zu tief");

        var act = () => OrchestrationSkillBridge.RefreshSkillMirror(target, source);
        act.Should().Throw<InvalidOperationException>().WithMessage("*Ebenen*");
        File.ReadAllText(Path.Combine(target, "SKILL.md")).Should().Contain("Version-1",
            "der bisherige gültige Spiegel bleibt bei einem Brückenfehler unverändert erhalten");
    }

    /// <summary>Die Zertifizierungen sind von der Skill-Brücke ausgenommen: Keine Zertifizierungs-
    /// oder Kompatibilitätsprobe darf den anwenderbezogenen Skill in ihr Probe-Home spiegeln —
    /// die Verdrahtung ist quelltextfest verdrahtet (bridgeSkill: false an jedem Zertifizierungs-
    /// Layoutaufruf) und hier gegen versehentliche Regressionen abgesichert.</summary>
    [Fact]
    public void Certifiers_DoNotBridgeUserSkillIntoProbeHomes()
    {
        var root = LocateRepositoryRoot();
        foreach (var relative in new[]
        {
            Path.Combine("src", "Softwareschmiede", "Infrastructure", "Orchestration", "CopilotOrchestrationCertifier.cs"),
            Path.Combine("src", "Softwareschmiede", "Infrastructure", "Orchestration", "DevinOrchestrationCertifier.cs"),
            Path.Combine("src", "Softwareschmiede", "Infrastructure", "Orchestration", "OrchestrationRealServerCertifier.cs"),
        })
        {
            var text = File.ReadAllText(Path.Combine(root, relative));
            var layoutCalls = text.Split('\n').Count(line => line.Contains("bridgeSkill: false", StringComparison.Ordinal));
            layoutCalls.Should().BeGreaterThanOrEqualTo(1,
                relative + " muss seine Layout-Erzeugungen ausdrücklich mit bridgeSkill: false von der Skill-Brücke ausnehmen");
            text.Should().NotContain("bridgeSkill: true", relative + " darf die Skill-Brücke nicht wieder aktivieren");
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
