using FluentAssertions;
using Softwareschmiede.Infrastructure.Orchestration;

namespace Softwareschmiede.Tests.Infrastructure.Orchestration;

/// <summary>Fokussierte Unit-Tests der nativen Devin-Executable-Pfadauflösung: Shim-Verwurf,
/// Mehrdeutigkeits-fail-closed, bare konfigurierte Kommandonamen über PATH und die verbindliche
/// Auflösungspräzedenz (expliziter Parameter, Plugin-Einstellung, Prozessumgebung, PATH).</summary>
public sealed class DevinNativeExecutableResolverTests_PathResolution
{
    /// <summary>Prüft den jeweiligen fail-closed Vertrag dieser Devin-Orchestrierungsgrundlage.</summary>
    [Fact]
    public void DevinNativeResolver_RejectsShimAndAcceptsMzExecutable()
    {
        using var directories = new TemporaryTestDirectories();
        var shim = Path.Combine(directories.Root, "devin.cmd");
        File.WriteAllText(shim, "@echo off");
        new DevinNativeExecutableResolver().Invoking(x => x.Resolve(shim)).Should().Throw<InvalidOperationException>();

        var native = Path.Combine(directories.Root, "devin.exe");
        File.WriteAllBytes(native, [(byte)'M', (byte)'Z']);
        new DevinNativeExecutableResolver().Resolve(native).NativePath.Should().Be(native);
    }



    /// <summary>Mehrere unterschiedliche native PATH-Kandidaten sind keine sichere Auswahl und müssen fail-closed abgelehnt werden.</summary>
    [Fact]
    public void DevinNativeResolver_RejectsAmbiguousPathCandidates()
    {
        using var directories = new TemporaryTestDirectories();
        var first = directories.CreateDirectory("first");
        var second = directories.CreateDirectory("second");
        foreach (var directory in new[] { first, second })
            File.WriteAllBytes(Path.Combine(directory, "devin.exe"), [(byte)'M', (byte)'Z', 1, 2, 3]);
        var resolver = new DevinNativeExecutableResolver(key => key == "PATH" ? first + Path.PathSeparator + second : null);

        var act = () => resolver.Resolve();

        act.Should().Throw<InvalidOperationException>().WithMessage("*mehrere unterschiedliche native devin.exe*");
    }

    /// <summary>Blanker persistiert konfigurierter Kommandoname: ein Wert ohne Verzeichnisanteil
    /// (devin bzw. devin.exe) ist für das klassische Plugin funktionsfähig und muss über den PATH
    /// zur nativen devin.exe aufgelöst werden statt irreführend „nicht gefunden" zu melden.</summary>
    [Theory]
    [InlineData("devin")]
    [InlineData("devin.exe")]
    public void DevinNativeResolver_ResolvesBareConfiguredCommandNameViaPath(string bareCommandName)
    {
        using var directories = new TemporaryTestDirectories();
        var pathDirectory = directories.CreateDirectory("path-entry");
        var native = Path.Combine(pathDirectory, "devin.exe");
        File.WriteAllBytes(native, [(byte)'M', (byte)'Z']);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? pathDirectory : null,
            () => bareCommandName);

