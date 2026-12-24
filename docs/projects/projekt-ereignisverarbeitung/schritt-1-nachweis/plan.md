# Umsetzungsplan: Per-Projekt-Schalter für die smarte Orchestrierung

Basis: `requirement.md`, `inventory.md` inkl. Detaildokumente. Basisbranch für Diffs: `projekt-ereignisverarbeitung`.

## Scope-Klärung

- **Verarbeitungseinheit:** Ein Projekt (`Project`) mit zugeordneten Git-Repositories; gefiltert wird je eingehendem smartem SCM-Arbeitsauftrag an der Ingestion.
- **Auslösende Ereignisse:** Nutzeraktion (Umschalten in der Projekt-Detailansicht) und Systemereignis (eingehender smarter Arbeitsauftrag im Pull-Dienst).
- **Erwartete Wirkung:** Deaktiviertes Projekt: keine durable Aufnahme, keine Orchestrierung, kein Aufgabenstart; nachvollziehbarer Audit-Vermerk; transportseitiger Abschluss ohne Endlosschleife. Aktiviertes Projekt: unverändertes Verhalten. Schalterwechsel wirkt ohne App-Neustart.
- **Umgang mit fehlenden Objekten:** Das Schalterfeld ist ein persistiertes Pflichtfeld mit Datenbank-Default `false` — es kann nicht fehlen; Bestandsprojekte erhalten durch die Migration `false` (deaktiviert), Neuprojekte durch den CLR-Default (kein Setzen in `ProjectService.CreateAsync` nötig).
- **Scope-Ausschlüsse:**
  - Die endgültige transportseitige Endbehandlung abgelehnter Ereignisse (Zusammenhang mit dem `NotApplicable`-Endverhalten) wird erst in Schritt 5 des Gesamtprojekts konsistent geklärt; dieser Schritt nutzt den Präzedenzfall `PolicyRejected` (Audit + `Completed` ohne Retry). — Status: **bestätigt** (verbindlich in der Schrittbeschreibung festgelegt)
  - ~~Bereits vor dem Deaktivieren durable aufgenommene, noch nicht zugestellte Ereignisse werden nicht rückwirkend verworfen oder zurückgehalten; der Schalter wirkt als Ingestion-Filter auf neue eingehende Ereignisse.~~ — Status: **überstimmt durch Anwenderentscheidung 2026-12-20** (Abnahme-getrieben): Der Schalter wirkt vollständig downstream — keine Batch-Bildung/Zustellung (Gate vor `CreateDeliveryBatchAsync`), kein Hoststart/Wecken für deaktivierte Projekte (`NotifyEventIngestedAsync`, `ResumeProjectIngestAsync`), kein Rescan/keine Neustart-Wiederherstellung (`RunPendingWorkRescanAsync`, `RestoreSessionsAsync` — Ausnahme: kontrollierter Teardown `completingProjectIds` beim Moduswechsel). Deaktivieren = Pausieren der gesamten Projekt-Orchestrierung: durable Ereignisse bleiben erhalten, Fortsetzung bei Reaktivierung ohne Neustart (`NotifyProjectReactivatedAsync`); laufende Turns werden nie hart abgebrochen; Zwischenprompts bleiben als Anwenderaktion zustellbar. Die projektbezogene Pause (`OrchestrationPaused`) bleibt davon unberührt als eigenständiges, feineres Mittel.
  - Der Schalter ist im UI nur im Orchestrierungsbereich der Projekt-Detailansicht erreichbar, der wie bisher ausschließlich im globalen Smart-Modus sichtbar ist. Ein Vorab-Aktivieren im klassischen Modus über die UI ist nicht möglich (der Schalter hat dort keine Wirkung, da ohnehin keine smarte Verarbeitung läuft). — Status: **bestätigt** (konservative Scope-Entscheidung gemäß Auftragsdelegation; zur Nachbestätigung an den Anwender im Abschlussbericht)

## Designentscheidungen

