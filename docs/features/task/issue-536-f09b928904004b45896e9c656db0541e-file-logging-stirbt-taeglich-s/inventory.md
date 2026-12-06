# Bestandsaufnahme: Datei-Logging bleibt bei Größenlimit stehen (Issue 536)

Bestandsaufnahme der Serilog-Datei-Logging-Konfiguration der WPF-Anwendung (`Softwareschmiede.App`), der eingesetzten Serilog-/EF-Core-Versionen, der vorhandenen Logging-Tests und der Dokumentationsstellen, bezogen auf die Anforderung in [requirement.md](requirement.md).

## Zusammenfassung

- Die gesamte Serilog-Konfiguration ist hartcodiert an **einer** zentralen Stelle: `App.OnStartup` in `src/Softwareschmiede.App/App.xaml.cs` (Zeilen 42–52). Es gibt keine `appsettings.json` im App-Projekt und keine zweite `LoggerConfiguration` im Produktivcode.
- Der File-Sink schreibt nach `logs\softwareschmiede-.log` mit `RollingInterval.Day` und `retainedFileCountLimit: 14`. **`fileSizeLimitBytes` und `rollOnFileSizeLimit` sind nicht gesetzt** — es gilt der Serilog-Default (1 GiB Limit, keine Rollierung bei Limit) — der in der Anforderung beschriebene stille Logstopp ist damit im Istzustand strukturell vorhanden.
- **Es existiert kein `MinimumLevel.Override`** — weder für `Microsoft.EntityFrameworkCore.Database.Command` noch für andere Namespaces. EF-Core-`Executed DbCommand`-Meldungen laufen über `UseSerilog()`/`ILogger<T>` ungefiltert auf `Information`-Level in die Logdatei.
- Versionen: `Serilog` 4.4.0 (transitiv), `Serilog.Sinks.File` 7.0.0, `Serilog.Sinks.Console` 6.1.1, `Serilog.Extensions.Hosting` 11.0.0, `Microsoft.EntityFrameworkCore`/`Microsoft.Extensions.Logging` je 11.0.0, .NET SDK 11.0.100 (net11.0 / net11.0-windows).
- Vorhandene Tests zum Logging: `AppTests` (drei Unit-Tests der globalen Exception-Handler, nutzen einen eigenen In-Memory-Sink) und `AppStartupLogInspector` + `AppStartupLogInspectorTests` (Hilfsklasse der E2E-Infrastruktur zum Lesen der Logdateien, sechs Unit-Tests gegen synthetische Dateien). **Kein Test** prüft Rollierung, Größenlimit, Retention oder EF-Core-Logfilterung.
- Dokumentation: `docs/help/stabilitaet/*` beschreibt die Logdatei als zentrale Diagnosequelle mit „täglich rollierend, 14 Tage Aufbewahrung"; eine Anleitung zum (De)Aktivieren von EF-Core-Command-Logs existiert nicht.

Test-Ausgangszustand: Regulärer Testlauf (`Category!=OsInterface`) mit **2979 erfolgreichen, 1 fehlgeschlagenem und 3 übersprungenen** Tests; der eine Fehlschlag (`PseudoConsoleSessionTests.RebuildBufferFromReplay_SetsBufferstateReStore`, zeitsensitives Wait-Timeout) ist im isolierten Wiederholungslauf bestanden worden und damit als bereits vorhandener, instabiler Fehler nachgewiesen. Integrationstests (445/445) und StatusServer-Tests (184/184) laufen fehlerfrei durch. Die OS-Interface-/E2E-Lane wurde nicht ausgeführt (Umgebungseinschränkung der Sandbox, siehe tests.md). Details und Nachweise in [inventory/tests.md](inventory/tests.md).

## Details

- [Logik / Logging-Konfiguration](inventory/logic.md) — Serilog-Konfiguration in `App.xaml.cs`, Paketversionen, Konfigurationsdateien, Dokumentationsstellen
- [Tests](inventory/tests.md) — Test-Ausgangszustand, bestehende Logging-Tests und Hilfsmethoden

Nicht angelegt (keine relevanten Funde):
- `models.md` — Die Anforderung betrifft keine Datenmodellklassen (`LogEntry`/`LogService` sind fachliche Protokolle in der Datenbank, kein Datei-Logging; in `logic.md` als Logaufkommen-Quelle erwähnt).
- `enums.md` — Keine betroffenen Enums; `RollingInterval` ist ein Serilog-externer Enum, kein Projekt-Enum.
- `interfaces.md` — Keine betroffenen Interfaces; die Konfiguration erfolgt ohne projekteigene Abstraktion direkt über die Serilog-API.
- `querschnitt.md` — Keine projektweite Konventionsänderung: die Logging-Konfiguration ist zentral an genau einer Stelle (`App.xaml.cs`) definiert; es gibt keine verteilten Verwendungsstellen des betroffenen Musters.
