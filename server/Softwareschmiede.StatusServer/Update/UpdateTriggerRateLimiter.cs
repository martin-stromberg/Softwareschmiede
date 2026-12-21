using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Update;

/// <summary>Missbrauchsschutz des maschinellen Update-Triggers: Begrenzt die Anzahl
/// tatsächlich angestoßener Installationen auf <see cref="MaxInstallStartsPerHour"/>
/// je rollierender Stunde. Die Zeitstempel werden persistent in den Server-Einstellungen
/// geführt — bewusst nicht im Prozessgedächtnis, weil jede erfolgreiche Installation
/// den Server neu startet und ein flüchtiger Zähler mit jedem Neustart verlorenginge:
/// Genau dann, wenn eine Dauer-Neustart-Schleife droht, dürfte der Zähler nicht
/// zurückgesetzt werden. Prüfung und Verzeichnung erfolgen als eine atomare
/// SQLite-Reservierung, damit auch gleichzeitige Trigger-Aufrufe das Limit nicht
/// überschreiten können.</summary>
public sealed class UpdateTriggerRateLimiter
{
    /// <summary>Maximale Anzahl angestoßener Installationen je rollierender Stunde.</summary>
    public const int MaxInstallStartsPerHour = 3;

    /// <summary>Historischer ServerSettings-Schlüssel der kommagetrennten
    /// Installations-Zeitstempelliste aus der ersten Rate-Limit-Generation. Der Schlüssel
    /// wird nicht mehr geschrieben, aber weiterhin gelesen, damit vor einem Update bereits
    /// verzeichnete Auslösungen im laufenden Stundenfenster wirksam bleiben.</summary>
    public const string SettingsKey = "McpUpdateTriggerInstallStartsMs";

    private const string EntryKeyPrefix = "McpUpdateTriggerInstallStart/";
    private const int MaxBusyRetries = 5;

    /// <summary>Fenster der rollierenden Begrenzung.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private readonly StatusServerDbContext _db;
    private readonly TimeProvider _timeProvider;

    /// <summary>Erstellt den Begrenzer.</summary>
    /// <param name="db">Der StatusServer-Datenbankkontext.</param>
    /// <param name="timeProvider">Die Zeitquelle.</param>
    public UpdateTriggerRateLimiter(StatusServerDbContext db, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _db = db;
        _timeProvider = timeProvider;
    }

    /// <summary>Reserviert atomar eine Installationsauslösung im rollierenden Fenster.
    /// Der Aufrufer startet die Installation erst nach erfolgreicher Reservierung und gibt
    /// die Reservierung über <see cref="ReleaseInstallStartAsync"/> wieder frei, wenn die
    /// Bibliothek nachweislich keinen Installationsanlauf gestartet hat.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Reservierung, oder <see langword="null"/>, wenn die Höchstzahl bereits
    /// erreicht ist.</returns>
    public async Task<UpdateTriggerInstallStartReservation?> TryReserveInstallStartAsync(
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var nowMs = now.ToUnixTimeMilliseconds();
        var cutoffMs = now.Subtract(Window).ToUnixTimeMilliseconds();
        var reservationKey = EntryKeyPrefix + Guid.NewGuid().ToString("N");

        // Altbestand der ersten Generation (CSV in einem einzelnen Schlüssel) ist nach der
        // Umstellung unveränderlich. Sein Beitrag darf daher vor der atomaren Anweisung
        // gelesen werden, ohne die Gleichzeitigkeitsgarantie zu schwächen.
        var legacyCount = CountWithinWindow(
            await ReadLegacyTimestampsAsync(cancellationToken).ConfigureAwait(false), now);

        // Zählung und Einfügung in einer einzigen SQL-Anweisung: SQLite führt die
        // INSERT-SELECT-Anweisung atomar aus und serialisiert gleichzeitige Schreiber.
        // Dadurch können zwei parallele Aufrufe dieser Verzeichnungsgeneration nicht beide
        // denselben vermeintlich freien dritten Platz sehen — auch nicht prozessübergreifend.
        // Jede Reservierung erhält einen eindeutigen Primärschlüssel,
        // auch bei mehreren Auslösungen innerhalb derselben Millisekunde.
        var inserted = await ExecuteWriteWithBusyRetryAsync($"""
            INSERT INTO "ServerSettings" ("Key", "Value")
            SELECT {reservationKey}, {nowMs}
            WHERE {legacyCount} + (
                SELECT COUNT(*)
                FROM "ServerSettings"
                WHERE substr("Key", 1, {EntryKeyPrefix.Length}) = {EntryKeyPrefix}
                  AND CAST("Value" AS INTEGER) > {cutoffMs}
            ) < {MaxInstallStartsPerHour}
            """, cancellationToken).ConfigureAwait(false);

        return inserted == 1 ? new UpdateTriggerInstallStartReservation(reservationKey) : null;
    }