0. **Deterministischer Schutz auf MCP-Ebene (nachgetragen aus der finalen Iteration, begründet durch review-code-Befund):** Das Vertragswerkzeug `list_project_events` — der einzige Kanal, über den der Orchestrierer Ereignisse außerhalb von Batchprompts entdecken kann — verweigert bei deaktiviertem Projekt fail-closed mit `ORCHESTRATION_DISABLED` (retryable) und ohne jede Ereignisdaten-Exposition; frischer DB-Read je Aufruf, bei Reaktivierung sofort wieder offen. Sessionstarts unter der Zwischenprompt-Ausnahme verwenden eine eingeschränkte Initialprompt-Variante ohne Ereignisrekonstruktions-Anweisung (`BuildInitialPrompt(userPromptOnly: true)` + `BuildUserPromptOnlyReinforcement()`). Damit ist die Zwischenprompt-Ausnahme deterministisch prompt-only statt modellcompliancebasiert. Die `start_*`-Werkzeuge werden bewusst nicht gefiltert, damit vom Anwender beauftragte Zwischenprompt-Arbeit möglich bleibt.


1. **Feldname `SmartOrchestrationEnabled` (`bool`) an `Project`.** Gegenüber `OrchestrationEnabled` wurde die explizitere Benennung gewählt, weil sie in Audit-Texten, UI und künftigen Schritten eindeutig der smarten Orchestrierung zugeordnet ist und nicht mit der (unabhängigen) projektbezogenen Pause verwechselt werden kann.
2. **Filterpunkt in `IngestAsync`:** nach der eindeutigen Projektzuordnung inkl. Verifikations-Fallback (die `NotApplicable`-Semantik bei Nichtzuständigkeit muss erhalten bleiben) und nach der retention-festen Idempotenzmarke (bereits verarbeitete Ereignisse werden weiterhin still idempotent bestätigt, ohne Audit-Spam), aber **vor** der Absender-Policy und der durable Aufnahme. Begründung: Der grobste, fachlich vorgelagerte Filter wird zuerst geprüft; die Reihenfolge gegenüber der Absender-Policy ist fachlich beliebig, aber die projektbezogene Ablehnung ist die aussagekräftigere Diagnose.
3. **Transport-Ende nach Präzedenzfall `PolicyRejected`:** Audit-Eintrag (`ToolName = "ingestion_project_disabled"`, `Outcome = "rejected"`, verständlicher Grund in `ErrorCode`, gekürzt auf 100 Zeichen (Spaltenlimit HasMaxLength(100))) + Ergebnis `Completed` — kein serverseitiges Retry, kein lautloser Verlust. Der Audit-Eintrag ist in der bestehenden Audit-Einsicht der Projekt-Detailseite anwendersichtbar.
4. **Ergebnis-Record:** `SmartIngestionResult` erhält einen weiteren optionalen Positionsparameter `bool ProjectDisabled = false`; die Benachrichtigungsbedingung im Pull-Dienst (Zeile 196) wird um `&& !result.ProjectDisabled` erweitert — analog zum bestehenden `PolicyRejected`-Muster, da keine Aufnahme erfolgte und kein Host angestoßen werden soll.
5. **Wirksamkeit ohne Neustart:** Die Ingestion liest das Flag pro Ereignis direkt aus der Datenbank (`AsNoTracking`-Projektion); es gibt keinen Cache. Ein Wechsel wirkt daher mit dem nächsten eingehenden Ereignis — kein App-Neustart und keine Host-Benachrichtigung nötig. — **Nachgezogen auf die finale Downstream-Semantik (Anwenderentscheidung 2026-12-20):** Derselbe frische Datenbank-Lesegriff gilt an allen Downstream-Stellen: `NotifyEventIngestedAsync`, `ResumeProjectIngestAsync`, `RunPendingWorkRescanAsync` und `RestoreSessionsAsync` erzeugen/wecken für deaktivierte Projekte keinen Host für ereignisgetriebene Arbeit; der Host selbst prüft in `PrepareNextDeliveryAsync` je Zustellrunde frisch vor der Batchbildung (der einzigen Zustellquelle), und `DeliverPendingEventsAsync` startet keine Session nur wegen durable vorliegender Ereignisse. Ausnahmen: der kontrollierte Teardown (`completingProjectIds`) sowie Benutzer-Zwischenprompts als ausdrückliche Anwenderaktionen — letztere bleiben konsistent auch über Rescan, Pluginwechsel-Merkliste und Anwendungsneustart zustellbar, ohne dass dadurch Ereignisse gebündelt oder zugestellt werden. Die Aktivierung stößt den Bestand gezielt über `NotifyProjectReactivatedAsync` an.
6. **UI nach dem Pause-Muster (Repository-Muster/Service Layer):** Neuer Block im Orchestrierungsbereich als erstes Element (vor dem Sessionstatus), da der Schalter allem anderen vorgelagert ist: Titel-`TextBlock`, Status-`TextBlock` mit `AutomationProperties.AutomationId="SmartOrchestrationEnabledStatus"`, Umschalt-`Button` mit `AutomationProperties.Name="ToggleSmartOrchestrationEnabled"` — direkte Wiederverwendung des Pause-Block-Musters (XAML Zeilen 399–429) und des `ToggleOrchestrationPauseAsync`-Flusses im ViewModel. Deutsche Literale wie im gesamten bestehenden Orchestrierungsbereich (keine resx-Infrastruktur in der App vorhanden).
7. **Anzeigefakten über `ProjectOrchestrationInsight`:** Der Record erhält das Feld `SmartOrchestrationEnabled`; der Insight-Service projiziert es aus `db.Projects`; das ViewModel übernimmt es in `LoadOrchestrationDataAsync` — kein separater Lesezugriff aus der UI.

