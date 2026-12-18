using System.Diagnostics.CodeAnalysis;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using FluentAssertions;
using Softwareschmiede.StatusServer.Security;
using Softwareschmiede.StatusServer.Tests.TestSupport;

namespace Softwareschmiede.StatusServer.Tests.Security;

/// <summary>Tests für den verschlüsselten, separaten <see cref="ProtectedSecretStorage"/>.</summary>
public sealed class ProtectedSecretStorageTests
{
    /// <summary>Ein Geheimnis kann gespeichert, aktualisiert, serverintern gelesen und wieder entfernt werden.</summary>
    [Fact]
    public async Task SetGetUpdateDelete_Roundtrip()
    {
        var directory = CreateTempDirectory();
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var sut = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);

            (await sut.HasSecretAsync("key", ct)).Should().BeFalse();
            (await sut.GetSecretAsync("key", ct)).Should().BeNull();

            await sut.SetSecretAsync("key", "erster Wert", ct);
            (await sut.HasSecretAsync("key", ct)).Should().BeTrue();
            (await sut.GetSecretAsync("key", ct)).Should().Be("erster Wert");

            await sut.SetSecretAsync("key", "zweiter Wert", ct);
            (await sut.GetSecretAsync("key", ct)).Should().Be("zweiter Wert");

            await sut.DeleteSecretsAsync(["key"], ct);
            (await sut.HasSecretAsync("key", ct)).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Der Klartext taucht weder in der Secret-SQLite-Datei noch in der Schlüsseldatei auf;
    /// persistiert werden nur AES-GCM-Nonce, Ciphertext und Authentication-Tag.</summary>
    [Fact]
    public async Task SetSecret_DoesNotPersistPlaintext()
    {
        var directory = CreateTempDirectory();
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var sut = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);
            const string secret = "webhook-secret-9f27a4bc-sehr-geheim";
            await sut.SetSecretAsync("github-app/test/webhook-secret", secret, ct);

            File.Exists(sut.DatabasePath).Should().BeTrue();
            var databaseBytes = await File.ReadAllBytesAsync(sut.DatabasePath, ct);
            databaseBytes.Should().NotBeEmpty();
            BinaryTestHelpers.ContainsUtf8(databaseBytes, secret).Should().BeFalse();
            BinaryTestHelpers.ContainsUtf8(await File.ReadAllBytesAsync(Path.Combine(directory, "master.key"), ct), secret).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Ein falscher Master-Schlüssel kann vorhandene Ciphertexte nicht entschlüsseln.</summary>
    [Fact]
    public async Task GetSecret_WithWrongMasterKey_FailsAuthentication()
    {
        var directory = CreateTempDirectory();
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var key1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var key2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var first = new ProtectedSecretStorage(directory, key1);
            await first.SetSecretAsync("key", "geheim", ct);

            var wrongKeyInstance = new ProtectedSecretStorage(directory, key2);
            (await wrongKeyInstance.CanDecryptSecretAsync("key", ct)).Should().BeFalse();
            var act = () => wrongKeyInstance.GetSecretAsync("key", ct);
            await act.Should().ThrowAsync<CryptographicException>();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Eine zweite Speicherinstanz verwendet dieselbe master.key-Datei und kann
    /// zuvor verschlüsselte Geheimnisse nach einem Server-Neustart weiter lesen.</summary>
    [Fact]
    public async Task Constructor_ReusesExistingMasterKeyAcrossInstances()
    {
        var directory = CreateTempDirectory();
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var first = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);
            await first.SetSecretAsync("key", "neustart-beständig", ct);

            var second = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);

