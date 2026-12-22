# Produktivincident 2026-12-22 — WAL-Übergang bricht Anwendungsstart nach Update

## Ablauf (rekonstruiert aus Logs)
- 15:41:31 Update-Mechanismus beendet alte Instanz (60 CLI-Sessions hart abgebrochen, ExitCode -1); 15:41:33 startet neue Version rc.17 → FTL: `SQLite Error 8: attempt to write a readonly database` in `SqliteHardeningConnectionInterceptor.ApplyWalOnce` während `MigrateAsync`
- Gleicher Fehler bei Neustarts 15:45:14 und 15:47:38 — jeweils wenige Minuten nach den Shutdown-Beginn-Meldungen (15:42:26 / 15:44:16), d. h. die alte Instanz war noch im mehrminütigen Shutdown (60 CLI-Sessions!)
- 15:51:23 Start gelingt: beide Migrationen (`20261220190810`, `20261222062838`) angewendet; 15:51:50 zweiter Start: „already up to date" — Instanz seitdem stabil
- Zusätzlich externe Hilfe: journal_mode=WAL wurde um ~15:50 extern per Python erfolgreich gesetzt (die Datei war nie physisch readonly) — Anteil am Erfolg nicht eindeutig zuzuordnen, aber plausibel beschleunigend

## Root Causes (gestuft)
1. **Designfehler Interceptor (behoben in PR #590):** Pragma-Fehlschlag wurde fatal statt toleriert+retried; WAL ist Optimierung, keine Korrektheitsbedingung
2. **Update-Mechanismus wartet nicht auf vollständigen Prozess-Exit** vor dem Neustart — bei großen Session-Beständen dauert der Shutdown minutenlang; die neue Instanz greift auf die noch gehaltene zentrale Datenbank zu. **Eigenständiger Befund, nicht in diesem Projekt zu beheben (Scope), aber registriert**
3. Beobachtung: Die zentrale Custom-Datenbank (10,4 GB) wird von mehreren Installationen geteilt — Mehrinstanzen-Betrieb auf derselben Datei war nicht der Härtungs-Designfall

## Verifikationsfehler im Incident-Prozess (ehrlich dokumentiert)
- Agenten-Prozessprüfung filterte auf `Softwareschmiede.App.exe`; die Exe heißt `Softwareschmiede.exe` — falsches „keine Instanz läuft"
- Erste Multi-Prozess-Hypothese vorschnell als widerlegt erklärt (Einzelprozess-Fehler bei 15:45/47), tatsächlich war die alte Instanz zu diesen Zeitpunkten noch nicht vollständig beendet — Konsistenzprüfung mit Shutdown-Zeitstempeln unterblieb zunächst

## Konsequenzen
- Hotfix PR #590 in CI
- Regressionstest `SqliteHardeningWalConcurrencyTests` im Hotfix
- Update-Mechanismus-Befund in `pending-verification.md` registrieren
