# Übersetzte Anforderung: Datei-Logging bleibt bei Größenlimit stehen (Issue 536)

## Fachliche Zusammenfassung

Das produktive Datei-Logging der Anwendung verstummt still, sobald die aktuelle Logdatei das implizite Serilog-Größenlimit von 1 GiB erreicht, weil `rollOnFileSizeLimit` nicht gesetzt ist. Zusätzlich wird das Logaufkommen durch EF-Core-SQL-Commands auf `Information`-Level stark aufgebläht, sodass das Limit in lang laufenden produktiven Instanzen überhaupt erreicht wird. Das Logging soll so erweitert werden, dass es bei hoher Loglast dauerhaft verfügbar bleibt, die Logdateien handhabbar groß sind und weiterhin alle Warnungen und Fehler enthalten.

## Fachlicher Scope

- **Verarbeitungseinheit:** Die Serilog-Logging-Konfiguration der Anwendung beim Anwendungsstart (`src/Softwareschmiede.App/App.xaml.cs`), konkret der File-Sink und die Minimum-Level-Overrides pro Log-Namespace.
- **Auslösende Ereignisse:** Systemereignis — jede von der Anwendung oder von EF Core erzeugte Logmeldung während des gesamten Anwendungslaufs; kritisch wird das Verhalten beim Erreichen des Datei-Größenlimits des File-Sinks.
- **Erwartete Wirkung:**
  - Nach Erreichen des Datei-Größenlimits entsteht eine neue, rollierte Logdatei; das Logging läuft ohne Unterbrechung weiter (kein stiller Logstopp).
  - EF-Core-`Executed DbCommand`-Meldungen erscheinen im Standard-Log nicht mehr auf `Information`-Level; Warnungen und Fehler von EF Core sowie alle übrigen fachlich relevanten Logmeldungen bleiben sichtbar.
  - Das `logs`-Verzeichnis wächst nicht unbegrenzt; die Retention (Anzahl aufbewahrter Dateien / Gesamtbelegung) ist nachvollziehbar und gilt auch bei mehreren größenbedingten Rollierungen pro Tag.
  - Es ist dokumentiert oder konfigurierbar, wie detaillierte EF-Core-Command-Logs für eine gezielte Diagnose vorübergehend aktiviert werden können.
- **Umgang mit fehlenden Objekten:** Keine zusätzlichen fachlichen Objekte erforderlich; das `logs`-Verzeichnis wird wie bisher vom Sink selbst erzeugt.
- **Scope-Ausschlüsse:**
  - Keine Änderung am allgemeinen Minimum-Level `Information` für die übrige Anwendung.
  - Kein Eingriff in andere Sinks (falls vorhanden) — die Anforderung betrifft den File-Sink.
  - Keine vollständige Unterdrückung von EF-Core-Meldungen — nur die Rauschreduktion der `Information`-SQL-Command-Meldungen.
  - Rückwirkende Wiederherstellung verlorener Logdaten des Beobachtungsfalls vom 01.12. ist nicht Teil des Scopes.

## Betroffene Klassen und Komponenten

- `src/Softwareschmiede.App/App.xaml.cs` — zentrale Serilog-Konfiguration (File-Sink-Parameter, Minimum-Level-Overrides)
- Serilog-File-Sink-Konfiguration: `rollingInterval: RollingInterval.Day` (bestehend), `retainedFileCountLimit: 14` (bestehend), neu/explizit: `fileSizeLimitBytes`, `rollOnFileSizeLimit: true`
- Neue Minimum-Level-Override-Konfiguration für `Microsoft.EntityFrameworkCore.Database.Command` (bevorzugt, möglichst eng) — alternativ `Microsoft.EntityFrameworkCore`, sofern bewusst entschieden
- `appsettings*.json` bzw. anwendungsbezogene Konfigurationsdateien — falls die Steuerung konfigurierbar ausgeführt wird statt hartcodiert
- Dokumentation (z. B. unter `docs/` bzw. `docs/help/`) — Beschreibung, wie EF-Core-Command-Logging für Diagnosezwecke aktiviert werden kann
- Tests: automatisierter oder dokumentierter manueller Test mit klein gesetztem `fileSizeLimitBytes`, der das Rollieren statt des Logstopps nachweist

## Implementierungsansatz

