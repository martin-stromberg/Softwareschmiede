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
        var existing = await _db.ServerSettings.AsNoTracking()
            .AnyAsync(s => s.Key == DeploymentWatermarkKey, cancellationToken)
            .ConfigureAwait(false);
        if (existing)
            return;

        _db.ServerSettings.Add(new ServerSetting
        {
            Key = DeploymentWatermarkKey,
            Value = _timeProvider.GetUtcNow().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        });
        try
        {
            await _db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Gleichzeitige Erstinitialisierung (Mehrfach-Scope beim Start): der erste
            // Schreiber gewinnt, der Wert ist ohnehin idempotent derselbe Startzeitpunkt.
        }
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
    /// Aufrufer müssen diese Methode in derselben Transaktion wie die Token-Änderung
    /// aufrufen; die Token-Änderung muss bereits im Änderungsnachweis des Kontexts stehen.</summary>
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

        var watermark = await _db.ScmConsumerKindWatermarks
            .FirstOrDefaultAsync(w => w.ConsumerKind == kindKey, cancellationToken)
            .ConfigureAwait(false);
        if (watermark is null)
        {
            _db.ScmConsumerKindWatermarks.Add(new ScmConsumerKindWatermark
            {
                ConsumerKind = kindKey,
                FirstRegisteredUtc = now,
                UpdatedUtc = now,
            });
        }
        else
        {
            watermark.FirstRegisteredUtc = now;
            watermark.UpdatedUtc = now;
        }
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
