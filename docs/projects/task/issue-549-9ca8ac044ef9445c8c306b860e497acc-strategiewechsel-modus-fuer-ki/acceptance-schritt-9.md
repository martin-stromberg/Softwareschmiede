# Abnahmeprüfung – Entwicklungsschritt 9

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

Keine.

## Hinweise

### Prüfumfang und Methode

Geprüft wurden der vollständige Schritt-9-Abschnitt der `project-plan.md` inklusive aller Akzeptanzkriterien, `inventory/app-contract-decisions.md`, die Groben Vorgehensentscheidungen (Punkte 12–16 der Planpräambel), die konsolidierte Matrix `haertungs-und-abnahmematrix-schritt-9.md` sowie der vollständige Diff `task/...-strategiewechsel-modus-fuer-ki...HEAD` (3 Commits, 61 Dateien, +4207/−40). Eigene Sichtprüfung aller 7 Evidence-Screenshots. Keine Builds/Tests ausgeführt (auftragsgemäß); die Ausführungsnachweise beruhen auf `test-results.md`, dessen Plausibilität ich anhand unabhängiger Artefakte verifiziert habe.

### Retention (Akzeptanzkriterium 3) — erfüllt

- Die Fristen sind **nicht** improvisiert: Punkt 15 der verbindlichen Vorgehensentscheidungen und Offener Punkt 8 der Planfassung legen exakt 90/30/30 Tage bzw. Session-Ende/7 Tage fest. Die Implementierung trifft diese Werte exakt: `OrchestrationRetentionService.cs` Zeilen 21–27 (`AuditRetention = 90d`, `CompletedEventRetention = 30d`, `OrphanedSessionRetention = 7d`), serverseitig `GitHubWebhookDeliveryRetentionService.cs` Zeile 16 (30 Tage, exklusiver Stichtag).
- Aktive Sessions/Hosts geschützt: `IsOrphaned` (Zeilen 220–235) prüft sowohl den Laufzeit-Host (`GetRuntimeSnapshot`) als auch die persistierte `OrchestrationSessionId`. Testbelegt ist der durable Referenzschutz (`RunOnce_DeletesOnlyOrphanedCopilotHomeOlderThanSevenDays`: Verzeichnis mit persistierter SessionId bleibt trotz 10 Tage Alter erhalten, verwaiste 8-Tage-Reste werden gelöscht, 6-Tage-Reste bleiben). Einschränkung: Der Runtime-Snapshot-Zweig selbst ist nicht direkt testbelegt — fachlich unerheblich, weil ein aktiver Host zwingend eine persistierte SessionId impliziert (Session-Start persistiert über `ProjectOrchestrationService`), der Zweig also reine Tiefenverteidigung ist. Hinweis, keine Abweichung.
- Mengenbasiert und fehlerisoliert: `ExecuteDeleteAsync`/`ExecuteUpdateAsync` statt materialisierter Löschung; die drei Datenarten sind einzeln try/catch-isoliert, die Projektiteration in `TryCleanupCompletedEventsAsync` zusätzlich je Projekt fehlerisoliert — einzelne Fehler blockieren weder andere Kategorien noch den nächsten Lauf (Code gelesen, Zeilen 94–180).
- Serverseitige Webhook-Retention scrubbt nachweislich nur `RawPayload` auf `Array.Empty<byte>`; Delivery-ID, `PayloadSha256`, Metadaten bleiben — Test `CleanupRetainedScrubsOnlyExpiredRawPayloadsAndKeepsDedupMetadata` prüft exakt das inklusive exklusiver 30-Tage-Grenze und Idempotenz des Laufs.
- Datenwachstum: Matrix-Abschnitt 5 ordnet die Payload-/Batchgrenzen (256 KiB/32 Ereignisse/1 MiB/64 KiB) konkreten Tests zu; Stichprobe `McpToolContract`/`list_project_events`-Paging (50/100) in der Hilfe verifiziert.

### Retentionfester Neuverarbeitungsschutz — erfüllt, Grenzfälle testbelegt

