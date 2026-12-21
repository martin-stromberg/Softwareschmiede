# Test-Ergebnisse

## Ergebnis

**Status:** Keine Fehler

Endrunde nach der letzten Konsistenz-Iteration: MCP-Ereignisfilter für deaktivierte Projekte, eingeschränkter Initialprompt für zwischendurch-prompt-only-Sessions, finale längere UI-Texte sowie Opt-in-Korrektur der Orchestrierungs-Test-Harnesses. Implementierung = Commit `a56c1e8b` plus die uncommitteten Iterationen im Working Tree; während Build und Testläufen wurde kein Produktivcode geändert. Vorrunden: `test-results.1.md` und der vorherige Stand dieser Datei.

Die stabile Lane ist **vollständig grün im Gesamtlauf**. In der OsInterface-Lane fiel genau ein featurefremder, nicht auf der vorab benannten Flake-Liste stehender Test aus (`Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E`). Er wurde vollständig diagnostiziert (s. u.): keine Startup-Ausnahme, kein Feature-Bezug, sondern eine testseitige Synchronisationslücke beim sofortigen Auslesen der noch alten Terminal-ID. Zwei unabhängige isolierte Retries ohne jede Codeänderung bestanden. Beide featurekritischen Pflicht-E2Es sowie alle drei vorab benannten bekannten Umgebungs-Flakes bestanden bereits im OsInterface-Gesamtlauf.

## Fehlgeschlagene Tests

Keine verbleibenden Produkt- oder Feature-Fehler. In der OsInterface-Lane trat ein featurefremder Ausfall auf, der nach vollständiger Diagnose als testseitiger Timing-/Synchronisationsflake eingeordnet ist und zweimal im isolierten Retry bestand:

### Softwareschmiede.Tests (OsInterface-Lane, Category=OsInterface) — im Gesamtlauf ausgefallen, zweimal im Retry bestanden

- **End2EndTest.Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E** — Gesamtlauf: `Assert.NotEqual() Failure: Strings are equal` in `WorkItemSwitchOverSidebar_ShowsNewWorkItemWithOwnCli_E2E` (`src/Softwareschmiede.Tests/E2E/E2E_TaskSwitchViaMenu.cs:87`): die unmittelbar nach dem Seitenleisten-Wechsel gelesene Terminal-ID war noch die ID von Aufgabe A statt der neuen ID von Aufgabe B. **Isolierter Retry 1 ohne Codeänderung: Bestanden in 1 m 12 s, Exit-Code 0. Isolierter Retry 2 ohne Codeänderung: erneut Bestanden in 1 m 11 s, Exit-Code 0.**
  - **Nicht auf der vorab bekannten Flake-Liste:** Der Test gehört nicht zu den im Auftrag genannten drei bekannten OsInterface-Umgebungs-Flakes. Er wurde daher nicht pauschal abgehakt, sondern vollständig diagnostiziert.
  - **App-Log geprüft:** In `src/Softwareschmiede.App/bin/Debug/net11.0-windows10.0.17763.0/logs/softwareschmiede-20261221.log` existiert kein `[ERR] MainWindow konnte nicht angezeigt werden.` und keine Startup-/XamlParseException. Die App lief nachweislich: Aufgabe A wurde erstellt und mehrfach geladen (`1e3d35b6…`, u. a. Logzeilen 39648–39662), Aufgabe B wurde erstellt (`d402afe0…`, Logzeile 39704), gestartet (Logzeile 39746) und ihre Terminal-Session lief (Logzeile 39755). Beim erneuten Öffnen wurde Aufgabe A um 06:32:38.512 erneut mit Details abgerufen (Logzeile 39764); vor dem Test-Teardown ab 06:32:39.220/39.266 (Logzeilen 39774/39794) ist kein abgeschlossener erneuter Detail-Load von Aufgabe B sichtbar. Der Assert fiel also im unmittelbaren Übergangsfenster des Wechsels, nicht wegen eines abgestürzten oder nicht gestarteten Fensters.
  - **Konkrete Ursache im Testablauf:** `WaitForTerminalTaskId` (`src/Softwareschmiede.Tests/E2E/Views/TaskDetailView.cs:722-735`) gibt die erste nicht-leere aktuell sichtbare `HelpText`-Aufgaben-ID sofort zurück; es wartet nicht darauf, dass sich die ID nach dem Navigationsklick geändert hat. Der Aufruf in `E2E_TaskSwitchViaMenu.cs:86` erfolgt unmittelbar nach `NavigateToTask`. Unter der Volllast des vollständigen Parallel-Laufs las die erste Abfrage die noch alte ID von Aufgabe A, bevor die ViewModel-/DataContext-Umschaltung sichtbar abgeschlossen war. Isoliert war die Umschaltung schnell genug und der Test bestand zweimal.
  - **Einordnung:** testseitige Synchronisationslücke/Timing-Flake, kein Produktivdefekt und kein Feature-Bezug. Der Test berührt weder den Projektschalter, die MCP-Ereignisfilterung noch die Orchestrierungs-Promptzusammensetzung. Empfohlene, bewusst nicht in dieser Endrunde durchgeführte Testcode-Härtung außerhalb dieses Features: eine Variante, die gezielt auf eine geänderte bzw. erwartete Aufgaben-ID wartet.

