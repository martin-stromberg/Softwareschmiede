using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Unit-Tests der Resolver-Härtung gegen flüchtige session-interne Kandidaten
/// (Issue #604, AK-2): Die automatische PATH-Suche verwirft Kopien innerhalb der
/// Orchestrierungs-Session-Isolation; echte Mehrdeutigkeit bleibt fail-closed; explizite
/// Konfiguration bleibt strikt ungefiltert.</summary>
public sealed class DevinNativeExecutableResolverTests_SessionInternalFiltering
{
    private static string CreateNative(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "devin.exe");
        File.WriteAllBytes(path, [(byte)'M', (byte)'Z', 1, 2, 3]);
        return path;
    }

    /// <summary>AK-2 Hauptrichtung — exakt die produktive Verschmutzungslage: PATH enthält die
    /// reale native Installation und zusätzlich eine native Kopie innerhalb eines
    /// orchestration-sessions-Verzeichnisses. Die Auflösung muss die reale Executable liefern
    /// statt fail-closed in der Mehrdeutigkeits-Endlosschleife zu verharren.</summary>
    [Fact]
    public void Resolve_IgnoresSessionInternalCopyAndResolvesProductiveNative()
    {
        using var directories = new TemporaryTestDirectories();
        var productiveDir = directories.CreateDirectory("productive");
        var productive = CreateNative(productiveDir);
        var sessionDir = directories.CreateDirectory(Path.Combine("Softwareschmiede", "orchestration-sessions", "9811a494", "plugins", "devin-acp", "home", "bin"));
        var sessionCopy = CreateNative(sessionDir);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? productiveDir + Path.PathSeparator + sessionDir : null);

        var resolution = resolver.Resolve();

        resolution.NativePath.Should().Be(productive,
            "die session-interne Kopie ist kein legitimer host-seitiger Installationskandidat");
        resolution.SessionInternalCandidates.Should().ContainSingle()
            .Which.Should().Be(sessionCopy,
                "die verworfene Isolationskopie bleibt für die Diagnose nachweisbar");
    }

    /// <summary>AK-2 Gegenrichtung: Zwei unterschiedliche echte Installationen außerhalb jeder
    /// Isolation bleiben weiterhin fail-closed — die Filterung darf die Eindeutigkeitsgarantie
    /// echter Mehrdeutigkeit niemals aufweichen.</summary>
    [Fact]
    public void Resolve_StillFailsClosedForTwoGenuineInstallations()
    {
        using var directories = new TemporaryTestDirectories();
        var first = directories.CreateDirectory("first");
        var second = directories.CreateDirectory("second");
        CreateNative(first);
        CreateNative(second);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? first + Path.PathSeparator + second : null);

        var act = () => resolver.Resolve();

        act.Should().Throw<InvalidOperationException>().WithMessage("*mehrere unterschiedliche native devin.exe*");
    }

    /// <summary>Die Mehrdeutigkeits-Fehlermeldung trägt die handlungsleitende Abhilfe (explizite
    /// Konfiguration) statt nur einer Kandidatenliste — Erwartung aus der Issue-Defektbeschreibung.</summary>
    [Fact]
    public void Resolve_AmbiguityErrorNamesExplicitConfigurationRemediation()
    {
        using var directories = new TemporaryTestDirectories();
        var first = directories.CreateDirectory("first");
        var second = directories.CreateDirectory("second");
        CreateNative(first);
        CreateNative(second);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? first + Path.PathSeparator + second : null);

        var act = () => resolver.Resolve();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*" + DevinOrchestrationSettingKeys.ConfiguredExecutablePathSettingKey + "*",
                "die Abhilfe muss den verbindlichen Einstellungsschlüssel der expliziten Konfiguration nennen");
    }

    /// <summary>Ausschließlich session-interne Treffer: Es bleibt kein legitimer Kandidat —
    /// die Auflösung bleibt fail-closed „nicht gefunden" statt die Isolationskopie zu wählen.</summary>
    [Fact]
    public void Resolve_OnlySessionInternalCandidatesStaysFailClosed()
    {
        using var directories = new TemporaryTestDirectories();
        var sessionDir = directories.CreateDirectory(Path.Combine("orchestration-sessions", "abc", "bin"));
        CreateNative(sessionDir);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? sessionDir : null);

        var act = () => resolver.Resolve();

        act.Should().Throw<InvalidOperationException>().WithMessage("*keine eindeutige native devin.exe*",
            "eine reine Isolationskopie darf niemals als host-seitige Installation dienen");
        act.Should().Throw<InvalidOperationException>().WithMessage("*orchestration-sessions*",
            "der verworfene Isolationskandidat und die Verschmutzungs-Abhilfe müssen im Befund benannt sein");
    }

    /// <summary>Explizite Striktheit: Ein explizit konfigurierter vollständiger Pfad wird niemals
    /// durch die automatische Filterung verworfen — er bleibt exakt maßgeblich, selbst wenn er
    /// zufällig unterhalb eines orchestration-sessions-Verzeichnisses läge. Die semantische
    /// Trennung von automatischer Suche und verbindlicher Konfiguration ist Issue-Anforderung.</summary>
    [Fact]
    public void Resolve_ExplicitlyConfiguredPathIsNeverFiltered()
    {
        using var directories = new TemporaryTestDirectories();
        var sessionDir = directories.CreateDirectory(Path.Combine("orchestration-sessions", "deliberate", "bin"));
        var configured = CreateNative(sessionDir);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? null : null,
            () => configured);

        resolver.Resolve().NativePath.Should().Be(configured,
            "die explizite Konfiguration ist verbindlich und unterliegt keiner automatischen Filterung");
    }

    /// <summary>Blanks konfigurierter Kommandoname mit Verschmutzungslage: Auch die PATH-Suche
    /// eines blanken Namens verwirft die Isolationskopie und löst zur produktiven Executable auf.</summary>
    [Fact]
    public void Resolve_BareConfiguredCommandNameAlsoIgnoresSessionInternalCopy()
    {
        using var directories = new TemporaryTestDirectories();
        var productiveDir = directories.CreateDirectory("productive");
        var productive = CreateNative(productiveDir);
        var sessionDir = directories.CreateDirectory(Path.Combine("orchestration-sessions", "9811a494", "bin"));
        CreateNative(sessionDir);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? productiveDir + Path.PathSeparator + sessionDir : null,
            () => "devin");

        resolver.Resolve().NativePath.Should().Be(productive,
            "ein blanker konfigurierter Name muss dieselbe Isolationskopien-Filterung erfahren wie die ungesteuerte PATH-Suche");
    }

    /// <summary>Nur ähnlich klingende Verzeichnisse (orchestration-sessions-backup) sind keine
    /// Isolationskopien: Liegt dort eine native devin.exe, bleibt sie ein echter Kandidat und
    /// erzeugt mit einer zweiten echten Installation weiterhin fail-closed-Mehrdeutigkeit.</summary>
    [Fact]
    public void Resolve_LookAlikeDirectoryIsNotTreatedAsSessionInternal()
    {
        using var directories = new TemporaryTestDirectories();
        var productiveDir = directories.CreateDirectory("productive");
        CreateNative(productiveDir);
        var lookAlike = directories.CreateDirectory(Path.Combine("orchestration-sessions-backup", "bin"));
        CreateNative(lookAlike);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? productiveDir + Path.PathSeparator + lookAlike : null);

        var act = () => resolver.Resolve();

        act.Should().Throw<InvalidOperationException>().WithMessage("*mehrere unterschiedliche native devin.exe*",
            "nur das exakte Isolationssegment darf gefiltert werden — look-alike-Verzeichnisse bleiben echte Kandidaten");
    }
}
