using Microsoft.EntityFrameworkCore;
using Softwareschmiede.StatusServer.Data;

namespace Softwareschmiede.StatusServer.Update;

/// <summary>Missbrauchsschutz des maschinellen Update-Triggers: Begrenzt die Anzahl
/// tatsächlich angestoßener Installationen auf <see cref="MaxInstallStartsPerHour"/>
/// je rollierender Stunde. Die Zeitstempel werden persistent in den Server-Einstellungen
/// geführt — bewusst nicht im Prozessgedächtnis, weil jede erfolgreiche Installation
/// den Server neu startet und ein flüchtiger Zähler mit jedem Neustart verlorenginge:
/// Genau dann, wenn eine Dauer-Neustart-Schleife droht, dürfte der Zähler nicht
/// zurückgesetzt werden.</summary>
public sealed class UpdateTriggerRateLimiter
{
    /// <summary>Maximale Anzahl angestoßener Installationen je rollierender Stunde.</summary>
    public const int MaxInstallStartsPerHour = 3;

    /// <summary>ServerSettings-Schlüssel der Installations-Zeitstempelliste
    /// (kommagetrennte Unix-Millisekunden, jeweils nach dem ältesten Eintrag beschnitten).</summary>
    public const string SettingsKey = "McpUpdateTriggerInstallStartsMs";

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

    /// <summary>Prüft, ob derzeit eine weitere Installationsauslösung zulässig ist.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns><see langword="true"/>, wenn im rollierenden Stundenfenster weniger als
    /// <see cref="MaxInstallStartsPerHour"/> Installationen angestoßen wurden.</returns>
    public async Task<bool> IsInstallStartAllowedAsync(CancellationToken cancellationToken = default)
    {
        var timestamps = await ReadTimestampsAsync(cancellationToken).ConfigureAwait(false);
        return CountWithinWindow(timestamps, _timeProvider.GetUtcNow()) < MaxInstallStartsPerHour;
    }

    /// <summary>Zählt die Installationsauslösungen innerhalb des aktuellen Fensters.</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Die Anzahl angestoßener Installationen der letzten Stunde.</returns>
    public async Task<int> CountRecentInstallStartsAsync(CancellationToken cancellationToken = default)
    {
        var timestamps = await ReadTimestampsAsync(cancellationToken).ConfigureAwait(false);
        return CountWithinWindow(timestamps, _timeProvider.GetUtcNow());
    }

    /// <summary>Verzeichnet eine tatsächlich angestoßene Installation persistent
    /// (ältere Einträge außerhalb des Fensters werden dabei abgeschnitten).</summary>
    /// <param name="cancellationToken">Abbruchtoken.</param>
    /// <returns>Eine abgeschlossene Aufgabe.</returns>
    public async Task RecordInstallStartAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var cutoffMs = now.Subtract(Window).ToUnixTimeMilliseconds();
        var timestamps = (await ReadTimestampsAsync(cancellationToken).ConfigureAwait(false))
            .Where(t => t > cutoffMs)
            .ToList();
        timestamps.Add(now.ToUnixTimeMilliseconds());
        var value = string.Join(',', timestamps);

        // Upsert ohne Rennbedingung: SQLite entscheidet gleichzeitige Schreiber atomar.
        await _db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ServerSettings" ("Key", "Value")
            VALUES ({SettingsKey}, {value})
            ON CONFLICT("Key") DO UPDATE SET "Value" = {value}
            """, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<long>> ReadTimestampsAsync(CancellationToken cancellationToken)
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