## E2E-Abdeckung

| Szenario | Test / Testklasse | Ergebnis |
|----------|-------------------|----------|
| Klassischer Modus: Orchestrierungsbereich verborgen + sicherer Default `SmartOrchestrationEnabled == false` bei UI-Neuanlage (DB-Nachweis) | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` (Anfangsbereich, Screenshot `orch-01-hidden-classic.png`) | Bestanden |
| Erweiterter Bestandsfall: durable vorgehaltener Bestand + Neustart bei deaktiviertem Schalter → keine Wiederherstellung/Zustellung, DB-Nachweis `Status == Pending` | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` (Neustart-Block) | Bestanden |
| Fortsetzung ohne Neustart: Aktivierung über die UI → Zustellung des vorgehaltenen Ereignisses in derselben App-Instanz, Statustext „Aktiviert", Erfolgsmeldung, DB-Nachweis `true` (Screenshot `orch-02b-smart-toggle-active.png`) | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Bestanden |
| Session-Verlauf/Status, Zwischenprompt inkl. 64-KiB-Ablehnung, Projektprompt inkl. Validierung, Pause/Bündelung, Audit-Filter (Screenshots `orch-02`…`orch-07`) | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Bestanden |
| Endzustand: erneutes Umschalten → „Deaktiviert" mit finalen langen Statustexten inkl. DB-Nachweis `false` (Screenshot `orch-08-smart-toggle-disabled.png`) | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Bestanden |
| Downstream-Gate an der Benachrichtigung: kein Hoststart/Wecken bei deaktiviertem Projekt | `ProjectOrchestrationSmartEnabledTests.DisabledProject_ShouldNotStartHostOrDeliver_WhenEventNotified` | Bestanden (stabile Lane, 1 s) |
| Downstream-Gate über Neustart/Rescan + Fortsetzung bei Reaktivierung ohne Neustart | `ProjectOrchestrationSmartEnabledTests.DisabledProject_ShouldNotRestoreOrRescan_AfterRestart_ButResumeOnReactivation` | Bestanden (stabile Lane, 1 s) |
| Laufender Host: kein harter Abbruch, keine Ereignis-Zustellung, Zwischenprompts zustellbar, Fortsetzung bei Reaktivierung | `ProjectOrchestrationSmartEnabledTests.RunningHost_ShouldPauseEventDelivery_WhenDisabled_ButKeepUserPromptsAndResumeOnReactivation` | Bestanden (stabile Lane, 1 s) |
| Aktivierung ohne durable Arbeit startet nichts | `ProjectOrchestrationSmartEnabledTests.Activation_ShouldNotStartHost_WithoutDurableWork` | Bestanden (stabile Lane, 958 ms) |
| Completing-Ausnahme: deaktiviert + Completing → wiederhergestellter Teardown terminiert nach Neustart | `ProjectOrchestrationSmartEnabledTests.DisabledProject_InControlledCompletion_ShouldStillTerminateTeardown_AfterRestart` | Bestanden (stabile Lane, 367 ms) |
| Zwischenprompt-Ausnahme konsistent über Neustart: Prompt zugestellt, Ereignisarbeit nie | `ProjectOrchestrationSmartEnabledTests.DisabledProject_ShouldDeliverHeldUserPrompts_AfterRestart_ButNeverEventWork` | Bestanden (stabile Lane, 1 s) |
| **Neu in dieser Endrunde — MCP-Datenebene fail-closed:** `list_project_events` liefert bei deaktiviertem Projekt keinerlei Ereignisdaten/Nutzlasten, `list_work_items` bleibt verfügbar, unbekannte Projekte gelten als deaktiviert, Reaktivierung ohne Neustart macht Bestand sofort wieder sichtbar | `OrchestrationMcpToolServiceTests.ListProjectEvents_DisabledProject_ExposesNoEventData_UntilReactivation` | Bestanden (stabile Lane, 10 ms) |
| **Neu in dieser Endrunde — eingeschränkter Initialprompt:** Zwischenprompt-only-Sessions erhalten keine Anweisung zur eigenständigen Ereignisrekonstruktion/Fortsetzung offener Ereignisvorgänge; Kernregeln und Benutzerprompts bleiben erhalten | `OrchestrationPromptComposerTests.InitialPrompt_UserPromptOnly_ShouldNotInstructEventReconstruction` | Bestanden (stabile Lane, 1 ms) |
| **Neu in dieser Endrunde — regulärer Initialprompt unverändert:** aktivierte Projekte behalten die bisherige Neustart-/Ereignisrekonstruktionsanweisung | `OrchestrationPromptComposerTests.InitialPrompt_EnabledProject_ShouldKeepRegularReconstructionGuidance` | Bestanden (stabile Lane, 1 ms) |
| Ingestion-Filter bei deaktiviertem Projekt: keine durable Aufnahme, Audit `ingestion_project_disabled`/`rejected`, `Completed` mit `ProjectDisabled` | `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled` | Bestanden (stabile Lane, 250 ms) |
| Neustart-Unabhängigkeit des Schalters an der Ingestion (Akzeptanzkriterium 2) | `SmartOrchestrationIngestionServiceTests.IngestAsync_ShouldFollowFlagChanges_WithoutRestart` | Bestanden (stabile Lane, 342 ms) |
| Transportseitiges Ende ohne Endlosschleife, keine Host-Benachrichtigung (Akzeptanzszenario 3) | `SmartWorkOrderPullServiceTests.RunOnceAsync_ShouldCompleteWithoutOrchestration_WhenProjectSmartOrchestrationDisabled` | Bestanden (stabile Lane, 281 ms) |
| Persistenz-Roundtrip + sicherer Default + `InvalidOperationException` bei unbekannter Id | `OrchestrationPromptTests.SetSmartOrchestrationEnabledAsync_PersistsSecureDefaultAndRoundtrips` + `…_Throws_WhenProjectUnknown` | Bestanden (stabile Lane, 6/8 ms) |
| Aktiviertes Projekt verhält sich unverändert (Fixture-Opt-in) | Bestandstests `SmartOrchestrationIngestionServiceTests`/`SmartWorkOrderPullServiceTests` sowie Harness-Opt-ins (`OrchestrationSessionHarness.cs:71`, `RealCopilotOrchestrationChainTests.cs:122`, `RealDevinOrchestrationChainTests.cs:249`) | Bestanden bzw. sauber explizit aktivierbar |
| Pluginwechsel-Paralleltest mit sichtbarem Schalter-Block (Screenshots `orch-switch-*`) | `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` | Bestanden (1 m 6 s, im selben OsInterface-Gesamtlauf) |