- Marker-Entität `ProjectOrchestrationProcessedEventMarker.cs` ist inhaltsfrei: nur `ProjectId`, `EventKey`, `DeliveryId`, `ServerSequence`, `IngestedUtc` — keine Payload-/Titel-/Login-Felder; der Test `IngestAndRetention_KeepProcessedEventMarkerWithoutPayload` verifiziert zusätzlich per Reflexion, dass kein Property-Name „Payload" enthält.
- Atomare Marker-Schreibung mit der durable Aufnahme in `ProjectOrchestrationEventStore.IngestAsync` (Diff, Zeilen +98–120) — die Marke entsteht in derselben Transaktion wie die Ereigniszeile, nicht nachträglich.
- Backfill-Migration `20261213154732_AddOrchestrationRetentionMarkers.cs`: `INSERT OR IGNORE` aus allen Bestands-`ProjectOrchestrationEvents`; der Migrationstest fährt eine echte SQLite-Datenbank zunächst auf die Vormigration `20261213141534` zurück, seedet eine Altzeile mit Payload, migriert weiter und prüft Feldgleichheit inklusive GUID-Erzeugung. Das ist ein echter Altbestandstest, kein Leerlauf.
- Grenzfälle wirklich getestet: `IngestAsync_ShouldNotReprocess_WhenOnlyRetentionSafeSmartMarkerRemains` (klassisch: keine WorkItems, keine IncomingEvents, `ReadIssueAsync` wird nie aufgerufen) **und** die Gegenprobe `IngestAsync_ShouldProcessNormally_WhenEventWasNotSmartIngested` (nie-verarbeitete Ereignisse werden nicht unterdrückt — genau die geforderte Nachverarbeitbarkeit), plus smart-seitig `IngestAsync_ShouldCompleteIdempotently_WhenOnlyRetentionMarkerRemains` (idempotente Transportbestätigung ohne erneute Aufnahme, ohne neue Auditwirkung). Die Marker-Abfrage in `SmartOrchestrationIngestionService` null-sichert die DeliveryId (`normalized.DeliveryId != null && ...`).

### Recovery-Endszenarien — erfüllt

Matrix-Abschnitt 2 ordnet 18 Recovery-Szenarien konkrete Tests zu. Stichproben verifiziert: `Session_ShouldRespectPause_AndDeliverBundledAfterwards` und `IngestedEvents_SurviveRestart_WithUnmodifiedPayload` existieren in den benannten Testdateien; alle Szenarien (Neustart, nicht ladbar/korrupt, Absturz im Turn, Server-Ausfall, widerrufenes Token, Plugin-Verfall, Pause, Drain, Rückkehr-Doppelschutz, Reconciliation-Rate-Limit) laufen auf denselben Mechanismus hinaus: durable Vorhaltung + `session/load`/kontrollierter Neuaufbau + Requeue mit Recovery-Hinweis. „Sehr langer Rückstau" und „unzustellbare Session" sind über die Marker-Idempotenz bzw. den generischen Requeue-Pfad abgedeckt; „beschädigtes COPILOT_HOME" über den nicht-ladbaren-Session-Pfad (kontrollierter Neuaufbau mit Wiederherstellungs-Prompt). Update mit laufender Orchestrierung = Anwendungsneustart-Pfad (derselbe Mechanismus, plangemäß).

### Mischstände/Upgrade — erfüllt, mit einer indirekten Teilstrecke

Matrix-Abschnitt 3 deckt alte App/neuer Server (Legacy-Filterkompatibilität, Consumer-Trennung, Consumersequences-Backfill-Migration), Wire-Kompatibilität beider Richtungen (`Observation_LegacyJsonWithoutNormalizedEvent_Deserializes`, additive NormalizedEvent-Toleranz), ACP/MCP-Handshake-Mischstände und Versions-Fail-Closed ab. Die Richtung „neue App + alter Server" ist nicht als eigener Endpunkt-Test benannt, aber fachlich durch die Wire-Kompatibilitätstests abgedeckt: Ein alter Server ignoriert den additiven `eventContractVersion`-Parameter und liefert klassisches Format — genau das deserialisieren die `ScmEventWireCompatibilityTests` nachweislich fehlerfrei. Die Serverseite (`ScmWorkOrderEndpoints.cs` Zeilen 29–48) bestätigt das additive, rückwärtsverträgliche Vertragsdesign (`eventContractVersion >= Current` als Opt-in). Vertretbar, als Hinweis festgehalten.

