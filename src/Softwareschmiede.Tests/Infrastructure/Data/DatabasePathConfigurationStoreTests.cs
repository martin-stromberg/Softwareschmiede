using FluentAssertions;
using Softwareschmiede.Domain.Enums;
using Softwareschmiede.Infrastructure.Data;
using Softwareschmiede.Tests.Helpers;

namespace Softwareschmiede.Tests.Infrastructure.Data;

/// <summary>Tests für <see cref="DatabasePathConfigurationStore"/>.</summary>
public sealed class DatabasePathConfigurationStoreTests : IDisposable
{
    private readonly string? _previousOverride = Environment.GetEnvironmentVariable(
        DatabasePathConfigurationStore.BootstrapConfigPathOverrideVariable);

    /// <inheritdoc/>
    public void Dispose()
    {
        Environment.SetEnvironmentVariable(
            DatabasePathConfigurationStore.BootstrapConfigPathOverrideVariable, _previousOverride);
    }

    /// <summary>Fehlende Datei führt zum konservativen Fallback (Modus Automatic, keine Kopie).</summary>
    [Fact]
    public void Load_ShouldReturnDefault_WhenFileMissing()
    {
        using var temp = new TempDirectory();
        var filePath = Path.Combine(temp.Path, "database-path-test.json");

        var result = DatabasePathConfigurationStore.Load(filePath);

        result.Mode.Should().Be(DatabasePathMode.Automatic);
        result.CustomPath.Should().BeNull();
        result.PendingCopy.Should().BeNull();
    }

    /// <summary>Kaputte JSON-Datei führt zum konservativen Fallback statt zum Absturz.</summary>
    [Fact]
    public void Load_ShouldReturnDefault_WhenFileBroken()
    {
        using var temp = new TempDirectory();
        var filePath = Path.Combine(temp.Path, "database-path-test.json");
        File.WriteAllText(filePath, "{ kaputtes json");

        var result = DatabasePathConfigurationStore.Load(filePath);

        result.Mode.Should().Be(DatabasePathMode.Automatic);
        result.PendingCopy.Should().BeNull();
    }

    /// <summary>Speichern und Lesen bilden Modus, Pfad und Kopiereintrag vollständig ab.</summary>
    [Fact]
    public void Save_ThenLoad_Roundtrips()
    {
        using var temp = new TempDirectory();
        var filePath = Path.Combine(temp.Path, "database-path-test.json");
        var configuration = new DatabasePathConfiguration
        {
            Mode = DatabasePathMode.Custom,
            CustomPath = @"C:\daten\meine.db",
            PendingCopy = new PendingDatabaseCopy
            {
                SourcePath = @"C:\alt\softwareschmiede.db",
                TargetPath = @"C:\daten\meine.db",
                TempCopyPath = @"C:\daten\meine.db.copying-3f2504e04f8941d39a0c8485e7b5d648",
                PreviousMode = DatabasePathMode.Automatic,
                PreviousCustomPath = null
            }
        };

        DatabasePathConfigurationStore.Save(configuration, filePath);
        var result = DatabasePathConfigurationStore.Load(filePath);

        result.Mode.Should().Be(DatabasePathMode.Custom);
        result.CustomPath.Should().Be(@"C:\daten\meine.db");
        result.PendingCopy.Should().NotBeNull();
        result.PendingCopy!.SourcePath.Should().Be(@"C:\alt\softwareschmiede.db");
        result.PendingCopy.TargetPath.Should().Be(@"C:\daten\meine.db");
        result.PendingCopy.TempCopyPath.Should().Be(@"C:\daten\meine.db.copying-3f2504e04f8941d39a0c8485e7b5d648");
        result.PendingCopy.PreviousMode.Should().Be(DatabasePathMode.Automatic);
    }

    /// <summary>Der Env-Override steuert den Ablageort und umgeht die Hash-Ableitung.</summary>
    [Fact]
    public void Load_ShouldRespectEnvironmentVariableOverride()
    {
        using var temp = new TempDirectory();
        var overridePath = Path.Combine(temp.Path, "eigene-konfiguration.json");
        Environment.SetEnvironmentVariable(
            DatabasePathConfigurationStore.BootstrapConfigPathOverrideVariable, overridePath);

        DatabasePathConfigurationStore.ResolveFilePath().Should().Be(overridePath);
    }

    /// <summary>Der Installationshash unterscheidet verschiedene Basisverzeichnisse und bleibt für
    /// dasselbe Verzeichnis stabil (Update-Stabilität).</summary>
    [Fact]
    public void ResolveFilePath_ShouldDifferPerInstallationDirectory()
    {
        var first = DatabasePathConfigurationStore.ResolveFilePathForBaseDirectory(@"C:\installationen\eins");
        var second = DatabasePathConfigurationStore.ResolveFilePathForBaseDirectory(@"C:\installationen\zwei");
        var firstAgain = DatabasePathConfigurationStore.ResolveFilePathForBaseDirectory(@"C:\installationen\eins\");

        first.Should().NotBe(second);
        firstAgain.Should().Be(first);
        Path.GetFileName(first).Should().StartWith("database-path-").And.EndWith(".json");
    }

    /// <summary>Atomare Speicherung: Nach erfolgreichem Save existiert keine .tmp-Schwesterdatei
    /// und die Datei enthält vollständige valide JSON.</summary>
    [Fact]
    public void Save_ShouldWriteAtomically_LeavingNoTmpFile()
    {
        using var temp = new TempDirectory();
        var filePath = Path.Combine(temp.Path, "database-path-test.json");

        DatabasePathConfigurationStore.Save(
            new DatabasePathConfiguration { Mode = DatabasePathMode.Custom, CustomPath = @"C:\x\y.db" },
            filePath);

        File.Exists(filePath + ".tmp").Should().BeFalse();
        var content = File.ReadAllText(filePath);
        var reloaded = DatabasePathConfigurationStore.Load(filePath);
        reloaded.Mode.Should().Be(DatabasePathMode.Custom);
        content.Should().Contain("\"mode\"");
    }

    /// <summary>Bei induziertem Schreibfehler (Verzeichnis-Seam an der .tmp-Datei) bleibt eine zuvor
    /// geschriebene valide Konfigurationsdatei exakt unverändert und der Fehler wird gemeldet.</summary>
    [Fact]
    public void Save_ShouldKeepPreviousFileIntact_WhenWriteFails()
    {
        using var temp = new TempDirectory();
        var filePath = Path.Combine(temp.Path, "database-path-test.json");
        DatabasePathConfigurationStore.Save(
            new DatabasePathConfiguration { Mode = DatabasePathMode.Custom, CustomPath = @"C:\x\y.db" },
            filePath);
        var previousContent = File.ReadAllBytes(filePath);

        // Deterministischer Seam: Ein Verzeichnis mit dem Namen der Temp-Datei lässt deren Anlage
        // zwingend fehlschlagen — die Zieldatei darf dabei niemals angerührt werden.
        Directory.CreateDirectory(filePath + ".tmp");
        try
        {
            var act = () => DatabasePathConfigurationStore.Save(new DatabasePathConfiguration(), filePath);

            act.Should().Throw<Exception>();
            File.ReadAllBytes(filePath).Should().Equal(previousContent);
        }
        finally
        {
            Directory.Delete(filePath + ".tmp");
        }
    }
}