## Neue Klassen / Elemente

| Element | Typ | Zweck |
|---------|-----|-------|
| `Project.SmartOrchestrationEnabled` | `bool`-Eigenschaft | Persistierter projektbezogener Schalter, Default `false` |
| EF-Migration `AddProjectSmartOrchestrationEnabled` | Migration | Spalte mit `defaultValue: false` — Bestandsprojekte starten deaktiviert |
| `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync(projectId, enabled, ct)` | Methode | Setzt den Schalter nach dem `SetPausedAsync`-Muster (`FindAsync` → `InvalidOperationException` wenn nicht gefunden → setzen → `SaveChangesAsync` → `LogInformation`) |
| `ProjectOrchestrationInsight.SmartOrchestrationEnabled` | Record-Feld | Anzeigefakt für die Projekt-Detailseite |
| `SmartIngestionResult.ProjectDisabled` | `bool`-Parameter (optional, Default `false`) | Erkennungsmerkmal der projektbedingten Ablehnung |
| `ProjectOrchestrationService.IsSmartOrchestrationEnabledAsync` | Methode (Downstream-Nachbesserung) | Frische schlüsselbasierte `AsNoTracking`-Projektion des Schalters je Zustellrunde im Host; fail-safe `false` bei fehlendem Datensatz |
| `ProjectOrchestrationSessionManager.NotifyProjectReactivatedAsync` | Methode (Downstream-Nachbesserung) | Gezielter, idempotenter Wiederanstoß der Fortsetzung nach der Aktivierung ohne Neustart; kein Wecksignal ohne durable Arbeit/persistierte Session |
| `ProjectDetailViewModel.IsSmartOrchestrationEnabled` / `SmartOrchestrationEnabledText` / `SmartOrchestrationToggleButtonText` / `ToggleSmartOrchestrationEnabledCommand` | ViewModel-Elemente | Anzeige und Umschaltung nach dem Pause-Muster |
| Tests unten | | |

## Änderungen an bestehenden Klassen