        resolver.Resolve().NativePath.Should().Be(native,
            "ein blanker konfigurierter Kommandoname muss über den PATH zur nativen devin.exe aufgelöst werden");
    }

    /// <summary>Blanker konfigurierter Kommandoname mit ausschließlich Shim-/nicht-nativen Treffern:
    /// weder ein klassisches devin.cmd-Shim noch eine als devin.exe benannte Nicht-MZ-Datei darf als
    /// native CLI akzeptiert werden — die Auflösung bleibt fail-closed und dokumentiert die Verwerfung.</summary>
    [Theory]
    [InlineData("devin")]
    [InlineData("devin.exe")]
    public void DevinNativeResolver_BareConfiguredCommandNameStillRejectsShim(string bareCommandName)
    {
        using var directories = new TemporaryTestDirectories();
        var pathDirectory = directories.CreateDirectory("path-entry");
        File.WriteAllText(Path.Combine(pathDirectory, "devin.cmd"), "@echo off");
        var nonNative = Path.Combine(pathDirectory, "devin.exe");
        File.WriteAllText(nonNative, "not a native executable");
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? pathDirectory : null,
            () => bareCommandName);

        var act = () => resolver.Resolve();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*keine eindeutige native devin.exe*",
                "Shim- und Nicht-MZ-Treffer dürfen für einen blanken konfigurierten Namen niemals als native CLI akzeptiert werden");
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*" + nonNative + "*",
                "die verworfene Nicht-MZ-devin.exe muss in der verständlichen Fehlermeldung dokumentiert werden");
    }

    /// <summary>Mehrdeutigkeit im Bare-Configured-Branch: zwei unterschiedliche PATH-Verzeichnisse
    /// mit je einer nativen devin.exe sind auch für einen blanken konfigurierten Kommandonamen
    /// keine sichere Auswahl und müssen fail-closed abgelehnt werden.</summary>
    [Theory]
    [InlineData("devin")]
    [InlineData("devin.exe")]
    public void DevinNativeResolver_BareConfiguredCommandNameRejectsAmbiguousNativePathCandidates(string bareCommandName)
    {
        using var directories = new TemporaryTestDirectories();
        var first = directories.CreateDirectory("first");
        var second = directories.CreateDirectory("second");
        foreach (var directory in new[] { first, second })
            File.WriteAllBytes(Path.Combine(directory, "devin.exe"), [(byte)'M', (byte)'Z', 1, 2, 3]);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? first + Path.PathSeparator + second : null,
            () => bareCommandName);

        var act = () => resolver.Resolve();

        act.Should().Throw<InvalidOperationException>().WithMessage("*mehrere unterschiedliche native devin.exe*");
    }

    /// <summary>Unveränderte Vorrangsemantik vollständig konfigurierter Pfade: ein konfigurierter
    /// vollständiger Pfad bleibt exakt maßgeblich; eine davon verschiedene native devin.exe im PATH
    /// erzeugt weder Mehrdeutigkeit noch eine unbeabsichtigte PATH-Ausweitung oder einen PATH-Fallback.</summary>
    [Fact]
    public void DevinNativeResolver_FullConfiguredPathKeepsPrecedenceWithoutPathBroadening()
    {
        using var directories = new TemporaryTestDirectories();
        var configuredDirectory = directories.CreateDirectory("configured");
        var configuredPath = Path.Combine(configuredDirectory, "devin.exe");
        File.WriteAllBytes(configuredPath, [(byte)'M', (byte)'Z']);
        var pathDirectory = directories.CreateDirectory("path-entry");
        File.WriteAllBytes(Path.Combine(pathDirectory, "devin.exe"), [(byte)'M', (byte)'Z', 9, 9]);
        var resolver = new DevinNativeExecutableResolver(
            key => key == "PATH" ? pathDirectory : null,
            () => configuredPath);

        resolver.Resolve().NativePath.Should().Be(configuredPath,
            "der vollständig konfigurierte Pfad behält seinen Vorrang ohne jede PATH-Ausweitung");
    }

    /// <summary>Die produktive Auflösungspräzedenz ist expliziter Parameter, stabiler Plugin-Einstellungsschlüssel, Prozessumgebung und erst danach PATH.</summary>
    [Fact]
    public void DevinNativeResolver_UsesConfiguredExecutablePathBeforeEnvironmentAndPath()
    {
        using var directories = new TemporaryTestDirectories();
        string CreateNative(string directory)
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "devin.exe");
            File.WriteAllBytes(path, [(byte)'M', (byte)'Z']);
            return path;
        }
        var explicitPath = CreateNative(Path.Combine(directories.Root, "explicit"));
        var configuredPath = CreateNative(Path.Combine(directories.Root, "configured"));
        var environmentPath = CreateNative(Path.Combine(directories.Root, "environment"));
        var pathPath = CreateNative(Path.Combine(directories.Root, "path-entry"));
        var resolver = new DevinNativeExecutableResolver(
            key => key switch
            {
                "SOFTWARESCHMIEDE_DEVIN_EXE" => environmentPath,
                "PATH" => Path.Combine(directories.Root, "path-entry"),
                _ => null,
            },
            () => configuredPath);

        resolver.Resolve(explicitPath).NativePath.Should().Be(explicitPath);
        resolver.Resolve().NativePath.Should().Be(configuredPath);
        new DevinNativeExecutableResolver(
            key => key == "SOFTWARESCHMIEDE_DEVIN_EXE" ? environmentPath : null,
            () => null).Resolve().NativePath.Should().Be(environmentPath);
        new DevinNativeExecutableResolver(
            key => key == "PATH" ? Path.Combine(directories.Root, "path-entry") : null,
            () => null).Resolve().NativePath.Should().Be(pathPath);
    }
}
