# Bestandsaufnahme: SCM-Austausch — Rückkanal für Parse-/Schemafehler an CLI-Antwortdateien

Analysiert wurde der lokale SCM-Antwortkanal (`ScmEventExchangeProtocol`, `ScmEventOrchestrator`, `ScmIncomingEvent`) bezogen auf die Anforderung aus GitHub-Issue #522: strukturierte Fehler-Rückmeldung ins Versuchsverzeichnis bei stabil abgelegten, aber ungültigen CLI-Antwortdateien (`accepted.json`, `actions/{actionId}.json`, `complete.json`).

## Zusammenfassung

- Der komplette Austauschkreis existiert bereits: `ScmEventExchangeProtocol` legt unter `.softwareschmiede-scm-exchange/{cliRunId}/{attemptId}/` einen Versuch mit den Unterverzeichnissen `actions/`, `results/` und `screenshots/` an, liest die drei Antwortdateien über eine Zwei-Lese-Stabilitätsprüfung (`ReadStableAsync<T>`) und schreibt Ergebnisse atomar (`WriteResultAsync`: `.tmp`-Datei + `File.Move` + `EnsureSafePath`).
- **Fehlerbehandlung heute:** `ReadAsync` fängt jede `IOException`/`UnauthorizedAccessException`/`JsonException`/`ArgumentException` des gesamten Reads und legt die Ausnahmemeldung als einzelnen String in `ScmExchangeMessages.Diagnostic` ab. Beide Abgleichspfade (`ReconcileAttemptAsync` Zeile 622–626, `ReconcilePreparationAttemptAsync` Zeile 1009–1013) überführen das Ereignis bei gesetztem `Diagnostic` sofort in `VerarbeitungUngeklärt` mit der Meldung als `Reason` — ohne Rückmeldung an die CLI und ohne Korrekturmöglichkeit im selben Versuch.
- **Eine Fehler-Rückmeldedatei existiert nicht.** Der naheliegendste existierende Mechanismus ist `results/{actionId}.json` (`ScmExchangeActionResult` mit `Success`/`Error`), der aber zwingend eine `ActionId` benötigt und damit `accepted.json`/`complete.json` nicht abdeckt.
- **Ein Korrekturrunden-Zähler existiert weder** am `ScmIncomingEvent` noch im Kanal; `ScmIncomingEvent.Attempts` zählt Zustellversuche (wird nur bei `PrepareAsync` erhöht) und ist dafür nicht vorgesehen.
- **Der Prompt** (`BuildPrompt`, `instruction`-Feld) dokumentiert heute Annahme/Aktionen/Abschluss/Attachments — keinen Fehlerbeobachtungs-Rückkanal.
- **Konfiguration:** `ScmEventOptions` enthält `PollInterval`, `AcceptanceTimeout`, `CompletionTimeout` (Sektion `ScmEvents`, Bindung in `App.xaml.cs:223`); eine Grenze für Korrekturrunden fehlt.
- **Ausgeschlossene Pfade sind im Code bereits separiert:** Host-Integritätsfehler (verändertes `request.json`, ACL-Verletzungen via `VerifyPrivateDirectory`, Fremdbelegung, `MaximumMessageBytes`, >128 Aktionsdateien) erzeugen dieselbe `Diagnostic`-Meldung wie korrigierbare Parse-Fehler — eine Trennung „korrigierbar vs. nicht korrigierbar" existiert im Code noch nicht und muss neu eingeführt werden.
- **Statuswerte:** `ScmIncomingEventStatus` ist eine Konstanten-Klasse (kein Enum) mit zehn Literalen; `Wartend` ist **nicht** in `NonBlocking` enthalten und würde Folgeereignisse derselben Aufgabe blockieren.

**Test-Ausgangszustand:** Alle drei projektüblichen stabilen Testlanes laufen fehlerfrei — `Softwareschmiede.Tests` 2967 bestanden / 3 übersprungen (OS-bedingte Skips), `Softwareschmiede.IntegrationTests` 440 bestanden, `Softwareschmiede.StatusServer.Tests` 184 bestanden; 0 Fehlschläge. Die `Category=OsInterface`-Lane wurde entsprechend der Projektregeln separat ausgelassen. Nachweis und Details: [Tests](inventory/tests.md).

## Details

- [Datenmodell](inventory/models.md) — `ScmIncomingEvent`, Wire-Records (`ScmExchange*`), `ScmEventOptions`
- [Logik](inventory/logic.md) — `ScmEventExchangeProtocol`, `ScmEventOrchestrator`, `ScmEventExchangeService`, `ScmEventOutbox`, `ScmExchangeAttachmentsConverter`
- [Enums](inventory/enums.md) — `ScmIncomingEventStatus` (Konstanten-Klasse mit Freigabelisten)
- [Interfaces](inventory/interfaces.md) — `IScmPromptSessionAdapter`, `IScmEventResponder` (Kanalberührungspunkte)
- [Tests](inventory/tests.md) — Test-Ausgangszustand, betroffene Testklassen und Hilfsmethoden