| Klasse/Datei | Änderung |
|--------------|----------|
| `SmartOrchestrationIngestionService.IngestAsync` | Nach der Retention-Marken-Prüfung, vor der Absender-Policy: projektbezogene Prüfung — `db.Projects.AsNoTracking().Where(x => x.Id == projectId).Select(x => x.SmartOrchestrationEnabled)`. Ist das Flag `false` (oder der Projektatensatz nicht gefunden — fail-safe): Audit-Eintrag (`ToolName = "ingestion_project_disabled"`, `Outcome = "rejected"`, `ErrorCode` = verständlicher Grund mit Handlungsanweisung, gekürzt auf 100 Zeichen (Spaltenlimit HasMaxLength(100))), `Information`-Log, Rückgabe `new SmartIngestionResult(SmartIngestionOutcome.Completed, projectId, null, ProjectDisabled: true)`. Keine durable Aufnahme, kein Watermark, keine Benachrichtigung. |
| `ScmSmartWorkOrderPullService` (Zeile 196) | Benachrichtigungsbedingung erweitern: `… && !result.PolicyRejected && !result.ProjectDisabled` |
| `ProjectOrchestrationInsightService.GetAsync` | Projektion um `x.SmartOrchestrationEnabled` erweitern; Record befüllen |
| `ProjectDetailViewModel` | Neue Elemente (s. o.); `ToggleSmartOrchestrationEnabledAsync` nach dem Muster von `ToggleOrchestrationPauseAsync`: Scope → `SetSmartOrchestrationEnabledAsync` → verständliche Erfolgsmeldung in `OrchestrationOperationMessage` → `LoadOrchestrationDataAsync`; Fehler als verständliche Meldung. In `LoadOrchestrationDataAsync`: `IsSmartOrchestrationEnabled = insight.SmartOrchestrationEnabled` und Statustext aktualisieren. Command-CanExecute an `IsOrchestrationSectionVisible` gekoppelt (wie die übrigen Orchestrierungs-Commands). |
| `ProjectDetailView.xaml` | Neuer Schalter-Block als erstes inhaltliches Element im Orchestrierungsbereich (vor dem Sessionstatus-Border), Pause-Block-Muster. Titel: „Smarte Orchestrierung für dieses Projekt". Button: „Aktivieren" / „Deaktivieren". Statustexte und Erfolgsmeldungen tragen die finale Downstream-Semantik ohne „pausiert"-Vokabular (Begriffsentzerrung gegen die projektbezogene Pause): aktiviert: „Aktiviert — Ereignisse dieses Projekts werden orchestriert." / deaktiviert: „Deaktiviert — die automatische Verarbeitung ist für dieses Projekt ausgeschaltet: Neu eingehende Ereignisse werden nicht verarbeitet, sondern endgültig abgelehnt und auch nach einer erneuten Aktivierung nicht nachgeholt (im Audit nachvollziehbar). Bereits vorgehaltene Ereignisse bleiben dagegen erhalten und werden bei erneuter Aktivierung automatisch fortgesetzt — ein Neustart ist nicht erforderlich." |
| `ProjectOrchestrationSessionManager` (Downstream-Nachbesserung) | Schalter-Gates in `NotifyEventIngestedAsync` (kein Hoststart/Wecken für deaktivierte Projekte, auch nicht über idempotente Wiederholungen), `ResumeProjectIngestAsync`, `RunPendingWorkRescanAsync` und `RestoreSessionsAsync` — letztere zwei mit Ausnahmen: kontrollierter Teardown (`completingProjectIds`) sowie Projekte mit vorgehaltener/unterbrochener Zwischenprompt-Arbeit (ausdrückliche Anwenderaktionen; die ereignisgetriebene Zustellung bleibt host-seitig vollständig gesperrt) |
| `ProjectOrchestrationSessionHost` (Downstream-Nachbesserung) | `ShouldSkipSessionStartForDisabledProjectAsync`: kein Sessionstart nur wegen durablem Ereignisbestand bei deaktiviertem Projekt; Ausnahme vorgehaltene/unterbrochene Benutzer-Zwischenprompts. `PrepareNextDeliveryAsync`: frisches Schalter-Gate je Zustellrunde vor `CreateDeliveryBatchAsync` — keine Batch-Bildung/Zustellung bei deaktiviertem Projekt, wirksam auch bei Deaktivierung während laufendem Host ohne harten Abbruch |
| `SmartOrchestrationIngestionService.RejectDeterministicAsync` (Downstream-Nachbesserung) | Audit-Korrelation: `RequestId = deliveryId`, `RedactedParameters` mit `eventKey`/`deliveryId` in beiden Ablehnungspfaden |
| `ProjectDetailViewModel.ToggleSmartOrchestrationEnabledAsync` (Downstream-Nachbesserung) | Nach erfolgreicher Aktivierung gezielter Wiederanstoß über `NotifyProjectReactivatedAsync`; der Reaktivierungsaufruf ist fehlerbehandlungsseitig vom persistierenden Umschalten getrennt — ein Teilschlag des Wiederanstoßes meldet die Aktivierung mit Hinweis statt einer irreführenden Fehlermeldung |
| `SmartOrchestrationIngestionServiceTests` (Fixture) | Das Fixture-`Project` erhält explizit `SmartOrchestrationEnabled = true` (Opt-in), damit die bestehenden zehn Tests ihre Aussage unverändert behalten |
| `ScmSmartWorkOrderPullServiceTests` (Fixture) | Dasselbe Opt-in im Fixture-`Project` |
| `E2E_ProjectOrchestration.cs` (`SeedOrchestrationFixtureAsync`) | Das Seeden setzt `SmartOrchestrationEnabled = true` auf dem Projekt, damit die konsolidierte Abnahme ein aktiviertes Projekt abbildet |