### Nicht-Ziel-Abnahme — erfüllt, Tests aussagekräftig (mit Methodenhinweis)

`OrchestrationNonGoalArchitectureTests` prüfen drei negative Invarianten: (1) kein Session-Parameter/Session-Werkzeug im gesamten MCP-Vertrag außer `send_prompt` — vertragsbasiert, also stark; (2) keine öffentliche Load-/Attach-/Join-/Forward-Oberfläche und kein externer `sessionId`-Parameter an Host/Manager — reflexionsbasiert, belastbar; (3) kein Komprimierungs-/Zusammenfassungsbegriff im Orchestrierungspfad — quelltextbasierte Heuristik auf `*Orchestration*.cs`-Dateien. Methode (3) ist namensbasiert umgehbar (eine absichtlich anders benannte Datei entginge dem Scan), als Architektur-Regressionsschutz gegen gut gemeinte Erweiterungen aber aussagekräftig. Keine SCM-Schreiboperationen über den Vertrag hinaus und keine projektübergreifende Orchestrierung gefunden — der Werkzeugvertrag ist geschlossen enumeriert. Hinweis zur Heuristik, keine Abweichung.

### Manuelle Eingriffe (Regressionstest) — erfüllt

`WorkItemServiceTests.ManualCompleteAndDelete_RemainAvailable_WhenSmartProcessingModeIsSelected` setzt explizit den smarten Modus und belegt manuellen Abschluss (Status/ExecutionStatus `Completed`) und Löschung. Ergänzend testbelegt: Pausen-Respekt (`MutatingTools_PausedProject_RejectedAsPaused`), Bestätigungsfluss, Abschluss-Blocker bei offenen Todos. PR-Ablehnen bleibt dokumentiert manuelle SCM-Webaktion; kein MCP-Recht dafür vorhanden (durch den Nicht-Ziel-Vertragstest abgesichert).

### FlaUI-E2E final grün — Prüfvermerk aus Schritt 8 erfüllt, eigene Sichtprüfung durchgeführt

Ich habe alle 7 Screenshots selbst gelesen:

- `orch-01`: klassischer Modus zeigt korrekt **keine** Orchestrierungs-Kachel (nur „Aufgaben"-Bereich).
- `orch-02`/`orch-03`: Kachel mit Status „Aktiv", sichtbarer Session-ID `e2e-64f42c…`, Systemprompt-Verstärkung im chronologischen Verlauf („keinen menschlichen Gesprächspartner", „Stelle keine Rückfragen" — genau die vom Test assertierten Inhalte).
- `orch-04`: Zwischenprompt-Verlauf „[13.12.2026 18:11:08] zugestellt (Versuche: 1) ZWISCHENPROMPT-E2E-47c4cf" — belegt echte FIFO-Zustellung; Bytezähler „0 / 65536 Bytes" sichtbar.
- `orch-05`: Status „Pausiert" mit „vorgehaltene Ereignisse: 2" — deckt sich exakt mit den im Test während der Pause eingebrachten `e2e-event-pause-a/b`.
- `orch-06`: wieder „Aktiv" nach Resume; `orch-07`: Audit-Einsicht mit eingetragenem Freitextfilter `audit-tool-alpha` und „Audit filtern"-Aktion.
- Zeitstempel-Kohärenz unabhängig verifiziert: Dateimtimes 18:11:02–18:11:13 passen zu den im Bild sichtbaren In-App-Zeitstempeln (18:11:04/18:11:08) und zur dokumentierten Laufzeit von 17 s — konsistente, schwer fälschbare Beweiskette für einen realen Lauf in eingabefähiger Sitzung.

**64-KiB-Ablehnung:** In den Screenshots **nicht sichtbar** — kein Capture-Punkt zeigt den Ablehnungshinweis. Das ist jedoch ausreichend, weil der Nachweis nicht screenshot-, sondern ausführungsbasiert geführt wird: Der Test (`E2E_ProjectOrchestration.cs` Zeilen 76–91) assertiert hart „64 KiB" in `OrchestrationOperationMessage` über `WaitForTextValue` (timeout-werfend, also nicht still passierbar) plus Datenbank-Negativprobe (Zähler bleibt 1, kein persistierter übergroßer Eintrag). Der verbindliche Schritt-8-Prüfvermerk forderte den einmalig tatsächlich grünen Lauf **inklusive dieses Blocks** — da der Block zwingender Bestandteil der einzigen Testmethode ist und diese 1/1 grün lief, ist der Vermerk erfüllt. **Capture-Artefakt-Erklärung erneut bewertet:** Die schmalen vertikalen Farbreste am äußersten linken Bildrand sind in allen 7 Shots sichtbar, liegen erkennbar außerhalb/neben dem App-Fenster und überdecken keinerlei Orchestrierungsinhalt; alle prüfrelevanten UI-Bereiche sind unverdeckt lesbar. Die Erklärung (überlagernde Fremdfenster im Vollbild-Capture) ist plausibel und konsistent — kein UI-Defekt.

### Watermark-Testanomalie — Erklärung plausibel, Korrektur legitim

Eigenständig nachvollzogen: Der Test erzeugte drei fachlich verschiedene Ereignisse mit identischer `delivery-1`. Im realen Vertrag identifiziert eine GitHub-Delivery-ID genau eine Zustellung; der neue Marker-Abgleich in `SmartOrchestrationIngestionService` (DeliveryId-Teilbedingung) behandelte die Folgeaufträge daher korrekt als bereits bestätigte Transportzustellung — kein willkürliches Timingverhalten, sondern spezifikationskonformes Dedup-Verhalten gegen unrealistische Testdaten. Die Korrektur (eindeutige `delivery-seq-5/4/7` im Diff verifiziert) macht die Testdaten vertragsrealistisch, ohne die Assertions aufzuweichen — die Watermark-Monotonie wird weiterhin vollständig geprüft. Kein Wegdefinieren eines Flaky-Bugs.

### COPILOT_HOME-Löschung — erfüllt

`ProjectOrchestrationSessionHost.CompleteControlledCompletionAsync` gibt erst nach durablem Commit des Übergangs (SessionId verworfen, TransitionState zurückgesetzt) `true` zurück; nur dann läuft `DeleteSessionRootAfterControlledCompletion` (best effort, Fehler nur Warnung). Bei Persistenzfehler bleibt der Verzeichnisverweis konsistent und die 7-Tage-Retention ist die robuste Nachräumung. Ungewolltes Ende (Absturz): kein Löschpfad aktiv, da die SessionId persistiert bleibt und das Verzeichnis schützt. Kein Datenverlust-Szenario gefunden.

### Gesamtabnahme-Matrix — vollständig, indirekte Indexierung als Hinweis

Die Matrix ist nach Plan-Schritten/Recovery/Migration/Retention/Nicht-Zielen organisiert statt die 21 Issue-Akzeptanzkriterien wörtlich zu enumerieren. Ich habe die Vollständigkeit durch eigenen Abgleich mit `requirement.md` Abschnitt 6 geprüft: Jedes Issue-Kriterium ist über die Schrittkriterien und Matrix-Zeilen erreichbar — einschließlich der leicht versteckten („Ereignisse über die Schnittstelle abrufbar" → `list_project_events` im MCP-Vertrag, in Matrix-Abschnitt 5/Doku grenzenbelegt; „Systemprompt meldet fehlende Benutzerinteraktion" → E2E-Recording-Assertion „keinen menschlichen Gesprächspartner"). Die Zuordnung ist vollständig, aber indirekt; eine kriterienindizierte Matrix wäre für die Endabnahme einfacher prüfbar gewesen. Hinweis, keine Abweichung, da die plan- und issuekonforme Zuordnung faktisch besteht.

### Dokumentation — erfüllt

Neue Hilfeseite `docs/help/projekte/orchestrierung-betrieb.md` (65 Zeilen) beschreibt Lebenszyklus, manuelle Eingriffe, verbindliche Grenzen, alle vier Retentionarten mit exakten Fristen und die Nicht-Ziele explizit; Verlinkung aus `projekte/index.md` und README. `docs/RELEASE_NOTES.md` und `changes.log` enthalten deutsch- und englischsprachige Einträge zu Retention/Markern/manuellen Eingriffen; README und server/README aktualisiert; GitHub-App-Migrations- und Ereignisdoku in den Hilfedateien gepflegt.

### Review-Prozessabweichung (selbst-reviewender Agent) — prozessual akzeptabel

Die Abweichung ist transparent in `plan-check.md` und `review.md` deklariert (Umgebung ohne frische Subagenten). Die Selbst-Review-Qualität ist substanziell belegt: Vier echte Befunde wurden im Review gefunden und korrigiert — darunter eine Architekturverletzung (GitHub-Abhängigkeit im SCM-neutralen Schichtdienst, von einem bestehenden Architekturtest objektiv gefunden) und die fachlich nicht triviale durable-Commit-Kopplung der Verzeichnislöschung. Das ist kein Abhak-Review. Entscheidend: Die fachliche Endabnahme erfolgt durch diesen unabhängigen Prüfprozess, sodass das Selbstbewertungsrisiko der Implementierungsebene hier nicht auf die Abnahmeentscheidung durchschlägt. Prozesshinweis, keine Abweichung.

### Stichproben-Gesamtabnahme (3 nicht-Schritt-9-Kriterien des Original-Issues im finalen Code)

1. **„Die Ereignisse des Projekts können über die Kommunikationsschnittstelle abgerufen werden":** `list_project_events` ist im geschlossenen `McpToolContract` (Zeile 86) als nicht-mutierendes Vertragswerkzeug mit Paging vorhanden — erfüllt.
2. **„Sicherheitsschranke: blockiert zunächst, erst explizites Bestätigungs-Flag führt aus" (`OrchestrationMcpToolService.cs`):** `ConsumeConfirmationAsync` (Zeilen 443–484) erzwingt einmalige Verwendung (`ConsumedUtc`-Ablehnung), 5-Minuten-Verfall (`ConfirmationLifetime = 5 min`, Zeile 36), Session-/Projektbindung, Werkzeugbindung und **Payload-Hash-Gleichheit** — die Bestätigung gilt also nicht implizit und nicht für veränderte Aktionen; übertrifft die Issue-Forderung. Erfüllt.
3. **„Nur Ereignisse vom Repository-Owner, der GitHub-App oder GitHub-Automatisierungskonten":** `OrchestrationSenderPolicy` verifiziert Owner-Gleichheit über `sender.node_id == repository.owner.node_id` (Zeilen 66–70, knotenbasiert statt Anzeigename) plus versionierte Bot-Allowlist (`github-actions[bot]`, `app/github-actions` u. a.) — exakt die entschiedene autoritative Quelle. Erfüllt.

### Testausführungsnachweise (nicht eigenständig wiederholt — auftragsgemäß)

Die dokumentierten Zahlen (stabile Lane 3446/0/3, Integrationstests 474/0/0, StatusServer 292/0/0, Format Exit 0, FlaUI 1/1 in 17 s) wurden nicht eigenständig repliziert, aber an harten Artefakten verifiziert: die referenzierten Tests existieren allesamt im Quellcode (stichprobenartig an fünf Server-/App-Testklassen geprüft), die Screenshots tragen kohärente Zeitstempel, und der ConPTY-Sandbox-Skip sowie die drei Plattform-Skips sind projektregelkonform begründet und keine Orchestrierungsausfälle. Die Abhängigkeit von der Implementiererdokumentation ist bei Testzahlen unvermeidbar und wurde durch die unabhängigen Konsistenzprüfungen ausreichend abgesichert.