    /// <summary>Gibt eine zuvor reservierte Installationsauslösung wieder frei. Dies ist
    /// ausschließlich für den nachweislich nicht gestarteten Installationsanlauf vorgesehen;
    /// gestartete Installationen bleiben persistent verzeichnet.</summary>
    /// <param name="reservation">Die freizugebende Reservierung.</param>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    public async Task ReleaseInstallStartAsync(
        UpdateTriggerInstallStartReservation reservation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        var reservationKey = reservation.StorageKey;
        await ExecuteWriteWithBusyRetryAsync($"""
            DELETE FROM "ServerSettings"
            WHERE "Key" = {reservationKey}
            """, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Zählt die Installationsauslösungen innerhalb des aktuellen Fensters.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anzahl angestoßener Installationen der letzten Stunde.</returns>
    public async Task<int> CountRecentInstallStartsAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var cutoffMs = now.Subtract(Window).ToUnixTimeMilliseconds();
        var legacyCount = CountWithinWindow(
            await ReadLegacyTimestampsAsync(cancellationToken).ConfigureAwait(false), now);
        var values = await _db.ServerSettings.AsNoTracking()
            .Where(s => s.Key.StartsWith(EntryKeyPrefix))
            .Select(s => s.Value)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return legacyCount + values.Count(value =>
            long.TryParse(value, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var timestamp)
            && timestamp > cutoffMs);
    }

    private async Task<int> ExecuteWriteWithBusyRetryAsync(
        FormattableString sql,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await _db.Database.ExecuteSqlAsync(sql, cancellationToken).ConfigureAwait(false);
            }
            catch (SqliteException exception) when (IsTransientWriteLock(exception) && attempt < MaxBusyRetries)
            {
                // Kurze, begrenzte Wiederholung: Andere kurze Server-Schreibzugriffe können
                // die SQLite-Datei momentan sperren. Die Anweisung selbst ist atomar und
                // kann daher ohne erneute Anwendungsentscheidung wiederholt werden.
                await Task.Delay(TimeSpan.FromMilliseconds(20 * attempt), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static bool IsTransientWriteLock(SqliteException exception)
        // SQLITE_BUSY (5) bzw. SQLITE_LOCKED (6): kurzzeitige Schreib-Lock-Konkurrenz.
        // Erweiterte SQLite-Codes tragen den Primärcode im unteren Byte (z. B.
        // SQLITE_BUSY_SNAPSHOT) und werden deshalb darauf normiert.
        => (exception.SqliteErrorCode & 0xff) is 5 or 6;

    private async Task<List<long>> ReadLegacyTimestampsAsync(CancellationToken cancellationToken)
    {
        var value = await _db.ServerSettings.AsNoTracking()
            .Where(s => s.Key == SettingsKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(value))
            return [];

        var timestamps = new List<long>();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(part, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var timestamp))
            {
                timestamps.Add(timestamp);
            }
        }

        return timestamps;
    }

    private static int CountWithinWindow(List<long> timestamps, DateTimeOffset now)
    {
        var cutoffMs = now.Subtract(Window).ToUnixTimeMilliseconds();
        return timestamps.Count(t => t > cutoffMs);
    }
}

/// <summary>Reservierung einer Installationsauslösung des Update-Triggers (für Aufrufer opak).</summary>
public sealed class UpdateTriggerInstallStartReservation
{
    internal UpdateTriggerInstallStartReservation(string storageKey)
    {
        StorageKey = storageKey;
    }

    internal string StorageKey { get; }
}
