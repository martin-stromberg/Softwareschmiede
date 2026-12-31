namespace Softwareschmiede.Orchestrator.Ingestion;

/// <summary>Schicht-(b)-Erweiterung des durable Speichers: Session-Absichten (B1),
/// Liveness (B5) und Startbudgets (B4). Zustandsmaschine:
/// beabsichtigt → startend → lebend → beendend → beendet | fehlgeschlagen.</summary>
public sealed partial class IngestionStore
{
    /// <summary>Durable Session-Absicht (B1).</summary>
    public sealed record SessionIntent(
        string IntentId, string Zweck, string Projekt, string BackendArt, string Zustand,
        string ErstelltUtc, string ZustandSeitUtc, long? ProzessId, string? Ausgang, string? AusgangUtc, string? Fehlergrund);

    /// <summary>Legt eine neue Session-Absicht durable an.</summary>
    public void InsertSessionIntent(string intentId, string zweck, string projekt, string backendArt)
    {
        var jetzt = DateTimeOffset.UtcNow.ToString("O");
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO session_intents (intent_id, zweck, projekt, backend_art, zustand, erstellt_utc, zustand_seit_utc)
            VALUES ($id, $zweck, $projekt, $backend, 'beabsichtigt', $jetzt, $jetzt)
            """;
        command.Parameters.AddWithValue("$id", intentId);
        command.Parameters.AddWithValue("$zweck", zweck);
        command.Parameters.AddWithValue("$projekt", projekt);
        command.Parameters.AddWithValue("$backend", backendArt);
        command.Parameters.AddWithValue("$jetzt", jetzt);
        command.ExecuteNonQuery();
    }

    /// <summary>Setzt den Zustand einer Session-Absicht (Zustandsmaschine B1).</summary>
    public void SetSessionIntentZustand(string intentId, string zustand, long? prozessId = null, string? fehlergrund = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE session_intents SET zustand = $zustand, zustand_seit_utc = $jetzt,
                prozess_id = COALESCE($pid, prozess_id), fehlergrund = $fehler
            WHERE intent_id = $id
            """;
        command.Parameters.AddWithValue("$zustand", zustand);
        command.Parameters.AddWithValue("$jetzt", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$pid", prozessId is null ? DBNull.Value : prozessId.Value);
        command.Parameters.AddWithValue("$fehler", fehlergrund is null ? DBNull.Value : fehlergrund);
        command.Parameters.AddWithValue("$id", intentId);
        command.ExecuteNonQuery();
    }

    /// <summary>Schließt eine Session-Absicht mit korrespondierendem Ausgang ab (keine verwaisten Absichten).</summary>
    public void CompleteSessionIntent(string intentId, string ausgang, string? fehlergrund = null)
    {
        var jetzt = DateTimeOffset.UtcNow.ToString("O");
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE session_intents SET zustand = $zustand, zustand_seit_utc = $jetzt, ausgang = $ausgang, ausgang_utc = $jetzt, fehlergrund = $fehler
            WHERE intent_id = $id
            """;
        command.Parameters.AddWithValue("$zustand", ausgang == "fehlgeschlagen" ? "fehlgeschlagen" : "beendet");
        command.Parameters.AddWithValue("$jetzt", jetzt);
        command.Parameters.AddWithValue("$ausgang", ausgang);
        command.Parameters.AddWithValue("$fehler", fehlergrund is null ? DBNull.Value : fehlergrund);
        command.Parameters.AddWithValue("$id", intentId);
        command.ExecuteNonQuery();
    }

    /// <summary>Liest Absichten in bestimmten Zuständen (Waisen-Erkennung, Generator).</summary>
    public IReadOnlyList<SessionIntent> GetSessionIntentsByZustand(params string[] zustaende)
    {
        var result = new List<SessionIntent>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        var platzhalter = string.Join(",", zustaende.Select((_, i) => $"$z{i}"));
        command.CommandText = $"SELECT intent_id, zweck, projekt, backend_art, zustand, erstellt_utc, zustand_seit_utc, prozess_id, ausgang, ausgang_utc, fehlergrund FROM session_intents WHERE zustand IN ({platzhalter})";
        for (var i = 0; i < zustaende.Length; i++)
            command.Parameters.AddWithValue($"$z{i}", zustaende[i]);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new SessionIntent(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                reader.GetString(5), reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetInt64(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetString(10)));
        }
        return result;
    }

    /// <summary>Zählt offene (nicht korrespondiert ausgegangene) Absichten — Gatter-Kriterium 1.</summary>
    public long CountOffeneSessionIntents()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM session_intents WHERE zustand IN ('beabsichtigt','startend','lebend','beendend')";
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    /// <summary>Session-Statistik für den Gatter-Bericht (Startregister N4).</summary>
    public IReadOnlyList<(string Zustand, int Anzahl)> GetSessionStatistik()
    {
        var result = new List<(string, int)>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT zustand, COUNT(*) FROM session_intents GROUP BY zustand";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add((reader.GetString(0), reader.GetInt32(1)));
        return result;
    }

    /// <summary>Liveness-Zeitstempel einer Session aktualisieren (B5).</summary>
    public void TouchSessionLiveness(string intentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO session_liveness (intent_id, letzte_aktivitaet_utc) VALUES ($id, $jetzt)
            ON CONFLICT(intent_id) DO UPDATE SET letzte_aktivitaet_utc = $jetzt
            """;
        command.Parameters.AddWithValue("$id", intentId);
        command.Parameters.AddWithValue("$jetzt", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    /// <summary>Liest Liveness-Stände (Stall-Erkennung).</summary>
    public IReadOnlyList<(string IntentId, string? LetzteAktivitaet, int StallAnzahl)> GetSessionLiveness()
    {
        var result = new List<(string, string?, int)>();
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT intent_id, letzte_aktivitaet_utc, stall_anzahl FROM session_liveness";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            result.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt32(2)));
        return result;
    }

    /// <summary>Vermerkt einen erkannten Stall durable.</summary>
    public void MarkSessionStall(string intentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO session_liveness (intent_id, stall_erkannt_utc, stall_anzahl) VALUES ($id, $jetzt, 1)
            ON CONFLICT(intent_id) DO UPDATE SET stall_erkannt_utc = $jetzt, stall_anzahl = stall_anzahl + 1
            """;
        command.Parameters.AddWithValue("$id", intentId);
        command.Parameters.AddWithValue("$jetzt", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    /// <summary>Liest das Startbudget eines Zwecks (B4).</summary>
    public (int Fehlschlaege, string? NaechsterVersuch, bool Erschoepft) GetStartBudget(string zweck)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT fehlschlaege, naechster_versuch_utc, erschoepft FROM start_budgets WHERE zweck = $z";
        command.Parameters.AddWithValue("$z", zweck);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            return (0, null, false);
        return (reader.GetInt32(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt32(2) != 0);
    }

    /// <summary>Vermerkt einen Startfehlschlag mit exponentiellem Backoff (B4).</summary>
    public void RecordStartFehlschlag(string zweck, int maxFehlschlaege, TimeSpan backoffBasis)
    {
        var (fehlschlaege, _, _) = GetStartBudget(zweck);
        var neu = fehlschlaege + 1;
        var erschoepft = neu >= maxFehlschlaege ? 1 : 0;
        var backoffSekunden = backoffBasis.TotalSeconds * Math.Pow(2, Math.Min(neu - 1, 6));
        var naechster = DateTimeOffset.UtcNow.AddSeconds(backoffSekunden).ToString("O");
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO start_budgets (zweck, fehlschlaege, naechster_versuch_utc, erschoepft) VALUES ($z, $f, $n, $e)
            ON CONFLICT(zweck) DO UPDATE SET fehlschlaege = $f, naechster_versuch_utc = $n, erschoepft = $e
            """;
        command.Parameters.AddWithValue("$z", zweck);
        command.Parameters.AddWithValue("$f", neu);
        command.Parameters.AddWithValue("$n", naechster);
        command.Parameters.AddWithValue("$e", erschoepft);
        command.ExecuteNonQuery();
    }

    /// <summary>Setzt das Startbudget nach erfolgreichem Start zurück (B4).</summary>
    public void ResetStartBudget(string zweck)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO start_budgets (zweck, fehlschlaege, naechster_versuch_utc, erschoepft) VALUES ($z, 0, NULL, 0)
            ON CONFLICT(zweck) DO UPDATE SET fehlschlaege = 0, naechster_versuch_utc = NULL, erschoepft = 0
            """;
        command.Parameters.AddWithValue("$z", zweck);
        command.ExecuteNonQuery();
    }
}
