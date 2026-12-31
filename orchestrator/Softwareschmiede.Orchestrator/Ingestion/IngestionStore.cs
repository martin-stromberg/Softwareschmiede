using Microsoft.Data.Sqlite;
using Softwareschmiede.StatusContracts;

namespace Softwareschmiede.Orchestrator.Ingestion;

/// <summary>
/// Durable Annahme des Orchestrators: eigene SQLite-Datenbank (bewusst getrennt von der
/// EF-Datenbank der WPF-App) mit Dedupe-Grenze über dem fachlichen Ereignisschlüssel und
/// Sequenzwache je Ereignisstrom. Die Sequenzwache meldet Lücken als Befund statt sie
/// still zu tolerieren — „lückenlos" ist nur dann behauptbar, wenn eine Lücke auffallen würde.
///
/// Portabilitätsvermerk (Plan L6): Integrationsrelevant sind die Order-Rohdatensätze
/// (OrderId, EventKey, EventJson, Zeitpunkte) und die Stream-Sequenzen; entbehrlich sind
/// rein lokale Zustände. Die Übersetzung in die EF-Welt der Schicht i ist eine direkte
/// Tabellen-Übernahme ohne Modellbruch.
/// </summary>
public sealed partial class IngestionStore
{
    private static readonly string DataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Softwareschmiede.Orchestrator",
        "data");
    private static readonly string DatabasePath = Path.Combine(DataDirectory, "ingestion.db");

    private readonly string _connectionString;

    public IngestionStore(string? databasePath = null)
    {
        var path = databasePath ?? DatabasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString();
        Initialize();
    }

    private void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=WAL;
            CREATE TABLE IF NOT EXISTS work_orders (
                order_id TEXT PRIMARY KEY,
                event_key TEXT NOT NULL,
                event_stream_key TEXT NOT NULL,
                server_sequence INTEGER NOT NULL,
                consumer_kind TEXT NOT NULL,
                event_type TEXT NOT NULL,
                reference_url TEXT,
                event_timestamp_utc TEXT NOT NULL,
                received_utc TEXT NOT NULL,
                event_json TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_work_orders_eventkey_consumer
                ON work_orders(event_key, consumer_kind);
            CREATE TABLE IF NOT EXISTS stream_sequences (
                stream_key TEXT PRIMARY KEY,
                last_sequence INTEGER NOT NULL,
                updated_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS service_state (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS session_intents (
                intent_id TEXT PRIMARY KEY,
                zweck TEXT NOT NULL,
                projekt TEXT NOT NULL,
                backend_art TEXT NOT NULL,
                zustand TEXT NOT NULL,
                erstellt_utc TEXT NOT NULL,
                zustand_seit_utc TEXT NOT NULL,
                prozess_id INTEGER,
                ausgang TEXT,
                ausgang_utc TEXT,
                fehlergrund TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_session_intents_zustand ON session_intents(zustand);
            CREATE TABLE IF NOT EXISTS session_liveness (
                intent_id TEXT PRIMARY KEY,
                letzte_aktivitaet_utc TEXT,
                stall_erkannt_utc TEXT,
                stall_anzahl INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS start_budgets (
                zweck TEXT PRIMARY KEY,
                fehlschlaege INTEGER NOT NULL DEFAULT 0,
                naechster_versuch_utc TEXT,
                erschoepft INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS canary_posts (
                lauf INTEGER PRIMARY KEY,
                posted_utc TEXT NOT NULL,
                returned_utc TEXT,
                roundtrip_seconds REAL,
                order_id TEXT
            );
            CREATE TABLE IF NOT EXISTS sequence_gaps (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                stream_key TEXT NOT NULL,
                expected_sequence INTEGER NOT NULL,
                received_sequence INTEGER NOT NULL,
                detected_utc TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>Ergebnis der Annahme einer Order.</summary>
    public sealed record StoreResult(
        bool IsDuplicate,
        long? SequenceGapExpected,
        long? SequenceGapReceived);

    /// <summary>
    /// Nimmt eine Order durable an. Dedupe über (EventKey, ConsumerKind): Eine bereits
    /// bekannte Ereignisidentität wird nicht doppelt gespeichert — sie ist der erwartete
    /// Wiederzustellungsfall nach Absturz zwischen Claim und Completion. Die Sequenzwache
    /// erkennt Lücken im serverseitigen Strom und belegt sie in sequence_gaps.
    /// </summary>
    public StoreResult Store(ScmWorkOrderDto order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var streamKey = CreateEventStreamKey(order);
        var nowUtc = DateTimeOffset.UtcNow.ToString("O");
        var eventJson = System.Text.Json.JsonSerializer.Serialize(order.Event);

        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        // Dedupe-Prüfung: fachliche Ereignisidentität bereits bekannt?
        long? gapExpected = null;
        long? gapReceived = null;
        bool isDuplicate;
        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT COUNT(*) FROM work_orders WHERE event_key = $ek AND consumer_kind = $ck";
            check.Parameters.AddWithValue("$ek", order.Event.EventKey ?? string.Empty);
            check.Parameters.AddWithValue("$ck", order.ConsumerKind.ToString());
            isDuplicate = (long)(check.ExecuteScalar() ?? 0L) > 0;
        }

        if (!isDuplicate)
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO work_orders
                    (order_id, event_key, event_stream_key, server_sequence, consumer_kind,
                     event_type, reference_url, event_timestamp_utc, received_utc, event_json)
                VALUES
                    ($oid, $ek, $sk, $seq, $ck, $et, $url, $ets, $rts, $json)
                """;
            insert.Parameters.AddWithValue("$oid", order.OrderId.ToString("D"));
            insert.Parameters.AddWithValue("$ek", order.Event.EventKey ?? string.Empty);
            insert.Parameters.AddWithValue("$sk", streamKey);
            insert.Parameters.AddWithValue("$seq", order.ServerSequence);
            insert.Parameters.AddWithValue("$ck", order.ConsumerKind.ToString());
            insert.Parameters.AddWithValue("$et", order.EventType ?? string.Empty);
            insert.Parameters.AddWithValue("$url", (object?)order.ReferenceUrl ?? DBNull.Value);
            insert.Parameters.AddWithValue("$ets", order.EventTimestampUtc.ToString("O"));
            insert.Parameters.AddWithValue("$rts", nowUtc);
            insert.Parameters.AddWithValue("$json", eventJson);
            insert.ExecuteNonQuery();
        }

        // Sequenzwache: unabhängig von der Dedupe — auch eine Duplikatlieferung trägt
        // Sequenzinformation. Erwartet ist last+1; alles andere ist ein Befund.
        long? lastSequence = null;
        using (var seqQuery = connection.CreateCommand())
        {
            seqQuery.Transaction = transaction;
            seqQuery.CommandText = "SELECT last_sequence FROM stream_sequences WHERE stream_key = $sk";
            seqQuery.Parameters.AddWithValue("$sk", streamKey);
            var result = seqQuery.ExecuteScalar();
            if (result is long value)
                lastSequence = value;
        }

        if (order.ServerSequence > 0)
        {
            if (lastSequence is null)
            {
                // Erstkontakt mit dem Strom: keine Lücke — die Vorgeschichte des Stroms
                // ist dem Consumer unbekannt (Backfill-Horizont ab Registrierung).
                UpsertSequence(connection, transaction, streamKey, order.ServerSequence, nowUtc);
            }
            else if (order.ServerSequence == lastSequence.Value + 1)
            {
                UpsertSequence(connection, transaction, streamKey, order.ServerSequence, nowUtc);
            }
            else if (order.ServerSequence > lastSequence.Value + 1)
            {
                gapExpected = lastSequence.Value + 1;
                gapReceived = order.ServerSequence;
                using var gap = connection.CreateCommand();
                gap.Transaction = transaction;
                gap.CommandText = """
                    INSERT INTO sequence_gaps (stream_key, expected_sequence, received_sequence, detected_utc)
                    VALUES ($sk, $exp, $rec, $ts)
                    """;
                gap.Parameters.AddWithValue("$sk", streamKey);
                gap.Parameters.AddWithValue("$exp", gapExpected.Value);
                gap.Parameters.AddWithValue("$rec", gapReceived.Value);
                gap.Parameters.AddWithValue("$ts", nowUtc);
                gap.ExecuteNonQuery();
                UpsertSequence(connection, transaction, streamKey, order.ServerSequence, nowUtc);
            }
            // serverSequence <= lastSequence: verspätete/duplizierte Zustellung — kein Befund.
        }

        transaction.Commit();
        return new StoreResult(isDuplicate, gapExpected, gapReceived);
    }

    private static void UpsertSequence(SqliteConnection connection, SqliteTransaction transaction, string streamKey, long sequence, string nowUtc)
    {
        using var upsert = connection.CreateCommand();
        upsert.Transaction = transaction;
        upsert.CommandText = """
            INSERT INTO stream_sequences (stream_key, last_sequence, updated_utc)
            VALUES ($sk, $seq, $ts)
            ON CONFLICT(stream_key) DO UPDATE SET last_sequence = $seq, updated_utc = $ts
            """;
        upsert.Parameters.AddWithValue("$sk", streamKey);
        upsert.Parameters.AddWithValue("$seq", sequence);
        upsert.Parameters.AddWithValue("$ts", nowUtc);
        upsert.ExecuteNonQuery();
    }

    /// <summary>
    /// Bildet den Streamschlüssel spiegelbildlich zur Server-Logik
    /// (ScmWorkOrderStore.CreateEventStreamKey): ConsumerArt/Installation/Host/RepositoryId,
    /// URI-escaped und kleingeschrieben beim Host.
    /// </summary>
    public static string CreateEventStreamKey(ScmWorkOrderDto order)
    {
        var repository = order.Event.Reference.Repository;
        return string.Join('/', new[]
        {
            order.ConsumerKind.ToString(),
            order.ProviderInstallationKey.Trim(),
            repository.Host.ToLowerInvariant(),
            repository.RepositoryId,
        }.Select(Uri.EscapeDataString));
    }

    /// <summary>Registriert den Absendungszeitpunkt einer Kanarien-Sonde.</summary>
    public void RecordCanaryPost(long lauf, DateTimeOffset postedUtc)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO canary_posts (lauf, posted_utc) VALUES ($l, $ts)";
        command.Parameters.AddWithValue("$l", lauf);
        command.Parameters.AddWithValue("$ts", postedUtc.ToString("O"));
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Prüft für jede offene Sonde, ob ihr Muster inzwischen in einer angenommenen Order
    /// auftaucht, und vervollständigt die Messung. Rückgabe: die Nummern neu
    /// vervollständigter Sonden (für Tagebuch-Einträge).
    /// </summary>
    public IReadOnlyList<(long Lauf, double RoundtripSeconds)> CompleteReturnedCanaries()
    {
        var completed = new List<(long, double)>();
        using var connection = Open();
        var open = new List<(long Lauf, string PostedUtc)>();
        using (var query = connection.CreateCommand())
        {
            query.CommandText = "SELECT lauf, posted_utc FROM canary_posts WHERE returned_utc IS NULL";
            using var reader = query.ExecuteReader();
            while (reader.Read())
                open.Add((reader.GetInt64(0), reader.GetString(1)));
        }

        foreach (var (lauf, postedUtc) in open)
        {
            var needle = $"[kanarien-sonde] lauf={lauf} ";
            using var find = connection.CreateCommand();
            find.CommandText = """
                SELECT order_id, received_utc FROM work_orders
                WHERE event_json LIKE $pattern LIMIT 1
                """;
            // Das feste Sondenmuster enthält weder % noch _ — in SQLite-LIKE die einzigen Sonderzeichen.
            find.Parameters.AddWithValue("$pattern", "%" + needle + "%");
            using var found = find.ExecuteReader();
            if (!found.Read())
                continue;
            var orderId = found.GetString(0);
            var receivedUtc = found.GetString(1);
            var roundtrip = (DateTimeOffset.Parse(receivedUtc) - DateTimeOffset.Parse(postedUtc)).TotalSeconds;
            using var update = connection.CreateCommand();
            update.CommandText = "UPDATE canary_posts SET returned_utc = $r, roundtrip_seconds = $rt, order_id = $oid WHERE lauf = $l";
            update.Parameters.AddWithValue("$r", receivedUtc);
            update.Parameters.AddWithValue("$rt", roundtrip);
            update.Parameters.AddWithValue("$oid", orderId);
            update.Parameters.AddWithValue("$l", lauf);
            update.ExecuteNonQuery();
            completed.Add((lauf, roundtrip));
        }
        return completed;
    }

    /// <summary>Nummern und Alter offener Sonden, die älter als die angegebene Toleranz sind.</summary>
    public IReadOnlyList<(long Lauf, TimeSpan Alter)> GetOverdueCanaries(TimeSpan toleranz)
    {
        var result = new List<(long, TimeSpan)>();
        using var connection = Open();
        using var query = connection.CreateCommand();
        query.CommandText = "SELECT lauf, posted_utc FROM canary_posts WHERE returned_utc IS NULL";
        using var reader = query.ExecuteReader();
        var now = DateTimeOffset.UtcNow;
        while (reader.Read())
        {
            var posted = DateTimeOffset.Parse(reader.GetString(1));
            var alter = now - posted;
            if (alter > toleranz)
                result.Add((reader.GetInt64(0), alter));
        }
        return result;
    }

    /// <summary>Die höchste bisher vergebene Sonden-Laufnummer; 0 wenn noch keine existiert.</summary>
    public long GetLatestCanaryLauf()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(lauf), 0) FROM canary_posts";
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    /// <summary>Die Identitäten aller durable angenommenen Orders für den Wahrheitsabgleich.</summary>
    public sealed record OrderIdentities(HashSet<string> OrderIds, HashSet<string> EventKeys);

    /// <summary>Lädt alle Order-Ids und EventKeys des eigenen Speichers (für den Vollabgleich).</summary>
    public OrderIdentities GetAllOrderIdentities()
    {
        var orderIds = new HashSet<string>();
        var eventKeys = new HashSet<string>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT order_id, event_key FROM work_orders";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            orderIds.Add(reader.GetString(0));
            eventKeys.Add(reader.GetString(1));
        }
        return new OrderIdentities(orderIds, eventKeys);
    }

    /// <summary>Kanarien-Statistik für den Gatter-Bericht.</summary>
    public sealed record CanaryStatistics(int Gesamt, int Zurueckgekehrt, int Offen, double MinSekunden, double MittelSekunden, double MaxSekunden);

    /// <summary>Liest die Kanarien-Messwerte aggregiert für den Gatter-Bericht.</summary>
    public CanaryStatistics GetCanaryStatistics()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*),
                   COALESCE(SUM(CASE WHEN returned_utc IS NOT NULL THEN 1 ELSE 0 END), 0),
                   COALESCE(MIN(roundtrip_seconds), 0),
                   COALESCE(AVG(roundtrip_seconds), 0),
                   COALESCE(MAX(roundtrip_seconds), 0)
            FROM canary_posts
            """;
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return new CanaryStatistics(0, 0, 0, 0, 0, 0);
        var gesamt = reader.GetInt32(0);
        var zurueck = reader.GetInt32(1);
        return new CanaryStatistics(gesamt, zurueck, gesamt - zurueck,
            reader.GetDouble(2), reader.GetDouble(3), reader.GetDouble(4));
    }

    /// <summary>Ereignisart-Zählung für den Gatter-Bericht.</summary>
    public IReadOnlyList<(string Typ, int Anzahl)> GetEventTypeStatistics()
    {
        var result = new List<(string, int)>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT event_type, COUNT(*) FROM work_orders GROUP BY event_type ORDER BY COUNT(*) DESC";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add((reader.GetString(0), reader.GetInt32(1)));
        return result;
    }

    /// <summary>Anzahl der belegten Sequenzlücken (Soll: 0; jede einzelne ist ein Befund).</summary>
    public long CountSequenceGaps()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sequence_gaps";
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    /// <summary>Liest einen service-weiten Zustandsmarker (null wenn nicht gesetzt).</summary>
    public string? GetServiceState(string key)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM service_state WHERE key = $k";
        command.Parameters.AddWithValue("$k", key);
        return command.ExecuteScalar() as string;
    }

    /// <summary>Setzt einen service-weiten Zustandsmarker idempotent.</summary>
    public void SetServiceState(string key, string value)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO service_state (key, value) VALUES ($k, $v)";
        command.Parameters.AddWithValue("$k", key);
        command.Parameters.AddWithValue("$v", value);
        command.ExecuteNonQuery();
    }

    /// <summary>Zählt die durable angenommenen Orders (Betriebsnachweise).</summary>
    public long CountStoredOrders()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM work_orders";
        return (long)(command.ExecuteScalar() ?? 0L);
    }
}
