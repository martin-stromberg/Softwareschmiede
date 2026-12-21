using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusContracts;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Scm;

/// <summary>Verwaltet den Backfill-Horizont der Fanout-Nachrüstung: die Erstregistrierungs-
/// Watermarks der Consumer-Arten (<see cref="ScmConsumerKindWatermark"/>) und den
/// einmalig gesetzten Bereitstellungszeitpunkt des nachrüstungsfähigen Serverstands
/// (<c>ServerSettings</c>-Schlüssel <see cref="DeploymentWatermarkKey"/>).
/// Der effektive Horizont einer Consumer-Art ist das spätere der beiden Zeitpunkte —
/// Ereignisse davor werden niemals nachgerüstet (verbindliche Nutzerentscheidung
/// „nur Ereignisse ab Bereitstellung"; historische Ereignisse werden nicht orchestriert).</summary>
public sealed class ScmConsumerKindWatermarkService
{
    /// <summary>ServerSettings-Schlüssel des Bereitstellungs-Watermarks des
    /// nachrüstungsfähigen Serverstands (ISO-8601 round-trip, UTC).</summary>
    public const string DeploymentWatermarkKey = "ScmBackfillCapableSinceUtc";

    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Service.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public ScmConsumerKindWatermarkService(StatusServerDbContext db, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _timeProvider = timeProvider;
    }