## Umsetzungsreihenfolge

1. `Project.SmartOrchestrationEnabled` anlegen (XML-Doku mit sicherem Default begründend).
2. Migration erzeugen: `dotnet ef migrations add AddProjectSmartOrchestrationEnabled -p src/Softwareschmiede` (Design-Time-Factory `SoftwareschmiedeDbContextDesignTimeFactory` vorhanden); prüfen, dass die Migration `defaultValue: false` trägt.
3. `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` ergänzen.
4. `ProjectOrchestrationInsight`-Record und `ProjectOrchestrationInsightService` erweitern.
5. `SmartIngestionResult.ProjectDisabled` ergänzen; Ingestion-Filter in `SmartOrchestrationIngestionService.IngestAsync` einbauen; Pull-Dienst-Bedingung erweitern.
6. ViewModel-Elemente und XAML-Block ergänzen.
7. Bestehende Test-Fixtures opt-in anpassen (3 Dateien, s. o.).
8. Neue Tests schreiben (s. u.).
9. Vollständiger Build der Solution, dann stabile Testlane; anschließend E2E-Lane des Orchestrierungs-Tests; `dotnet format Softwareschmiede.slnx --verify-no-changes` sauber.

## Tests

### Unit-/Integrationstests (`src/Softwareschmiede.Tests`, stabile Lane)

`SmartOrchestrationIngestionServiceTests` (Thema: Projektschalter — neue Methoden in der bestehenden Klasse, da gleiches Thema):

1. `IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled` — Projekt ohne Flag-Opt-in (Default `false`, zugleich Nachweis des sicheren Defaults): Ergebnis `Completed` mit `ProjectDisabled = true`, `PolicyRejected = false`; **kein** Eintrag in `ProjectOrchestrationEvents`, **kein** Stream-Watermark, genau ein Audit-Eintrag mit `ToolName = "ingestion_project_disabled"`, `Outcome = "rejected"` und verständlichem Grund.
2. `IngestAsync_ShouldIngest_WhenProjectSmartOrchestrationEnabled` — implizit durch die zehn Bestandstests abgedeckt (Fixture aktiviert); kein separater Test nötig.
2b. `IngestAsync_ShouldFollowFlagChanges_WithoutRestart` — Nachweis der Neustart-Unabhängigkeit (Akzeptanzkriterium 2): Dieselbe Service-Instanz/derselbe Prozesskontext lehnt ein erstes Ereignis bei deaktiviertem Flag ab; nach Umschalten des Flags über `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` wird ein zweites Ereignis ohne irgendeinen Neustart oder Neuaufbau durable aufgenommen (und umgekehrt kein erneutes Ablehnen). Damit ist belegt, dass die Ingestion das Flag pro Ereignis liest und kein Cache/Neustart nötig ist.