## Reale End-to-End-Abnahme

| Szenario | Durchgeführt über | Ergebnis |
|----------|-------------------|----------|
| AS 1 (Happy Path inkl. Downstream-Semantik: Schalter im Smart-Modus im Zustand „Deaktiviert" sehen → „Aktivieren" → verständliche Erfolgsmeldung + Zustand „Aktiviert" → vorgehaltene und neue Ereignisse werden verarbeitet → „Deaktivieren" → neue Ereignisse nachvollziehbar abgelehnt, vorgehaltene bleiben erhalten, Fortsetzung erst nach erneuter Aktivierung; alles ohne App-Neustart) | Real gestartete App via FlaUI (`ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`, bestanden [21 s] im Gesamtlauf): sicherer Default im UI sichtbar, Klick → Statustext „Aktiviert — Ereignisse dieses Projekts werden orchestriert." + Erfolgsmeldung + DB-Nachweis ohne Neustart; reale Session-Orchestrierung im selben Fenster (Status „Aktiv", Verlauf des Test-Agenten, Zustellung des vorgehaltenen Ereignisses in derselben Instanz); Endzustand Klick → finaler langer Deaktiviert-Statustext + DB-Nachweis `false`. Backend-Wirkung der Ablehnung real über Integrationstests mit echter SQLite-DB; die Downstream-Gates real über die sechs `ProjectOrchestrationSmartEnabledTests` mit echtem Session-Manager/Host und echter DB. | Bestanden |
| AS 2 (Ausgangszustand Bestandsdaten: Migration mit `defaultValue: false`, Bestandsprojekte deaktiviert) | Migration `src/Softwareschmiede/Migrations/20261220190810_AddProjectSmartOrchestrationEnabled.cs:18` (`defaultValue: false` in der Migrationsdatei verifiziert), im Testlauf wiederholt real gegen frische Datenbanken angewendet (zahlreiche erfolgreiche App-Starts inkl. Migration im OsInterface-Lauf) + CLR-Default-Nachweis in `IngestAsync_ShouldRejectAndAudit_WhenProjectSmartOrchestrationDisabled` + E2E-DB-Nachweis an per UI neu angelegtem Projekt (`SmartOrchestrationEnabled == false` direkt nach `CreateAndOpenProject`) | Bestanden |
| AS 3 (Unabhängigkeit vom globalen Modus: global Smart-Modus aktiv + Projekt deaktiviert → Auftrag trotzdem abgelehnt) | `RunOnceAsync_ShouldCompleteWithoutOrchestration_WhenProjectSmartOrchestrationDisabled` — Pull-Dienst läuft im Smart-Modus; Serverdouble verifiziert `Completed`-Endmeldung, kein Agentenstart im `FakeOrchestrationAgentBackend` | Bestanden |
| AS 4 (Unbekanntes Projekt: über UI nicht erreichbar; Service-Ebene `InvalidOperationException`) | `SetSmartOrchestrationEnabledAsync_Throws_WhenProjectUnknown` / `…_PersistsSecureDefaultAndRoundtrips` | Bestanden |
| Erweiterter Bestandsfall: deaktiviert → Neustart → Ereignis bleibt `Pending`, keine Zustellung; Aktivierung per UI-Klick → Zustellung in derselben Instanz ohne erneuten Neustart | Real über den Neustart-Block des Pflicht-E2E: `RestartAppPreservingDatabase` bei deaktiviertem Schalter → Aufzeichnung ohne `e2e-event-initial`, DB-Nachweis `Status == Pending`; danach Aktivierung per UI-Klick in derselben laufenden Instanz → `WaitForFileTextAsync(recordingPath, "e2e-event-initial")` schlägt an | Bestanden |
| **Neu: echte MCP-Protokollabnahme der Ereignisfilterung** | Produktiver `OrchestrationMcpServer` real über HTTP Loopback (`http://127.0.0.1:61778/mcp`) mit produktiver `OrchestrationMcpToolService`-Pipeline und echter SQLite-Datenbank in einem eigenen Abnahmeprozess; echte JSON-RPC-`tools/call`-Aufrufe, kein Test-Framework-Mock: `discover` 200; `list_project_events` bei deaktiviertem Projekt → `ok=false`, `ORCHESTRATION_DISABLED`, `retryable=true`, **kein Leak** von Event-Key oder geheimer Nutzlast; `list_work_items` bleibt `ok=true` mit Count 1; nach Reaktivierung `list_project_events` → `ok=true` und vollständige Ereignisdaten sichtbar; nach Token-Widerruf → HTTP 401 mit `TOKEN_REVOKED`. Vollbeleg: `docs/features/projekt-ereignisverarbeitung-schritt-1-projekt-schalter/mcp-abnahme-endrunde.log` (`MCP_ABNAHME=PASS`) | Bestanden |

