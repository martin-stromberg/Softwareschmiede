using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace Softwareschmiede.StatusServer.Tests;

/// <summary><see cref="WebApplicationFactory{TEntryPoint}"/> für den Status-Server mit
/// isolierter SQLite-Datenbank je Factory-Instanz (Temp-Pfad, wird beim Dispose aufgeräumt).</summary>
public class StatusWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _ownedDirectory =
        Path.Combine(Path.GetTempPath(), $"statusserver-tests-{Guid.NewGuid():N}");

    /// <summary>Erstellt eine Factory mit eigener, isolierter Datenbank-Datei.</summary>
    public StatusWebApplicationFactory()
    {
    }

    /// <summary>Optionaler, fester SQLite-Pfad (für Neustart-Persistenz-Tests, die
    /// denselben Pfad mit zwei Factory-Instanzen nutzen — Aufräumen obliegt dann
    /// dem Test, die Factory löscht nur ihr eigenes Temp-Verzeichnis).</summary>
    public string? DatabasePathOverride { get; init; }

    /// <summary>Optionaler, fester SecretStorage-Pfad (für Neustart-Persistenz-Tests,
    /// die denselben Pfad mit zwei Factory-Instanzen nutzen).</summary>
    public string? SecretsDirectoryOverride { get; init; }

    /// <summary>Das dedizierte Admin-Maschinentoken für den MCP-Update-Trigger
    /// (<c>McpAdmin:Token</c>). Standard: ein festes Testtoken — Tests der
    /// fail-closed-Deaktivierung setzen es vor der ersten Verwendung auf
    /// <see langword="null"/>.</summary>
    public string? McpAdminToken { get; set; } = "test-admin-maschinentoken-0123456789abcdef";

    /// <summary>Der SQLite-Pfad, den diese Factory-Instanz dem Server per
    /// <c>Data:DatabasePath</c> vorgibt.</summary>
    public string DatabasePath
        => DatabasePathOverride ?? Path.Combine(_ownedDirectory, "statusserver.db");

    /// <summary>Das SecretStorage-Verzeichnis, das diese Factory-Instanz dem Server vorgibt.</summary>
    public string SecretsDirectory
        => SecretsDirectoryOverride ?? Path.Combine(_ownedDirectory, "secrets");

    /// <inheritdoc/>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environments.Production);
        builder.UseSetting("Data:DatabasePath", DatabasePath);
        builder.UseSetting("Data:SecretsDirectory", SecretsDirectory);

        // Produktiv-Pflichtkonfiguration: Die Factory läuft bewusst in der
        // Production-Umgebung, also muss der Master-Schlüssel wie produktiv über
        // die Konfiguration kommen (der master.key-Entwicklungsfallback ist hier
        // nicht erlaubt). Fester Testschlüssel, keine produktive Verwendung.
        builder.UseSetting("SecretStorage:MasterKey", "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");

        // Update-Subsystem (msTools.Updater) in Tests hermetisch halten: keine echten
        // GitHub-Checks durch die Bibliotheks-Hintergrunddienste und kein Workspace
        // im produktiven Anwendungspfad.
        builder.UseSetting("Update:Enabled", "false");
        builder.UseSetting("Update:HostedServicesEnabled", "false");
        builder.UseSetting("Update:WorkingDirectory", Path.Combine(_ownedDirectory, "updates"));

        // Periodischer GitHub-Installationsabgleich: in Tests hermetisch halten —
        // der Hintergrunddienst würde sonst echte GitHub-API-Aufrufe versuchen.
        builder.UseSetting("GitHubInstallationSync:Enabled", "false");

        // Repository-Statistik-Hintergrunddienste in Tests hermetisch halten: der
        // Sync-Worker und der Katalog-Backfill würden sonst echte GitHub-Aufrufe versuchen.
        builder.UseSetting("RepositoryStatistics:SyncWorkerEnabled", "false");
        builder.UseSetting("RepositoryStatistics:CatalogHostedServiceEnabled", "false");

        // Dediziertes Admin-Maschinentoken des MCP-Update-Triggers: In den Tests
        // standardmäßig konfiguriert (festes Testtoken); Tests der fail-closed-
        // Deaktivierung setzen die Factory-Eigenschaft vorher auf null.
        if (McpAdminToken is not null)
            builder.UseSetting("McpAdmin:Token", McpAdminToken);
    }

    /// <inheritdoc/>
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        // Gepoolte SQLite-Verbindungen physisch schließen, damit das Temp-Verzeichnis lösbar ist.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            // Auch bei gesetztem DatabasePathOverride aufräumen: Die Override-DB
            // liegt dann zwar außerhalb und obliegt dem Test, das eigene
            // Temp-Verzeichnis (Update-Workspace unter Update:WorkingDirectory)
            // gehört weiterhin der Factory.
            Directory.Delete(_ownedDirectory, recursive: true);
        }
        catch (IOException)
        {
            // SQLite-Handles können kurz nach dem Dispose noch offen sein — Temp-Rest
            // ist unkritisch und wird vom OS aufgeräumt.
        }
    }
}