`ProjectOrchestrationSmartEnabledTests` (Downstream-Nachbesserung — neue Klasse, Verhaltensassertions):

2c. Vier Bestandstests der vollständigen Downstream-Wirkung: (1) Benachrichtigung eines deaktivierten Projekts ohne Hoststart/Agentenstart/Zustellung/Audit-Spam, (2) Bestand + Deaktivierung → Neustart/Rescan ohne Wiederherstellung → Reaktivierung mit Fortsetzung ohne Neustart, (3) laufender Host: kein harter Abbruch, keine Ereignis-Zustellung, Zwischenprompt zustellbar, Fortsetzung nach Reaktivierung, (4) Aktivierung ohne durable Arbeit startet nichts.
2d. `DisabledProject_InControlledCompletion_ShouldStillTerminateTeardown_AfterRestart` — completing-Ausnahme: deaktiviert + Completing → der wiederhergestellte Teardown terminiert (Übergangszustand aufgelöst, Session-Referenz entfernt).
2e. `DisabledProject_ShouldDeliverHeldUserPrompts_AfterRestart_ButNeverEventWork` — Zwischenprompt-Ausnahme konsistent über den Neustart: deaktiviert + ausschließlich vorgehaltene/unterbrochene Prompts → Wiederherstellung und Zustellung; deaktiviert + vorgehaltene Ereignisse + Prompts → Prompt zugestellt, aber keine Wiederherstellung der Ereignis-Verarbeitung (Ereignis bleibt pending, kein Batch).

`SmartWorkOrderPullServiceTests`:

3. Neuer Test: beanspruchter Auftrag eines deaktivierten Projekts wird transportseitig als `Completed` an den Server gemeldet (Serverdouble verifiziert die Endmeldung — kein Endlos-Retry, keine erneute Zustellung) und der Session-Manager wird nicht benachrichtigt (kein Host-Eintrag/kein Agentenstart im `FakeOrchestrationAgentBackend`).

`ProjectOrchestrationService` — soweit eine bestehende Testklasse für `SetPausedAsync` existiert, dort thematisch einreihen; sonst neue Klasse `ProjectOrchestrationServiceTests_SmartOrchestrationEnabled`:

4. `SetSmartOrchestrationEnabledAsync_ShouldPersistAndRoundtrip` — Default `false` bei Neuanlage (über `ProjectService.CreateAsync` oder direktem `new Project`), nach Aktivierung `true`, nach Deaktivierung wieder `false`; `InvalidOperationException` bei unbekannter Projekt-Id.

### E2E-Tests (FlaUI, `Category=OsInterface`)

Konsolidierung: Das Schalter-Szenario wird in die **bestehende** konsolidierte Methode `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` integriert (kein zusätzlicher App-Lebenszyklus), ohne eine bestehende Aussage zu entfernen:

- Nach `CreateAndOpenProject` (klassischer Modus) — direkter DB-Nachweis über `OpenTestDbContext`: das per UI neu angelegte Projekt startet mit `SmartOrchestrationEnabled == false` (sicherer Default, Akzeptanzkriterium 2).
- Nach dem Neustart im Smart-Modus (vor den bisherigen Session-Zustellungsnachweise): Der Schalter-Block ist sichtbar, `AssertWithinWindow`-Geometrie wie bei den übrigen Blöcken; der Statustext zeigt den deaktivierten Zustand (Default auch im UI sichtbar).
- Klick auf `ToggleSmartOrchestrationEnabled` → Statustext wechselt auf „Aktiviert", Erfolgsmeldung erscheint, DB-Nachweis `SmartOrchestrationEnabled == true` — ohne App-Neustart wirksam persistiert.
- Danach läuft die bisherige Abnahme unverändert weiter (das Projekt ist nun aktiviert — konsistente Testdatenhoheit).
- Gegen Ende (nach dem Audit-Block): erneuter Klick → „Deaktiviert"-Zustand und DB-Nachweis `false`; erneuter Klick zurück auf aktiviert oder Endzustand deaktiviert belassen — egal, da Testdatenbank verworfen wird. Screenshot `orch-08-smart-toggle.png` (oder Einordnung in bestehende Screenshots) inkl. Sichtprüfung.

