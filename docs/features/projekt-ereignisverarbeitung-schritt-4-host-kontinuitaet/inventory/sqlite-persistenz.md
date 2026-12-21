# Ist-Stand: SQLite-Persistenz und Locking

## Produktive Konfiguration

`src/Softwareschmiede.App/App.xaml.cs:295`:
```csharp
services.AddDbContext<SoftwareschmiedeDbContext>(options =>
{
    options.UseSqlite($"Data Source={dbPath}");
    ...
});
```
Kein Busy-Timeout (SQLite-Default: 0 ms — sofortiger `SQLITE_BUSY`), kein WAL
(SQLite-Default: journal_mode=delete — exklusives Schreiben sperrt auch Leser zeitweise),
keine Retry-Execution-Strategy.

## Konkurrenzsituation

Die smarte Orchestrierung erzeugt echte Schreibkonkurrenz auf derselben Datenbankdatei:
- Host-Zustellschleifen mehrerer Projekte (Transcript, Audit, Batch-Status, Eventstore),
- interner MCP-Server (quittiert/liest nebenläufig in eigenen Scopes),
- Pull-Dienste (`ScmSmartWorkOrderPullService`) ingestieren minütlich,
- UI-Lese-/Schreibzugriffe (Projektansicht, Einstellungen).

SQLite im Delete-Journal erlaubt genau einen Writer; ohne busy_timeout endet jede
Überschneidung sofort mit `SqliteException: database is locked` statt nach wenigen
Millisekunden erfolgreich zu sein. Diese Fehler treten endogen in der Testsuite auf
(flaky `database is locked` in Orchestrierungstests) und sind als Verstärker des stillen
Host-Tods identifiziert (Cleanup-Pfad schreibt Transcript/Audit genau dann, wenn die
Konkurrenz hoch ist).

## Härtungsoptionen (Microsoft.Data.Sqlite / EF Core)

1. **Busy-Timeout:** Verbindungszeichenfolgen-Schlüssel `Default Timeout` (Sekunden) —
   Microsoft.Data.Sqlite setzt damit beim Öffnen `sqlite3_busy_timeout`. Gleichwertig
   `PRAGMA busy_timeout` je Verbindung.
2. **WAL:** `PRAGMA journal_mode=WAL` — persistent in der Datenbankdatei, einmalig je
   Datenbank zu setzen (nicht je Verbindung nötig). Leser blockieren Writer nicht mehr und
   umgekehrt; deutlich weniger `SQLITE_BUSY` unter gemischter Last.
3. **Retry:** EF Core besitzt für SQLite keine eingebaute Resilienz-Execution-Strategy;
   Busy-Timeout + WAL ist die im AK genannte gleichwertige Härtung („Busy-Timeout/WAL/Retry
   oder gleichwertig" — die Oder-Verknüpfung erlaubt die Kombination ohne Retry).

## Test-Kontexte

`OrchestrationSessionHarness` (`src/Softwareschmiede.Tests/Infrastructure/Orchestration/`)
und viele weitere Test-Contexts öffnen SQLite ebenfalls schlicht — für AK1-Nachweis
(„in den Tests nicht mehr") muss die Härtung zentral greifen, nicht nur in der App:
Kandidat ist eine gemeinsame Verbindungszeichenfolgen-/Härtungsfunktion in
`Softwareschmiede.Infrastructure.Data`, die Produktiv- und Testcode nutzen, plus WAL beim
Migrationspfad (`Database.Migrate()`-Aufrufer) — WAL ist persistent, die Migration ist der
natürliche einmalige Setzpunkt je Datenbank.