## Sichtprüfung der Abnahme-Screenshots

**Status:** Alle geprüft, keine Defekte

Alle 12 Feature-Screenshots dieses Laufs (`C:\Users\Martin\AppData\Local\Temp\orch-screenshots-endrunde\orch-*.png`, erzeugt 21.12.2026 06:31–06:33) wurden einzeln mit dem Bild-Lesewerkzeug geöffnet und visuell gesichtet; sie liegen nach Kopie unter `docs/features/projekt-ereignisverarbeitung-schritt-1-projekt-schalter/screenshots/`.

| Screenshot | Szenario | Ergebnis |
|------------|----------|----------|
| `orch-01-hidden-classic.png` | Klassischer Modus, Orchestrierung verborgen | Unauffällig — Projektansicht ohne Orchestrierungsblock; Ribbon, Navigationsbereich und Aufgabenblock innerhalb der Fenstergrenzen |
| `orch-02-session-history.png` | Smart-Modus, Schalter aktiviert, Session-Verlauf | Unauffällig — Schalter-Block vollständig im Container; längerer Aktiviert-Hinweis bricht sauber auf zwei Zeilen um; „Deaktivieren"-Button bleibt rechts im Block; Session-ID, Pluginstatus und Verlauf lesbar |
| `orch-02b-smart-toggle-active.png` | Pflicht: Schalter aktiviert nach Klick, „Wird initialisiert — vorgehaltene Ereignisse: 1" | Unauffällig — der neue längere Aktiviert-Statustext bricht sauber auf zwei Zeilen um und bleibt vollständig innerhalb des Containers; Zähler, Status „Keine aktive Session", blaue Erfolgsmeldung und Button sind vollständig lesbar; kein Überlauf |
| `orch-03-intermediate-prompt.png` | Zwischenprompt-Eingabe | Unauffällig — alle Blöcke innerhalb der Fensterbreite; Byte-Zähler `0 / 65536 Bytes` und „Zwischenprompt senden" lesbar; unterer Anschnitt ist normale Scrollposition |
| `orch-04-project-prompt.png` | Projektbezogener Prompt | Unauffällig — Zwischenprompt-Verlauf/FIFO-Eintrag, Prompt-Editor, Byte-Zähler und Buttons lesbar; nichts ragt über Container- oder Fensterränder |
| `orch-05-paused.png` | Pausierter Zustand | Unauffällig — Status „Pausiert", Zähler „vorgehaltene Ereignisse: 2", Pluginstatus und Eingabebereich lesbar; längerer Aktiviert-Hinweis sauber umbrochen |
| `orch-06-resumed-batch.png` | Wiederaufnahme/Bündelung | Unauffällig — Status „Aktiv"; horizontale Scrollleiste des Verlaufs bleibt innerhalb des Verlaufscontainers; keine Überlagerung |
| `orch-07-audit-filter.png` | Audit-Einsicht mit Filter | Unauffällig — gescrollte Ansicht; Zwischenprompt-, Projektprompt-, Pausen- und Audit-Blöcke bleiben innerhalb der Breite; Filterfeld mit `audit-tool-alpha` ist sichtbar und fokussiert; Randanschnitt unten ist Scrollposition, kein Layoutüberlauf |
| `orch-08-smart-toggle-disabled.png` | **Pflicht: finale, lange Statustexte im deaktivierten Zustand** | Unauffällig — der dreizeilige Deaktiviert-Statustext bricht sauber innerhalb des Schalter-Containers um und der „Aktivieren"-Button bleibt rechts im Block; die zweizeilige blaue Deaktivierungs-Erfolgsmeldung bleibt innerhalb der Breite; Verlauf, Zwischenprompt und FIFO-Bereich sind lesbar. Der obere Anschnitt des Titels ist Scrollposition, kein Defekt |
| `orch-switch-devin-active.png` | Pluginwechsel-Test, Schalter aktiviert | Unauffällig — Schalter-Block sauber gerendert; längerer Hinweis umbrochen, Status „Aktiv", Plugin `Devin ACP` und Session-Verlauf lesbar |
| `orch-switch-fault-visible.png` | Pluginwechsel, Fehlerzustand | Unauffällig — rote Fehlertexte umbrechen sauber auf mehrere Zeilen, bleiben innerhalb der Breite und überlagern keine Bedienelemente; Schalter-Block und Status „Fehlerhaft" sauber |
| `orch-switch-recovered.png` | Pluginwechsel, Wiederherstellung | Unauffällig — Status „Aktiv", Plugin `Devin ACP`, Schalter-Block und Session-Verlauf innerhalb der Fenstergrenzen |