Begründung der Abdeckung: Der Benutzerfluss „Schalter sehen, verstehen, umschalten, Wirkung erkennen" ist vollständig über die UI abgedeckt; die eigentliche Filterwirkung an der Ingestion ist kein UI-Fluss und wird über die Integrationstests (1, 3) nachgewiesen — einschließlich des transportseitigen Endes ohne Endlosschleife.

## Akzeptanzszenarien

1. **Happy Path (Akzeptanzkriterium 1+2):** Der Anwender öffnet im globalen Smart-Modus ein Projekt, sieht im Orchestrierungsbereich den Schalter „Smarte Orchestrierung für dieses Projekt" im Zustand „Deaktiviert" (sicherer Default für Bestands- und Neuprojekte). Er klickt „Aktivieren", erhält eine verständliche Erfolgsmeldung und sieht den Zustand „Aktiviert". Ein eingehendes Ereignis wird ab sofort durable aufgenommen und orchestriert (Integrationstest-Nachweis; in der UI an Session/Aktivität erkennbar). Er klickt „Deaktivieren": das nächste eingehende Ereignis wird nicht aufgenommen, erscheint als Ablehnung mit Grund in der Audit-Einsicht, der Transportauftrag endet ohne Wiederholung und es wird keine Orchestrierung/Aufgabe gestartet. Alls wirkt ohne App-Neustart.
2. **Ausgangszustand Bestandsdaten:** Eine Datenbank mit Projekten ohne die neue Spalte wird migriert; alle Bestandsprojekte tragen danach `SmartOrchestrationEnabled = false` (Migrations-Default). Nachweis über Migration (`defaultValue: false`) und Integrationstest 1 (CLR-Default). 
3. **Unabhängigkeit vom globalen Modus (Akzeptanzkriterium 3):** Bei global aktiviertem Smart-Modus und deaktiviertem Projekt wird ein eingehender Auftrag trotzdem abgelehnt — nachgewiesen über Pull-Integrationstest 3 (der Pull-Dienst läuft nur im Smart-Modus; die Ablehnung erfolgt innerhalb dieser Konstellation).
4. **Fehlerfall unbekanntes Projekt:** nicht erreichbar über die UI (Schalter nur für persistierte Projekte sichtbar); auf Service-Ebene `InvalidOperationException` (Test 4).

## Seiteneffekte und Risiken

- **Bestehende Test-Fixtures** (3 Dateien) müssen das Opt-in explizit setzen — ohne Anpassung würden 10+ bestehende Tests fehlschlagen; die Anpassung ist Teil der Umsetzung, keine inhaltliche Änderung der Testaussagen.
- **Ingestion-Mehraufruf:** eine zusätzliche schlüsselbasierte `AsNoTracking`-Projektion pro Auftrag — vernachlässigbar gegenüber den ohnehin anfallenden SCM-Provider-Aufrufen.
- **Keine Konventionsänderung:** keine Querschnittsliste nötig — es wird kein projektweites Muster geändert (`inventory/querschnitt.md` existiert nicht).
- **Datenbank-Migration:** Die Migration ist additives Schema (neue Spalte mit Default) — kein Datenverlustrisiko. Aufträge, die vor dem Deployment der Serverseite verbleiben, sind nicht betroffen (rein clientseitiges Feature).

## Offene Punkte

Keine.
