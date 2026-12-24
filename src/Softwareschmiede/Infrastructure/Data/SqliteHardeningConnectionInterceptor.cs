using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Softwareschmiede.Infrastructure.Data;

/// <summary>Härtet jede physische SQLite-Verbindung gegen Locking ab: Beim Öffnen wird ein
/// großzügiges Busy-Timeout gesetzt (<c>PRAGMA busy_timeout</c>), damit Schreibkonkurrenz nicht
/// sofort mit <c>database is locked</c> scheitert, sondern die Sperre abgewartet wird. Zusätzlich
/// wird je Datenbankdatei genau einmal <c>PRAGMA journal_mode=WAL</c> gesetzt — der Modus ist
/// persistent in der Datei und entkoppelt Leser und Writer dauerhaft. Beide Maßnahmen sind
/// idempotent und ohne Verhaltensänderung für fehlerfreie Pfade; sie verändern weder Transaktions-
/// noch Migrationsemantik. In-Memory-Datenbanken vertragen das Busy-Timeout unverändert; dort ist
/// WAL nicht verfügbar und wird still übersprungen (das Pragma ist dann ohne Wirkung, aber auch
/// ohne Fehler).</summary>
public sealed class SqliteHardeningConnectionInterceptor : DbConnectionInterceptor
{
    /// <summary>Das produktive Busy-Timeout in Millisekunden. Es liegt weit über der Dauer
    /// jedes einzelnen Schreibzugriffs dieser Anwendung und weit unter jeder fachlich
    /// relevanten Wartezeit.</summary>
    public const int DefaultBusyTimeoutMilliseconds = 30_000;

    private static readonly ConcurrentDictionary<string, byte> WalAppliedForFile = new(StringComparer.OrdinalIgnoreCase);

    private readonly int _busyTimeoutMilliseconds;

    /// <summary>Erstellt den Interceptor.</summary>
    /// <param name="busyTimeoutMilliseconds">Das je Verbindung gesetzte Busy-Timeout in
    /// Millisekunden; <see langword="null"/> nutzt den produktiven Standardwert. Tests können
    /// einen kürzeren Wert wählen, um das Warteverhalten zeitnah nachzuweisen.</param>
    public SqliteHardeningConnectionInterceptor(int? busyTimeoutMilliseconds = null)
    {
        _busyTimeoutMilliseconds = busyTimeoutMilliseconds ?? DefaultBusyTimeoutMilliseconds;
    }