            (await second.GetSecretAsync("key", ct)).Should().Be("neustart-beständig");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Das SecretStorage-Verzeichnis und eine erzeugte Schlüsseldatei werden
    /// plattformabhängig auf das aktuelle Serverkonto beschränkt.</summary>
    [Fact]
    public void Constructor_RestrictsSecretDirectoryAndMasterKeyToCurrentUser()
    {
        var directory = CreateTempDirectory();
        try
        {
            _ = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);
            if (OperatingSystem.IsWindows())
                AssertWindowsOwnerRestrictions(directory);
            else
            {
                File.GetUnixFileMode(directory).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                File.GetUnixFileMode(Path.Combine(directory, "master.key")).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Ohne konfigurierten Schlüssel und ohne Entwicklungsfallback (Produktivbetrieb)
    /// scheitert die Erstellung sofort mit einer verständlichen Fehlermeldung; es wird
    /// keine master.key-Datei erzeugt.</summary>
    [Fact]
    public void Constructor_WithoutConfiguredKeyAndWithoutFallback_FailsFast()
    {
        var directory = CreateTempDirectory();
        try
        {
            var act = () => new ProtectedSecretStorage(directory);
            act.Should().Throw<InvalidOperationException>()
                .WithMessage("*SecretStorage:MasterKey*");
            File.Exists(Path.Combine(directory, "master.key")).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Ein vorhandener master.key hilft im Produktivbetrieb nicht: Ohne
    /// konfigurierten Schlüssel und ohne Entwicklungsfallback wird auch eine
    /// bereits vorhandene Schlüsseldatei nicht verwendet.</summary>
    [Fact]
    public void Constructor_WithExistingMasterKeyFileButWithoutFallback_FailsFast()
    {
        var directory = CreateTempDirectory();
        try
        {
            // Entwicklungsinstanz erzeugt zunächst eine gültige Schlüsseldatei.
            _ = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);
            File.Exists(Path.Combine(directory, "master.key")).Should().BeTrue();

            var act = () => new ProtectedSecretStorage(directory);
            act.Should().Throw<InvalidOperationException>()
                .WithMessage("*Development*");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Im Entwicklungsmodus (Fallback erlaubt) wird ohne konfigurierten Schlüssel
    /// weiterhin eine besitzergeschützte master.key-Datei erzeugt und wiederverwendet.</summary>
    [Fact]
    public async Task Constructor_WithFallback_CreatesAndReusesMasterKeyFile()
    {
        var directory = CreateTempDirectory();
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var first = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);
            await first.SetSecretAsync("key", "entwicklungs-modus", ct);
            File.Exists(Path.Combine(directory, "master.key")).Should().BeTrue();

            var second = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);
            (await second.GetSecretAsync("key", ct)).Should().Be("entwicklungs-modus");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Der konfigurierte Schlüssel funktioniert im Produktivbetrieb ohne
    /// Fallback vollständig; es wird keine master.key-Datei angelegt.</summary>
    [Fact]
    public async Task Roundtrip_WithConfiguredKey_WorksWithoutFallbackAndWithoutKeyFile()
    {
        var directory = CreateTempDirectory();
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            var sut = new ProtectedSecretStorage(directory, key);
            await sut.SetSecretAsync("key", "produktiv-wert", ct);
            (await sut.GetSecretAsync("key", ct)).Should().Be("produktiv-wert");
            File.Exists(Path.Combine(directory, "master.key")).Should().BeFalse();

            // Neustart-Simulation: gleiche Konfiguration, neue Instanz.
            var restarted = new ProtectedSecretStorage(directory, key);
            (await restarted.GetSecretAsync("key", ct)).Should().Be("produktiv-wert");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Konfigurierter Schlüssel und Fallback-Datei sind formatgleich: Ein mit
    /// konfiguriertem Schlüssel verschlüsseltes Geheimnis ist über eine master.key-Datei
    /// mit demselben Base64-Wert im Entwicklungsmodus weiter lesbar (und umgekehrt).</summary>
    [Fact]
    public async Task ConfiguredKeyAndKeyFileFallback_AreInterchangeable()
    {
        var directory = CreateTempDirectory();
        try
        {
            var ct = TestContext.Current.CancellationToken;
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

            var configured = new ProtectedSecretStorage(directory, key);
            await configured.SetSecretAsync("key", "formatkompatibel", ct);
            File.Exists(Path.Combine(directory, "master.key")).Should().BeFalse();

            await File.WriteAllTextAsync(Path.Combine(directory, "master.key"), key, ct);
            var fallback = new ProtectedSecretStorage(directory, allowMasterKeyFileFallback: true);
            (await fallback.GetSecretAsync("key", ct)).Should().Be("formatkompatibel");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [SuppressMessage(
        "Interoperability",
        "CA1416:Validate platform compatibility",
        Justification = "Die Methode wird ausschließlich hinter einer OperatingSystem.IsWindows()-Prüfung aufgerufen.")]
    private static void AssertWindowsOwnerRestrictions(string directory)
    {
        var expectedOwner = WindowsIdentity.GetCurrent().User!.Value;
        var directoryRules = new DirectoryInfo(directory).GetAccessControl()
            .GetAccessRules(true, false, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();
        directoryRules.Should().ContainSingle(rule =>
            rule.IdentityReference.Value == expectedOwner
            && rule.AccessControlType == AccessControlType.Allow
            && rule.FileSystemRights.HasFlag(FileSystemRights.FullControl));

        var fileSecurity = new FileInfo(Path.Combine(directory, "master.key")).GetAccessControl();
        fileSecurity.AreAccessRulesProtected.Should().BeTrue();
        var fileRules = fileSecurity
            .GetAccessRules(true, false, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();
        fileRules.Should().ContainSingle(rule =>
            rule.IdentityReference.Value == expectedOwner
            && rule.AccessControlType == AccessControlType.Allow
            && rule.FileSystemRights.HasFlag(FileSystemRights.FullControl));
    }

    private static string CreateTempDirectory()
        => Path.Combine(Path.GetTempPath(), $"secret-storage-tests-{Guid.NewGuid():N}");

}
