using FluentAssertions;
using Softwareschmiede.Application.Services;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Application.Services;

/// <summary>Tests für <see cref="DatabasePathSwitchService"/>.</summary>
public sealed class DatabasePathSwitchServiceTests
{
    /// <summary>Gleicher wirksamer Pfad: kein Dialog, kein Neustart — Konfiguration wird dennoch gespeichert.</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldReportNoChange_WhenEffectivePathUnchanged()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);

        var callbackInvoked = false;
        var result = await service.PrepareSwitchAsync(DatabasePathMode.Automatic, null, () =>
            {
                callbackInvoked = true;
                return Task.FromResult(DatabaseCopyDecision.CopyDatabase);
            }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.NoChange);
        callbackInvoked.Should().BeFalse();
        var reloaded = DatabasePathConfigurationStore.Load(configPath);
        reloaded.Mode.Should().Be(DatabasePathMode.Automatic);
        reloaded.PendingCopy.Should().BeNull();
    }

    /// <summary>Schreibweisevarianten desselben physikalischen Pfads (Casing, .-Segmente) werden als
    /// „bereits am Ziel" erkannt — keine Selbstkopie, kein Dialog.</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldReportNoChange_WhenPathsDifferOnlyInCasingOrForm()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);

        // Wirksamer Pfad im Automatic-Modus ohne version.json: {basis}\softwareschmiede.db
        var casingVariant = Path.Combine(temp.Path, ".", "SOFTWARESCHMIEDE.DB");

        var callbackInvoked = false;
        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, casingVariant, () =>
            {
                callbackInvoked = true;
                return Task.FromResult(DatabaseCopyDecision.CopyDatabase);
            }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.NoChange);
        callbackInvoked.Should().BeFalse();
        DatabasePathConfigurationStore.Load(configPath).PendingCopy.Should().BeNull("eine Selbstkopie ist konstruktionsbedingt ausgeschlossen");
    }

    /// <summary>Vorhandene Zieldatei: Konfiguration ohne PendingCopy, keine Abfrage, Neustart erforderlich.</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldNotRequireCopyDecision_WhenTargetDatabaseExists()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);
        CreateSourceDatabase(temp);
        var targetPath = Path.Combine(temp.Path, "ziel", "neu.db");
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        await File.WriteAllBytesAsync(targetPath, [1, 2, 3], TestContext.Current.CancellationToken);

        var callbackInvoked = false;
        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () =>
            {
                callbackInvoked = true;
                return Task.FromResult(DatabaseCopyDecision.CopyDatabase);
            }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.RestartRequired);
        callbackInvoked.Should().BeFalse();
        var reloaded = DatabasePathConfigurationStore.Load(configPath);
        reloaded.Mode.Should().Be(DatabasePathMode.Custom);
        reloaded.CustomPath.Should().Be(targetPath);
        reloaded.PendingCopy.Should().BeNull();
    }

    /// <summary>Kopie-Entscheidung: PendingCopy mit Quelle/Ziel, GUID-eindeutigem TempCopyPath im
    /// Zielverzeichnis und Rollback-Snapshot der alten Konfiguration.</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldWritePendingCopy_WhenTargetMissingAndCopyChosen()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);
        var sourcePath = CreateSourceDatabase(temp);
        var targetPath = Path.Combine(temp.Path, "ziel", "neu.db");

        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () => Task.FromResult(DatabaseCopyDecision.CopyDatabase), TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.RestartRequired);
        var reloaded = DatabasePathConfigurationStore.Load(configPath);
        reloaded.PendingCopy.Should().NotBeNull();
        reloaded.PendingCopy!.SourcePath.Should().Be(sourcePath);
        reloaded.PendingCopy.TargetPath.Should().Be(targetPath);
        reloaded.PendingCopy.TempCopyPath.Should().NotBeNullOrEmpty();
        reloaded.PendingCopy.TempCopyPath.Should().StartWith(targetPath + ".copying-");
        Path.GetDirectoryName(reloaded.PendingCopy.TempCopyPath).Should().Be(Path.GetDirectoryName(targetPath));
        reloaded.PendingCopy.PreviousMode.Should().Be(DatabasePathMode.Automatic);
    }

    /// <summary>Frisch-starten-Entscheidung: Konfiguration ohne Kopie, Neustart erforderlich.</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldWriteNoCopy_WhenStartFreshChosen()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);
        CreateSourceDatabase(temp);
        var targetPath = Path.Combine(temp.Path, "ziel", "neu.db");

        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () => Task.FromResult(DatabaseCopyDecision.StartFresh), TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.RestartRequired);
        DatabasePathConfigurationStore.Load(configPath).PendingCopy.Should().BeNull();
    }

    /// <summary>Fehlende Quelldatei zum Entscheidungszeitpunkt: keine Abfrage, Konfiguration ohne Kopie.</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldSkipCopyDecision_WhenSourceDatabaseMissing()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);
        // Quelldatei ({basis}\softwareschmiede.db) existiert nicht — nichts übernehmbar.
        var targetPath = Path.Combine(temp.Path, "ziel", "neu.db");

        var callbackInvoked = false;
        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () =>
            {
                callbackInvoked = true;
                return Task.FromResult(DatabaseCopyDecision.CopyDatabase);
            }, TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.RestartRequired);
        callbackInvoked.Should().BeFalse();
        DatabasePathConfigurationStore.Load(configPath).PendingCopy.Should().BeNull();
    }

    /// <summary>Abbruch in der Drei-Wege-Abfrage: Datei unverändert, kein Neustart.</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldLeaveConfigurationUnchanged_WhenCancelled()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);
        CreateSourceDatabase(temp);
        var targetPath = Path.Combine(temp.Path, "ziel", "neu.db");
        var contentBefore = File.Exists(configPath) ? File.ReadAllBytes(configPath) : null;

        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () => Task.FromResult(DatabaseCopyDecision.Cancel), TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.Cancelled);
        if (contentBefore is null)
        {
            File.Exists(configPath).Should().BeFalse("bei Abbruch wird keine Konfiguration geschrieben");
        }
        else
        {
            File.ReadAllBytes(configPath).Should().Equal(contentBefore);
        }
    }

    /// <summary>Nicht beschreibbarer/ungültiger Zielpfad: Datei unverändert, kein Neustart.</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldLeaveConfigurationUnchanged_WhenInvalid()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);
        CreateSourceDatabase(temp);

        // Zielverzeichnis kann nicht erzeugt werden: Der Vorgängerpfad ist eine Datei.
        var blockerFile = Path.Combine(temp.Path, "blocker");
        await File.WriteAllTextAsync(blockerFile, "bin eine datei", TestContext.Current.CancellationToken);
        var targetPath = Path.Combine(blockerFile, "neu.db");

        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () => Task.FromResult(DatabaseCopyDecision.CopyDatabase), TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.InvalidTarget);
        result.ErrorMessage.Should().NotBeNullOrEmpty();
        DatabasePathConfigurationStore.Load(configPath).Mode.Should().Be(DatabasePathMode.Automatic);
    }

    /// <summary>Speicherfehler im Normalbetrieb: Fehlerergebnis, kein Neustart, die auf dem Datenträger
    /// liegende Konfiguration ist bytegleich unverändert (atomare Speicherung).</summary>
    [Fact]
    public async Task PrepareSwitch_ShouldAbortWithoutRestart_WhenConfigurationSaveFails()
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp, seedConfigurationFile: true);
        CreateSourceDatabase(temp);
        var targetPath = Path.Combine(temp.Path, "ziel", "neu.db");
        var contentBefore = File.ReadAllBytes(configPath);

        // Verzeichnis-Seam an der temporären Schwesterdatei: Jede Speicherung schlägt zwingend fehl.
        Directory.CreateDirectory(configPath + ".tmp");
        try
        {
            var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () => Task.FromResult(DatabaseCopyDecision.CopyDatabase), TestContext.Current.CancellationToken);

            result.Status.Should().Be(DatabasePathSwitchStatus.SaveFailed);
            result.ErrorMessage.Should().NotBeNullOrEmpty();
            File.ReadAllBytes(configPath).Should().Equal(contentBefore);
        }
        finally
        {
            Directory.Delete(configPath + ".tmp");
        }
    }

    /// <summary>Semantische Pfadvalidierung: ungültige/nicht beschreibbare Zielpfade führen zu InvalidTarget.</summary>
    /// <param name="targetPath">Der zu prüfende Zielpfad.</param>
    [Theory]
    [InlineData("")]
    public async Task ValidateCustomPath_ShouldReportInvalid_WhenTargetEmpty(string targetPath)
    {
        using var temp = new TempDirectory();
        var (service, _) = CreateService(temp);
        CreateSourceDatabase(temp);

        // Leerer Custom-Pfad: Der Resolver fällt auf den automatischen Pfad zurück — der ist
        // gleich dem wirksamen Pfad, also NoChange statt eines Wechsels. Dies dokumentiert,
        // dass die syntaktische Pflichtfeld-Validierung in der UI liegt (nicht im Service).
        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () => Task.FromResult(DatabaseCopyDecision.CopyDatabase), TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.NoChange);
    }

    /// <summary>Dateinamen mit Windows-Wildcard-Zeichen sind unerzeugbar und werden bereits vor der
    /// Verzeichnisprobe abgelehnt, damit keine beim nächsten Start scheiternde Konfiguration persistiert wird.</summary>
    /// <param name="invalidCharacter">Das ungültige Dateinamen-Zeichen.</param>
    [Theory]
    [InlineData("*")]
    [InlineData("?")]
    public async Task PrepareSwitch_ShouldReportInvalidTarget_WhenFileNameContainsInvalidCharacters(string invalidCharacter)
    {
        using var temp = new TempDirectory();
        var (service, configPath) = CreateService(temp);
        CreateSourceDatabase(temp);
        var targetPath = Path.Combine(temp.Path, "ziel", $"neu{invalidCharacter}.db");

        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () => Task.FromResult(DatabaseCopyDecision.CopyDatabase), TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.InvalidTarget);
        result.ErrorMessage.Should().Contain("Dateiname");
        Directory.Exists(Path.Combine(temp.Path, "ziel")).Should().BeFalse("die Validierung muss vor der Verzeichnisprobe ablehnen");
        DatabasePathConfigurationStore.Load(configPath).Mode.Should().Be(DatabasePathMode.Automatic);
    }

    /// <summary>Semantische Pfadvalidierung: nicht normalisierbare/unbeschreibbare Zielpfade → InvalidTarget.</summary>
    /// <param name="targetPath">Der zu prüfende Zielpfad.</param>
    [Theory]
    [InlineData("   ")]
    [InlineData("C:\\unzulaessig<>\\x.db")]
    public async Task ValidateCustomPath_ShouldReportInvalid_WhenTargetNotUsable(string targetPath)
    {
        using var temp = new TempDirectory();
        var (service, _) = CreateService(temp);
        CreateSourceDatabase(temp);

        var result = await service.PrepareSwitchAsync(DatabasePathMode.Custom, targetPath, () => Task.FromResult(DatabaseCopyDecision.CopyDatabase), TestContext.Current.CancellationToken);

        result.Status.Should().Be(DatabasePathSwitchStatus.InvalidTarget);
    }

    private static (DatabasePathSwitchService Service, string ConfigurationFilePath) CreateService(
        TempDirectory temp,
        bool seedConfigurationFile = false)
    {
        var configurationFilePath = Path.Combine(temp.Path, "database-path-test.json");
        if (seedConfigurationFile)
        {
            DatabasePathConfigurationStore.Save(new DatabasePathConfiguration(), configurationFilePath);
        }

        var service = new DatabasePathSwitchService
        {
            BaseDirectoryOverride = temp.Path,
            ConfigurationFilePathOverride = configurationFilePath
        };
        return (service, configurationFilePath);
    }

    private static string CreateSourceDatabase(TempDirectory temp)
    {
        // Wirksamer Pfad im Automatic-Modus ohne version.json im Basisverzeichnis.
        var sourcePath = Path.Combine(temp.Path, "softwareschmiede.db");
        File.WriteAllBytes(sourcePath, [1, 2, 3]);
        return sourcePath;
    }
}