    /// <inheritdoc/>
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        Harden(connection);
        base.ConnectionOpened(connection, eventData);
    }

    /// <inheritdoc/>
    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        await HardenAsync(connection, cancellationToken).ConfigureAwait(false);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken).ConfigureAwait(false);
    }

    private void Harden(DbConnection connection)
    {
        if (connection is not SqliteConnection sqlite)
            return;
        ApplyBusyTimeout(sqlite);
        ApplyWalOnce(sqlite);
    }

    private async Task HardenAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (connection is not SqliteConnection sqlite)
            return;
        await using (var pragma = sqlite.CreateCommand())
        {
            pragma.CommandText = $"PRAGMA busy_timeout={_busyTimeoutMilliseconds};";
            await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await ApplyWalOnceAsync(sqlite, cancellationToken).ConfigureAwait(false);
    }

    private void ApplyBusyTimeout(SqliteConnection sqlite)
    {
        using var pragma = sqlite.CreateCommand();
        pragma.CommandText = $"PRAGMA busy_timeout={_busyTimeoutMilliseconds};";
        pragma.ExecuteNonQuery();
    }

    /// <summary>Setzt den WAL-Modus genau einmal je Datenbankdatei prozessweit. Der Modus ist
    /// persistent in der Datei; wiederholte Ausführung wäre nur Leerlauf-Overhead. Der Schlüssel
    /// ist der Datenquellen-Pfad der Verbindung; In-Memory-Verbindungen besitzen keinen Dateipfad
    /// und werden übersprungen.</summary>
    private void ApplyWalOnce(SqliteConnection sqlite)
    {
        if (!ShouldApplyWal(sqlite))
            return;
        using var pragma = sqlite.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL;";
        string? effectiveMode;
        try
        {
            using var reader = pragma.ExecuteReader();
            effectiveMode = ReadJournalMode(reader);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Der WAL-Übergang braucht momentan exklusiven Zugriff auf die Datenbankdatei. Solange
            // ein anderer Prozess die Datei noch offen hält (z. B. die beim Update noch nicht
            // vollständig beendete Vorgängerinstanz), schlägt das Pragma fehl — das darf den
            // Anwendungsstart niemals brechen, weil WAL eine Optimierung und keine
            // Korrektheitsbedingung ist. Die Datei bleibt unmarkiert, sodass die nächste
            // Verbindungsöffnung die persistente Umstellung erneut versucht (selbstheilend).
            return;
        }

        if (string.Equals(effectiveMode, "wal", StringComparison.OrdinalIgnoreCase))
            WalAppliedForFile.TryAdd(GetWalFileKey(sqlite)!, 0);
        // Ist der zurückgemeldete Modus nicht WAL, bleibt die Datei bewusst unmarkiert: Eine
        // spätere Verbindungsöffnung versucht die persistente Umstellung erneut, statt einen
        // transienten Fehlschlag prozessweit zu verewigen.
    }

    private async Task ApplyWalOnceAsync(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        if (!ShouldApplyWal(sqlite))
            return;
        await using var pragma = sqlite.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL;";
        string? effectiveMode = null;
        try
        {
            await using var reader = await pragma.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                effectiveMode ??= reader.GetValue(0)?.ToString();
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Siehe ApplyWalOnce: Ein scheiternder WAL-Übergang (fremd gehaltene Datei) ist keine
            // korrektheitsrelevante Störung und darf die Verbindungsöffnung nicht brechen; die
            // Umstellung wird bei der nächsten Öffnung erneut versucht.
            return;
        }

        if (string.Equals(effectiveMode, "wal", StringComparison.OrdinalIgnoreCase))
            WalAppliedForFile.TryAdd(GetWalFileKey(sqlite)!, 0);
    }

    private static string? ReadJournalMode(System.Data.Common.DbDataReader reader)
    {
        string? effectiveMode = null;
        while (reader.Read())
            effectiveMode ??= reader.GetValue(0)?.ToString();
        return effectiveMode;
    }

    private static bool ShouldApplyWal(SqliteConnection sqlite)
    {
        var fileKey = GetWalFileKey(sqlite);
        return fileKey is not null && !WalAppliedForFile.ContainsKey(fileKey);
    }

    /// <summary>Ermittelt den kanonischen Dateipfad als WAL-Schlüssel. Die In-Memory-Erkennung
    /// wertet den eigentlichen Verbindungsmodus aus und erfasst damit auch Shared-Cache-Memory
    /// (<c>Mode=Memory;Cache=Shared</c>) statt nur den Sonderfall <c>:memory:</c>.</summary>
    private static string? GetWalFileKey(SqliteConnection sqlite)
    {
        SqliteConnectionStringBuilder builder;
        try
        {
            builder = new SqliteConnectionStringBuilder(sqlite.ConnectionString);
        }
        catch (ArgumentException)
        {
            return null;
        }

        if (builder.Mode == SqliteOpenMode.Memory)
            return null;

        var dataSource = builder.DataSource;
        if (string.IsNullOrWhiteSpace(dataSource) || string.Equals(dataSource, ":memory:", StringComparison.Ordinal))
            return null;

        try
        {
            return Path.GetFullPath(dataSource);
        }
        catch (Exception) when (dataSource is not null)
        {
            // Ein nicht kanonisierbarer Pfad darf die Verbindungsöffnung nicht zusätzlich brechen;
            // ohne belastbaren Dateischlüssel wird WAL dann sicherheitshalber nicht prozessweit
            // wegmarkiert (und damit ggf. erneut versucht).
            return null;
        }
    }

    /// <summary>Test-Seam: setzt die prozessweite WAL-Einmalmarkierung zurück, damit Tests mit
    /// jeweils frischen Datenbankdateien den Setzpfad erneut durchlaufen. Da der Schlüssel der
    /// vollständige Dateipfad ist, kollidieren parallele Tests ohnehin nicht; der Reset dient
    /// allein der Beobachtbarkeit des Setzpfads in Nahrungs-Tests.</summary>
    public static void ResetWalTrackingForTests()
    {
        WalAppliedForFile.Clear();
    }
}