Querschnitts-Anmerkung (kein Defekt dieses Features, unverändert aus den Vorrunden): Am linken Bildrand erscheinen vereinzelte angeschnittene Textfragmente der seitlichen Navigation sowie am unteren Bildrand Text des ambienten Test-Konsolenfensters außerhalb des Fenster-Client-Bereichs — ein Aufnahme-Artefakt dieser Sandbox, identisch in allen Captures (auch featurefremden). Die Feature-Bereiche sind davon nicht betroffen.

## Ausführungsnachweise

| Behauptung / Nachweis | Selbst ausgeführter Befehl oder geprüftes Artefakt | Ergebnis / Beleg |
|------------------------|----------------------------------------------------|------------------|
| Voller Build vor den Tests, 0 Fehler | `dotnet build Softwareschmiede.slnx` (vollständig, synchron; Log `/tmp/build-finalrunde.log`) | „Der Buildvorgang wurde erfolgreich ausgeführt", 0 Warnungen, 0 Fehler; alle Projekte inkl. `Softwareschmiede.App` und `Softwareschmiede.Tests` emittiert |
| Stabile Lane vollständig | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --logger "console;verbosity=normal"` (auf vollständigen Abschluss gewartet, kein `--no-build`; Vollausgabe `/tmp/stable-lane-finalrunde.log`) | **Gesamtzahl Tests: 3816 — Bestanden: 3813, Nicht bestanden: 0, Übersprungen: 3; Gesamtzeit 6,6908 min; „Der Testlauf war erfolgreich", Exit-Code 0** |
| Alle 6 `ProjectOrchestrationSmartEnabledTests` grün | Vollausgabe der stabilen Lane | Alle 6 `Bestanden`: `DisabledProject_ShouldNotStartHostOrDeliver_WhenEventNotified` [1 s], `DisabledProject_ShouldNotRestoreOrRescan_AfterRestart_ButResumeOnReactivation` [1 s], `RunningHost_ShouldPauseEventDelivery_WhenDisabled_ButKeepUserPromptsAndResumeOnReactivation` [1 s], `Activation_ShouldNotStartHost_WithoutDurableWork` [958 ms], `DisabledProject_InControlledCompletion_ShouldStillTerminateTeardown_AfterRestart` [367 ms], `DisabledProject_ShouldDeliverHeldUserPrompts_AfterRestart_ButNeverEventWork` [1 s] |
| Neue MCP-/Prompt-Iterationstests grün | Vollausgabe der stabilen Lane | `ListProjectEvents_DisabledProject_ExposesNoEventData_UntilReactivation` [10 ms], `InitialPrompt_UserPromptOnly_ShouldNotInstructEventReconstruction` [1 ms], `InitialPrompt_EnabledProject_ShouldKeepRegularReconstructionGuidance` [1 ms] — alle `Bestanden` |
| OsInterface-Lane vollständig mit Screenshots | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR="C:\Users\Martin\AppData\Local\Temp\orch-screenshots-endrunde" dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface" --logger "console;verbosity=normal"` (auf vollständigen Abschluss gewartet; Vollausgabe `/tmp/osi-lane-finalrunde.log`) | **Gesamtzahl Tests: 128 — Bestanden: 115, Nicht bestanden: 1, Übersprungen: 12; Gesamtzeit 24,0083 min** (Exit-Code 1 allein wegen des oben diagnostizierten featurefremden Test-Timing-Ausfalls) |
| Erster isolierter Retry des OsInterface-Ausfalls | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E"` (Log `/tmp/retry-simulator-finalrunde.log`) | **Bestanden [1 m 12 s], Gesamtzahl 1/1, „Der Testlauf war erfolgreich", Exit-Code 0** — ohne jede Codeänderung |
| Zweiter unabhängiger isolierter Retry | Gleicher Filter, erneut ausgeführt (Log `/tmp/retry2-simulator-finalrunde.log`) | **Bestanden [1 m 11 s], Gesamtzahl 1/1, „Der Testlauf war erfolgreich", Exit-Code 0** — ohne jede Codeänderung |
| App-Log-Diagnose des Ausfalls | `src/Softwareschmiede.App/bin/Debug/net11.0-windows10.0.17763.0/logs/softwareschmiede-20261221.log` | Kein `[ERR] MainWindow konnte nicht angezeigt werden.`, keine Startup-/XamlParseException; Aufgaben A/B liefen nachweislich (Logzeilen 39648 ff., 39704, 39746, 39755); Übergangsfenster bis Test-Teardown sichtbar (39764, 39774, 39794) |
| Pflicht-E2E grün | Testausgabe der OsInterface-Lane | `Bestanden … End2EndTest.ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E [21 s]` |
| Pflicht-Pluginwechsel-E2E grün | Testausgabe der OsInterface-Lane | `Bestanden … End2EndTest.ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E [1 m 6 s]` |
| Vorab bekannte Umgebungs-Flakes | Testausgabe der OsInterface-Lane | Alle drei **bereits im Gesamtlauf bestanden**, kein Retry nötig: `ScmEvents_QueueReceptionDispatchAndReplies_UseRealPipeline` [6 m 5 s], `General_UpdateStartvarianten_E2E` [3 m 25 s], `General_DatabasePathSwitch_E2E` [25 s] |
| Übersprungene OsInterface-Tests (12) | Skip-Begründungen im Lauf-Log | 5× `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` (bestätigte Sandbox-Limitation, ehrlich „Skipped" statt falschem Timeout); 6× explizit aktivierbare reale Copilot-/Devin-CLI- bzw. Zertifizierungsläufe; 1× explizit aktivierbare Devin-ACP-Evidenzprobe — jeweils mit dokumentierter Skip-Begründung |
| Reale MCP-Abnahme | Abnahmeprozess mit produktivem `OrchestrationMcpServer`, produktiver Tool-Service-Pipeline, Loopback-HTTP und echter SQLite-DB; Artefakt `docs/features/projekt-ereignisverarbeitung-schritt-1-projekt-schalter/mcp-abnahme-endrunde.log` | `DISABLED_CALL_ERROR_CODE=ORCHESTRATION_DISABLED`, `DISABLED_CALL_LEAKS_EVENT_DATA=False`, `WORK_ITEMS_CALL_OK=True`, `ENABLED_CALL_EVENT_VISIBLE=True`, `REVOKED_CALL_STATUS=401`, **`MCP_ABNAHME=PASS`** |
| Reale UI-Abnahme + Screenshots | FlaUI-gesteuerte reale App-Instanzen des OsInterface-Laufs; 12 Screenshots in `docs/features/projekt-ereignisverarbeitung-schritt-1-projekt-schalter/screenshots/` | Szenario-Ergebnisse und Sichtprüfung s. o. — alle Bestanden/Unauffällig |
| Migration/Default | `src/Softwareschmiede/Migrations/20261220190810_AddProjectSmartOrchestrationEnabled.cs:18` | `defaultValue: false` direkt in der Migrationsdatei verifiziert |
| Harness-Opt-ins für aktivierte Bestandspfade | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSessionHarness.cs:71`, `RealCopilotOrchestrationChainTests.cs:122`, `RealDevinOrchestrationChainTests.cs:249` | `SmartOrchestrationEnabled = true` in den produktivnahen Harness-/Real-CLI-Seeds verifiziert; dadurch testen Bestandspfade weiterhin den aktivierten Modus statt versehentlich den abgeschalteten Pfad |
| Testabdeckung | Projektspezifische Lanes ohne Coverage-Collector | Abdeckung: Nicht messbar |

## Zusammenfassung

Stabile Lane (`Category!=OsInterface`):

- Gesamt: 3816
- Bestanden: 3813
- Fehlgeschlagen: 0
- Übersprungen: 3 (Linux/macOS-Plattformtests auf Windows — erwartetes Verhalten)

OsInterface-Lane (`Category=OsInterface`):

- Gesamt: 128
- Bestanden: 115 (zzgl. derselbe eine Ausfall zweimal im isolierten Retry bestanden: `Simulator_PluginswitchProjectdefaultWorkitemstartAndNavigation_E2E`)
- Fehlgeschlagen: 1 im Gesamtlauf (featurefremde testseitige Synchronisationslücke/Timing-Flake, zweimal im Retry grün — siehe Fehlgeschlagene Tests)
- Übersprungen: 12 (5× ConPTY-Sandbox-Skip gemäß Projektregel, 6× explizit aktivierbare reale CLI-/Zertifizierungsprobes, 1× explizit aktivierbare Devin-ACP-Evidenzprobe)

## Testabdeckung

**Abdeckung:** Nicht messbar

Die projektspezifischen Testlanes wurden ohne Coverage-Collector ausgeführt. Aussagekräftige Belege der Feature-Abdeckung liegen über die vollständig bestandenen Unit-/Integrations- und E2E-Tests sowie die echte MCP-Protokollabnahme vor (s. E2E-Abdeckung, reale End-to-End-Abnahme und Ausführungsnachweise).

## Fehlende Tests

Keine ermittelbar ohne Coverage-Daten; alle in dieser Iteration neuen oder geänderten Produktivcode-Pfade besitzen korrespondierende grüne Tests: 6/6 `ProjectOrchestrationSmartEnabledTests`, der MCP-Filtertest `ListProjectEvents_DisabledProject_ExposesNoEventData_UntilReactivation`, beide Initialprompt-Variantentests, Ingestion-/Pull-/Persistenztests sowie beide Pflicht-E2Es. Die einzige erkannte offene Härtung ist kein fehlender Feature-Test, sondern die oben dokumentierte testseitige Wartebedingung im featurefremden `E2E_TaskSwitchViaMenu`-Hilfsfluss.