- Erweiterung der bestehenden Serilog-Konfiguration in `App.xaml.cs`; keine neue Klasse zwingend erforderlich (Konfigurationsänderung an einem bestehenden Erweiterungspunkt).
- Setzen von `rollOnFileSizeLimit: true` und eines explizit gewählten `fileSizeLimitBytes` (zu prüfen: Beibehaltung des bisherigen impliziten 1-GiB-Limits vs. Reduktion auf ca. 100–200 MB pro Datei).
- Hinzufügen eines `MinimumLevel.Override` für `Microsoft.EntityFrameworkCore.Database.Command` (z. B. auf `Warning`), sodass SQL-Command-Meldungen auf `Information` nicht mehr geschrieben werden, Warnungen/Fehler aber weiterhin erscheinen.
- Implementierungsbegleitend ist zu verifizieren, wie sich `retainedFileCountLimit` in der eingesetzten Serilog-Version verhält, wenn zusätzlich zur Tagesrollierung mehrere größenbedingte Dateien pro Tag entstehen; ggf. Retention-Konzept daran ausrichten.
- Optional: Konfigurierbarkeit des EF-Core-Log-Levels über die Anwendungskonfiguration (Feature-Schalter) statt reiner Hardcodierung — Entscheidung gehört zu den offenen Fragen.
- Abhängigkeiten: `UseSerilog()` am Host (bestehend); Microsoft-Logging-Integration, über die EF-Core-Meldungen in den Serilog-File-Sink laufen (bestehend).

## Konfiguration

- Die Größen- und Retentionstrategie (`fileSizeLimitBytes`, `retainedFileCountLimit` bzw. Gesamt-Retention) soll explizit festgelegt werden; eine Konfigurierbarkeit über Anwendungseinstellungen ist denkbar, aber nicht zwingend gefordert.
- Für Diagnosefälle muss zumindest dokumentiert sein, wie der EF-Core-Command-Override vorübergehend gelockert werden kann; optional ist dies per Konfiguration/Feature-Schalter steuerbar (offene Entscheidung).

## Offene Fragen

- Ist das Datum des Beobachtungsfalls korrekt (`01.12.2025`), oder war `01.12.2026` gemeint?
- Welche maximale Größe pro Logdatei und welche maximale Gesamtbelegung des `logs`-Verzeichnisses sind gewünscht (implizites 1 GiB beibehalten oder z. B. auf 100–200 MB reduzieren)?
- Wie verhält sich `retainedFileCountLimit` in der eingesetzten Serilog-Version, wenn zusätzlich zur Tagesrollierung mehrere größenbedingte Dateien pro Tag entstehen? (implementierungsbegleitend zu verifizieren)
- Soll die EF-Core-Protokollierung nur global reduziert oder zusätzlich per Konfiguration/Feature-Schalter steuerbar sein?
- Sind neben EF Core weitere sehr gesprächige Kategorien betroffen, die ebenfalls aus dem Standard-`Information`-Log herausgenommen werden sollten?
- Gibt es für den beobachteten Produktivfall noch konkrete Dateigrößen, Zeitstempel oder erste/letzte Logzeilen, die als Nachweis ergänzt werden können?
- Override nur für `Microsoft.EntityFrameworkCore.Database.Command` (bevorzugt) oder für ganz `Microsoft.EntityFrameworkCore` — finale Entscheidung bei der Umsetzung.

## Akzeptanzkriterien (aus der Anforderung übernommen)

- Eine über längere Zeit bzw. über mindestens ein Datei-Größenlimit hinaus laufende Instanz schreibt weiterhin Logeinträge; nach Erreichen des Limits entsteht eine neue bzw. rollierte Datei statt eines stillen Logstopps.
- Das Verhalten ist mit einem kleinen, testweise gesetzten Größenlimit reproduzierbar und durch einen automatisierten oder dokumentierten manuellen Test nachgewiesen.
- EF-Core-`Executed DbCommand`-Meldungen erscheinen im Standard-Log nicht mehr auf `Information`-Level.
- EF-Core-Warnungen und -Fehler bleiben weiterhin sichtbar.
- Das `logs`-Verzeichnis wächst nicht unbegrenzt; die gewählte Retention ist auch bei mehreren Rollierungen pro Tag nachvollziehbar.
- Die Dokumentation oder Konfiguration beschreibt, wie detaillierte EF-Core-Command-Logs für eine gezielte Diagnose vorübergehend aktiviert werden können.
