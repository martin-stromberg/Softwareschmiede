using System.Diagnostics.CodeAnalysis;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Softwareschmiede.StatusServer.Security;

/// <summary>Geschützter SecretStorage des StatusServers. Werte werden mit AES-256-GCM
/// verschlüsselt in einer separaten SQLite-Datenbank außerhalb der regulären
/// StatusServer-Datenbank abgelegt. Der Master-Schlüssel ist produktiv zwingend über
/// die Konfiguration (<c>SecretStorage:MasterKey</c>) zu beziehen; die Erzeugung einer
/// lokalen Schlüsseldatei <c>master.key</c> neben dieser Secret-Datenbank ist nur noch
/// im Entwicklungsmodus zulässig. Klartextwerte werden niemals persistiert.</summary>
public sealed class ProtectedSecretStorage
{
    private const int KeySizeBytes = 32;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;
    private const string MasterKeyFileName = "master.key";
    private const string SecretsDatabaseFileName = "secrets.db";

    private readonly string _databasePath;
    private readonly byte[] _masterKey;
    private readonly SemaphoreSlim _initializationLock = new(1, 1);
    private bool _initialized;

    /// <summary>Erstellt den Speicher und initialisiert bzw. lädt den Master-Schlüssel.</summary>
    /// <param name="secretsDirectory">Das Verzeichnis für die verschlüsselte Secret-Datenbank
    /// (und im Entwicklungsmodus die Schlüsseldatei).</param>
    /// <param name="masterKeyBase64">Base64-kodierter 256-Bit-Master-Schlüssel aus der Konfiguration
    /// (<c>SecretStorage:MasterKey</c>). Produktiv zwingend erforderlich.</param>
    /// <param name="allowMasterKeyFileFallback">Nur im Entwicklungsmodus <see langword="true"/>:
    /// Ohne konfigurierten Schlüssel wird dann ein Schlüssel in <c>master.key</c> erzeugt bzw.
    /// von dort gelesen. In allen anderen Umgebungen scheitert der Konstruktor ohne
    /// konfigurierten Schlüssel sofort.</param>
    public ProtectedSecretStorage(
        string secretsDirectory,
        string? masterKeyBase64 = null,
        bool allowMasterKeyFileFallback = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretsDirectory);
        Directory.CreateDirectory(secretsDirectory);
        RestrictDirectoryToOwner(secretsDirectory);
        _databasePath = Path.Combine(secretsDirectory, SecretsDatabaseFileName);
        _masterKey = LoadOrCreateMasterKey(
            Path.Combine(secretsDirectory, MasterKeyFileName),
            masterKeyBase64,
            allowMasterKeyFileFallback);
    }

    /// <summary>Speichert mehrere Geheimnisse atomar in einer Transaktion.</summary>
    /// <param name="secrets">Die Schlüssel-Wert-Paare; Schlüssel sind speicherinterne logische Namen.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    public async Task SetSecretsAsync(
        IReadOnlyDictionary<string, string> secrets,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        if (secrets.Count == 0)
            return;

        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var (key, plaintext) in secrets)
        {
            ValidateKey(key);
            ArgumentNullException.ThrowIfNull(plaintext);
            var (nonce, ciphertext, tag) = EncryptSecret(plaintext);

            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = """
                INSERT INTO SecretEntries (Key, Nonce, CipherText, Tag, UpdatedUtc)
                VALUES ($key, $nonce, $cipherText, $tag, $updatedUtc)
                ON CONFLICT(Key) DO UPDATE SET
                    Nonce = excluded.Nonce,
                    CipherText = excluded.CipherText,
                    Tag = excluded.Tag,
                    UpdatedUtc = excluded.UpdatedUtc;
                """;
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$nonce", Convert.ToBase64String(nonce));
            command.Parameters.AddWithValue("$cipherText", Convert.ToBase64String(ciphertext));
            command.Parameters.AddWithValue("$tag", Convert.ToBase64String(tag));
            command.Parameters.AddWithValue("$updatedUtc", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Speichert ein einzelnes Geheimnis.</summary>
    /// <param name="key">Der logische Schlüssel.</param>
    /// <param name="plaintext">Der Klartext, der ausschließlich verschlüsselt persistiert wird.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    public Task SetSecretAsync(string key, string plaintext, CancellationToken cancellationToken = default)
        => SetSecretsAsync(new Dictionary<string, string> { [key] = plaintext }, cancellationToken);

    /// <summary>Liest ein Geheimnis entschlüsselt. Diese Operation ist ausschließlich
    /// für serverinterne Authentifizierungsvorgänge vorgesehen und wird keinem API-Endpunkt exponiert.</summary>
    /// <param name="key">Der logische Schlüssel.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der Klartext oder <see langword="null"/>, wenn kein Eintrag existiert.</returns>
    public async Task<string?> GetSecretAsync(string key, CancellationToken cancellationToken = default)
    {
        ValidateKey(key);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Nonce, CipherText, Tag FROM SecretEntries WHERE Key = $key;";
        command.Parameters.AddWithValue("$key", key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            return null;

        var nonce = Convert.FromBase64String(reader.GetString(0));
        var ciphertext = Convert.FromBase64String(reader.GetString(1));
        var tag = Convert.FromBase64String(reader.GetString(2));
        var plaintext = new byte[ciphertext.Length];
        using (var aes = new AesGcm(_masterKey, TagSizeBytes))
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
        return Encoding.UTF8.GetString(plaintext);
    }

    /// <summary>Prüft, ob ein Geheimnis vorhanden ist, ohne es zu entschlüsseln.</summary>
    /// <param name="key">Der logische Schlüssel.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn ein Eintrag existiert.</returns>
    public async Task<bool> HasSecretAsync(string key, CancellationToken cancellationToken = default)
    {
        ValidateKey(key);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM SecretEntries WHERE Key = $key);";
        command.Parameters.AddWithValue("$key", key);
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result) == 1;
    }

    /// <summary>Prüft, ob ein Geheimnis vorhanden ist und mit dem aktuellen Master-Schlüssel
    /// integritätsgesichert entschlüsselt werden kann, ohne den Klartext zurückzugeben.</summary>
    /// <param name="key">Der logische Schlüssel.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn ein vorhandener Eintrag erfolgreich authentifiziert werden kann.</returns>
    public async Task<bool> CanDecryptSecretAsync(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            return await GetSecretAsync(key, cancellationToken).ConfigureAwait(false) is not null;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Entfernt mehrere Geheimnisse in einer Transaktion.</summary>
    /// <param name="keys">Die logischen Schlüssel.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    public async Task DeleteSecretsAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var keyList = keys.ToArray();
        if (keyList.Length == 0)
            return;

        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await using var connection = CreateConnection();
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var key in keyList)
        {
            ValidateKey(key);
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText = "DELETE FROM SecretEntries WHERE Key = $key;";
            command.Parameters.AddWithValue("$key", key);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Der Pfad der verschlüsselten Secret-Datenbank (für Diagnose und Tests).</summary>
    public string DatabasePath => _databasePath;

    private (byte[] Nonce, byte[] CipherText, byte[] Tag) EncryptSecret(string plaintext)
    {
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSizeBytes];
        using var aes = new AesGcm(_masterKey, TagSizeBytes);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);
        return (nonce, ciphertext, tag);
    }

    private SqliteConnection CreateConnection()
        => new($"Data Source={_databasePath};Pooling=False");

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
            return;

        await _initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
                return;

            await using var connection = CreateConnection();
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS SecretEntries (
                    Key TEXT NOT NULL PRIMARY KEY,
                    Nonce TEXT NOT NULL,
                    CipherText TEXT NOT NULL,
                    Tag TEXT NOT NULL,
                    UpdatedUtc INTEGER NOT NULL
                );
                """;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _initializationLock.Release();
        }
    }

    private static byte[] LoadOrCreateMasterKey(
        string keyPath,
        string? masterKeyBase64,
        bool allowMasterKeyFileFallback)
    {
        if (!string.IsNullOrWhiteSpace(masterKeyBase64))
            return DecodeMasterKey(masterKeyBase64, "Konfiguration");

        if (!allowMasterKeyFileFallback)
        {
            throw new InvalidOperationException(
                "Der SecretStorage-Master-Schlüssel ist nicht konfiguriert. Außerhalb der " +
                "Development-Umgebung muss der Schlüssel zwingend über die Konfiguration " +
                "'SecretStorage:MasterKey' (bzw. die Umgebungsvariable 'SecretStorage__MasterKey') " +
                "als Base64-kodierter 32-Byte-Wert bereitgestellt werden. Der lokale " +
                "master.key-Fallback ist ausschließlich im Entwicklungsmodus zulässig.");
        }

        if (File.Exists(keyPath))
        {
            // Auch eine bereits vorhandene Schlüsseldatei wird bei jedem Start
            // wieder besitzerexklusiv gemacht; die Verzeichnisrechte allein sind
            // dafür auf Unix nicht ausreichend.
            RestrictMasterKeyFileToOwner(keyPath);
            return DecodeMasterKey(File.ReadAllText(keyPath).Trim(), keyPath);
        }

        var key = RandomNumberGenerator.GetBytes(KeySizeBytes);
        try
        {
            WriteNewMasterKeyFile(keyPath, Convert.ToBase64String(key));
        }
        catch (IOException) when (File.Exists(keyPath))
        {
            // Zwei gleichzeitig gestartete Serverprozesse dürfen sich nicht
            // gegenseitig den Schlüssel überschreiben. Der Verlierer verwendet
            // die inzwischen atomar erzeugte Datei des Gewinners.
            RestrictMasterKeyFileToOwner(keyPath);
            return DecodeMasterKey(File.ReadAllText(keyPath).Trim(), keyPath);
        }

        return key;
    }

    private static byte[] DecodeMasterKey(string encoded, string source)
    {
        byte[] key;
        try
        {
            key = Convert.FromBase64String(encoded);
        }
        catch (FormatException ex)
        {
            throw new InvalidOperationException(
                $"Der SecretStorage-Master-Schlüssel aus {source} ist kein gültiges Base64.", ex);
        }

        if (key.Length != KeySizeBytes)
        {
            throw new InvalidOperationException(
                $"Der SecretStorage-Master-Schlüssel aus {source} muss 32 Bytes (256 Bit) umfassen.");
        }

        return key;
    }

    [SuppressMessage(
        "Interoperability",
        "CA1416:Validate platform compatibility",
        Justification = "UnixCreateMode wird nur auf Nicht-Windows-Systemen gesetzt; Windows-ACLs werden anschließend separat besitzerexklusiv gesetzt.")]
    private static void WriteNewMasterKeyFile(string keyPath, string encodedKey)
    {
        var bytes = Encoding.ASCII.GetBytes(encodedKey);
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        using (var stream = new FileStream(keyPath, options))
            stream.Write(bytes);
        RestrictMasterKeyFileToOwner(keyPath);
    }

    private static void RestrictMasterKeyFileToOwner(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            RestrictWindowsFileToCurrentUser(path);
            return;
        }

        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    private static void RestrictDirectoryToOwner(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            RestrictWindowsDirectoryToCurrentUser(path);
            return;
        }

        File.SetUnixFileMode(path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    [SuppressMessage(
        "Interoperability",
        "CA1416:Validate platform compatibility",
        Justification = "Die Methode wird ausschließlich hinter einer OperatingSystem.IsWindows()-Prüfung aufgerufen.")]
    private static void RestrictWindowsDirectoryToCurrentUser(string path)
    {
        var identity = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Die Windows-Identität des Serverkontos konnte nicht ermittelt werden.");
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.ResetAccessRule(new FileSystemAccessRule(
            identity,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        new DirectoryInfo(path).SetAccessControl(security);
    }

    [SuppressMessage(
        "Interoperability",
        "CA1416:Validate platform compatibility",
        Justification = "Die Methode wird ausschließlich hinter einer OperatingSystem.IsWindows()-Prüfung aufgerufen.")]
    private static void RestrictWindowsFileToCurrentUser(string path)
    {
        var identity = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Die Windows-Identität des Serverkontos konnte nicht ermittelt werden.");
        var security = new FileSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.ResetAccessRule(new FileSystemAccessRule(
            identity,
            FileSystemRights.FullControl,
            AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(security);
    }

    private static void ValidateKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (key.Length > 300)
            throw new ArgumentException("Der Secret-Schlüssel darf höchstens 300 Zeichen lang sein.", nameof(key));
    }
}