    /// <summary>Setzt den Bereitstellungs-Watermark einmalig beim ersten Start des
    /// nachrüstungsfähigen Serverstands. Ein vorhandener Wert wird niemals
    /// überschrieben — der Zeitpunkt der Erstbereitstellung bleibt stabil.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    public async Task EnsureDeploymentWatermarkAsync(CancellationToken cancellationToken = default)
    {
        var value = _timeProvider.GetUtcNow().ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        // INSERT OR IGNORE statt Lesen-plus-Einfügen: Die SQLite-Anweisung ist atomar —
        // gleichzeitige Erstinitialisierung (Mehrfach-Scope beim Start) erzeugt keine
        // Schlüsselverletzung, der erste Schreiber gewinnt und der Wert bleibt der
        // idempotent selbe Startzeitpunkt. Reale Schema-/Integritätsfehler werden
        // bewusst nicht verschluckt: Sie werfen weiterhin und werden sichtbar, statt
        // die Nachrüstung unbemerkt fail-closed zu deaktivieren.
        await _db.Database.ExecuteSqlAsync($"""
            INSERT OR IGNORE INTO "ServerSettings" ("Key", "Value")
            VALUES ({ScmConsumerKindWatermarkService.DeploymentWatermarkKey}, {value})
            """, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Liefert den Bereitstellungs-Watermark; <see langword="null"/>, wenn er
    /// noch nie gesetzt wurde (Altinstallation vor dem ersten Start des neuen Stands —
    /// der Initializer setzt ihn beim Start, daher ist <see langword="null"/> nur ein
    /// theoretischer Zwischenzustand).</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der Bereitstellungszeitpunkt oder <see langword="null"/>.</returns>
    public async Task<DateTimeOffset?> GetDeploymentWatermarkAsync(CancellationToken cancellationToken = default)
    {
        var value = await _db.ServerSettings.AsNoTracking()
            .Where(s => s.Key == DeploymentWatermarkKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return DateTimeOffset.TryParse(
            value,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;
    }

    /// <summary>Registriert den Generationsbeginn einer Consumer-Art, wenn mit dem
    /// gerade angelegten/umgehängten Token die erste aktive Generation der Art beginnt
    /// (kein weiteres aktives Token dieser Art vorhanden). Beginnt eine neue Generation,
    /// wird die Watermark auf den jetzigen Zeitpunkt fortgeschrieben — Ereignisse der
    /// tokenlosen Zwischenzeit sind nicht nachrüstungswürdig, weil die Art in dieser
    /// Zeit nicht aktiviert war. Besteht die Generation fort (weitere aktive Tokens),
    /// bleibt die ursprüngliche Erstregistrierung stabil.
    /// Der Aufrufer muss diese Methode VOR dem Speichern der Token-Änderung aufrufen —
    /// die Zählung aktiver Tokens der Art darf die Änderung nicht einschließen.
    /// Die Watermark-Fortschreibung selbst ist ein atomarer SQL-Upsert (sofort wirksam):
    /// Sie kann nicht an der gleichzeitigen Erst-Tokenanlage zweier Scopes zerbrechen
    /// (kein HTTP 500 durch Wasserzeichen-Schlüsselkonflikt). Bleibt nach dem Upsert
    /// das Token-Speichern erfolglos, steht die Watermark minimal zu früh — die nächste
    /// erfolgreiche Erst-Anlage ohne aktive Vorgänger zieht sie auf deren Zeitpunkt nach
    /// (selbstheilend), sodass kein nachrüstungswürdiges Ereignis verloren geht.</summary>
    /// <param name="consumerKind">Die betroffene Consumer-Art.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    public async Task EnsureGenerationAsync(
        ScmWorkOrderConsumerKind consumerKind,
        CancellationToken cancellationToken = default)
    {
        var kindKey = consumerKind.ToString();
        var now = _timeProvider.GetUtcNow();

        // Maßgeblich ist der persistierte Stand: Bei der Neuanlage ist das Token noch
        // nicht in der Datenbank; bei der Umhängung trägt es dort noch die bisherige
        // Art. In beiden Fällen zählt die Abfrage daher ausschließlich die VOR dieser
        // Änderung aktiven Tokens der Zielart — ist keines vorhanden, beginnt mit
        // dieser Änderung eine neue Generation und die Watermark wird (neu) gesetzt.
        var preexistingActive = await _db.RelayTokens.AsNoTracking()
            .CountAsync(t => t.ConsumerKind == consumerKind && t.RevokedUtc == null, cancellationToken)
            .ConfigureAwait(false);
        if (preexistingActive > 0)
            return;

        // Atomarer Upsert statt ORM-Entität im selben SaveChanges: Zwei gleichzeitige
        // Erst-Tokenanlagen derselben Art würden sonst beide dieselbe Watermark-PK
        // einfügen — das zweite SaveChanges (das zugleich den Token enthält) schlüge
        // mit einer ungefangenen DbUpdateException als HTTP 500 fehl. Der SQLite-Upsert
        // ist atomar und erzeugt keine Schlüsselverletzung; im Gleichzeitigkeitsfall
        // gewinnt der letzte Schreiber mit fachlich demselben „jetzt"-Zeitpunkt.
        // Die Zeitspalten liegen im Unix-ms-Speicherformat des Kontexts.
        var nowMs = now.ToUnixTimeMilliseconds();
        await _db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ScmConsumerKindWatermarks" ("ConsumerKind", "FirstRegisteredUtc", "UpdatedUtc")
            VALUES ({kindKey}, {nowMs}, {nowMs})
            ON CONFLICT("ConsumerKind") DO UPDATE
            SET "FirstRegisteredUtc" = {nowMs}, "UpdatedUtc" = {nowMs}
            """, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Ermittelt den effektiven Backfill-Horizont einer Consumer-Art:
    /// das spätere Datum aus Bereitstellungs-Watermark und Erstregistrierung der
    /// aktuellen Generation. Fehlt die Watermark-Zeile (vor der Migration angelegte
    /// Bestands-Tokens), gilt allein der Bereitstellungs-Watermark; fehlt auch dieser,
    /// ist keine Nachrüstung möglich (<see langword="null"/>).</summary>
    /// <param name="consumerKind">Die Consumer-Art.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Der effektive Horizont oder <see langword="null"/>.</returns>
    public async Task<DateTimeOffset?> GetEffectiveWatermarkAsync(
        ScmWorkOrderConsumerKind consumerKind,
        CancellationToken cancellationToken = default)
    {
        var deploymentUtc = await GetDeploymentWatermarkAsync(cancellationToken).ConfigureAwait(false);
        if (deploymentUtc is null)
            return null;

        var firstRegistered = await _db.ScmConsumerKindWatermarks.AsNoTracking()
            .Where(w => w.ConsumerKind == consumerKind.ToString())
            .Select(w => (DateTimeOffset?)w.FirstRegisteredUtc)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return firstRegistered is not null && firstRegistered > deploymentUtc
            ? firstRegistered
            : deploymentUtc;
    }
}
