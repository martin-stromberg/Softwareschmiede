# Test-Ergebnisse

Stand: 2026-12-23

## Ergebnis

**Status:** Keine Fehler

Die verbindliche nicht-instrumentierte stabile Gesamtlane ist nach dem vollständigen Build vollständig grün. Zwei zusätzliche Beobachtungsläufe zeigten jeweils einen nicht featurebezogenen, nicht reproduzierbaren Umgebungs-/Timing-Ausfall; beide betroffenen Tests wurden unabhängig fokussiert bestanden und die finale stabile Gesamtlane enthielt keinerlei Fehler. Details stehen im Abschnitt `Beobachtete nicht abschließende Ausfälle`.

## Fehlgeschlagene Tests

Keine im finalen verbindlichen Teststand.

## E2E-Abdeckung

Es wurde keine neue Benutzer-Oberfläche und kein neuer sichtbarer UI-Fluss eingeführt; daher existiert kein geplanter FlaUI-/Screenshot-E2E-Test. Die geplanten Ende-zu-Ende-Nachweise des Plans liegen auf Protokoll- und Prozessebene gegen den echten stdin/stdout-`Softwareschmiede.AcpTestServer` vor.

| Szenario aus `plan.md` | Test / Nachweis | Ergebnis |
|---|---|---|
| Klassische/Worker-`AcpSession` ohne UI-Subscriber: Permission wird automatisch mit `allow_once` beantwortet, Turn endet, Audit entsteht | `AcpSessionServiceTests.SendPrompt_UnattendedExitPlanModePermission_AutoGrantsAllowOnceAgainstRealServer` (realer Testserverprozess) plus reale Abnahme unten | Bestanden |
| UI-lose Orchestrierungshülle: Permission wird automatisch beantwortet, Diagnose zählt granted, drainbares hostgeneriertes Audit entsteht | `OrchestratedAcpSessionShellTests.PromptAsync_PermissionRequestIsAutoGrantedCountedAndAuditedSecretFree` plus reale Abnahme unten | Bestanden |
| Angemeldete UI bleibt manuell | `AcpSessionTests.RequestPermission_AttendedSubscriber_StaysPendingUntilManualResponse` und bestehende manuelle Permission-/Status-Tests | Bestanden |
| Beste Allow-Auswahl / keine Allow-Option / Wiederholung | `AcpSessionTests` (neue unattended-Tests), `ProjectOrchestrationTranscriptMapperTests`, Composer-/Adaptertests | Bestanden |

Der konsolidierte fokussierte Lauf dieser featurenahen Unit-/Integrationstests umfasste `AcpSessionTests`, `OrchestratedAcpSessionShellTests`, `ProjectOrchestrationTranscriptMapperTests`, `ScmAcpPromptSessionAdapterTests` und `OrchestrationPromptComposerTests`: **82 erfolgreich, 0 fehlgeschlagen, 0 übersprungen**.

## Reale End-to-End-Abnahme

Die Abnahme wurde nicht nur über das Test-Framework, sondern über ein reales temporäres Harness ausgeführt, das die produktiven Host-Klassen direkt gegen den realen `Softwareschmiede.AcpTestServer.exe`-Prozess startete und die JSON-RPC-/Prozessartefakte schrieb. Der vollständige Harness-Quelltext ist als Nachweis unter `acceptance/AcceptanceHarness.Program.cs` und `acceptance/AcceptanceHarness.csproj` abgelegt; er ist kein Produktivbestandteil.

Ausgeführter Befehl (rekonstruierbar; das Projekt wurde im temporären Verzeichnis `%TEMP%\sws-permission-acceptance-harness` erzeugt und anschließend als Quellartefakt kopiert):

```powershell
dotnet run --project "$TEMP/sws-permission-acceptance-harness/sws-permission-acceptance-harness.csproj" -- `
  "D:\Repositories\softwareschmiede-wt-schritt-12\src\Softwareschmiede.AcpTestServer\bin\Debug\net11.0\Softwareschmiede.AcpTestServer.exe" `
  "D:\Repositories\softwareschmiede-wt-schritt-12\docs\features\projekt-ereignisverarbeitung-schritt-12-permission-autoresponse\acceptance"
```

Konsolenresultat:

```text
ACCEPTANCE-PASS worker-unattended-acp: Turn abgeschlossen, selected/allow_once transportiert, Audit vorhanden
ACCEPTANCE-PASS orchestrated-unattended-acp: Turn abgeschlossen, Diagnose 1/1/0, hostgeneriertes Audit, Frame-Log selected/allow_once
ACCEPTANCE-PASS: beide realen Prozessabnahmen bestanden
```

| Szenario | Durchgeführt über | Ergebnis |
|---|---|---|
| Happy Path Worker/klassisch unbeaufsichtigt inklusive explizit benanntem `exit_plan_mode`: Prompt → Permission Request → hostseitige `selected`/`allow_once`-Antwort → Turn-Ende → Audit | Produktive `AcpSessionService`/`AcpSession` gegen echten stdin/stdout-Testserverprozess, ohne `InteractionRequested`-Subscriber | Bestanden |
| Orchestrierungs-Happy-Path: `session/new` → Prompt → Permission Request → hostseitige `selected`/`allow_once`-Antwort → Diagnose 1/1/0 → drainbares hostgeneriertes Audit | Produktive `OrchestratedAcpSessionFactory`/`OrchestratedAcpSession` gegen echten stdin/stdout-Testserverprozess | Bestanden |

Selbst geprüfte Nachweisartefakte:

- `acceptance/worker-acp-transcript.ndjson`: Zeile 14 zeigt den eingehenden `session/request_permission` mit Titel `exit_plan_mode`; Zeile 16 zeigt das strukturierte `permission_auto_response`-Audit mit `decision=granted`, `reason=unattended_session`, `optionId=allow_once`; Zeile 17 zeigt die korrelierte ausgehende `session/request_permission.response` mit `outcome=selected` und `optionId=allow_once`; Zeilen 20/21 zeigen die anschließende Agenten-Abschlussnachricht `ACP_TEST_DONE`.
- `acceptance/orchestrated-acp-frames.ndjson`: Zeile 4 enthält `"outcome":{"outcome":"selected","optionId":"allow_once"}`.
- `acceptance/orchestrated-host-permission-decision.json`: enthält `decision=granted`, `reason=unattended_session`, `optionId=allow_once`, `optionKind=allow_once` und den kuratierten Titel, nicht die rohe Optionsliste.

## Sichtprüfung der Abnahme-Screenshots

**Status:** Nicht erforderlich

Begründung: Die Anforderung enthält keine neue oder geänderte Benutzer-Oberfläche und die reale Abnahme umfasste keine UI-Szenarien. Es wurden keine Abnahme-Screenshots erzeugt; eine Sichtprüfung nicht vorhandener Screenshots wäre keine echte Prüfung. Die bestehende Berechtigungskarte für angemeldete Sessions wurde nicht verändert.

## Ausführungsnachweise

| Behauptung / Nachweis | Selbst ausgeführter Befehl oder geprüftes Artefakt | Ergebnis / Beleg |
|---|---|---|
| Vollständiger Build vor den Tests | `dotnet build Softwareschmiede.slnx --nologo` | Exit 0; Ausgabe `0 Warnung(en)`, `0 Fehler`; verstrichene Zeit `00:00:01.74` |
| Stabile Lane final | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --nologo` | Exit 0; `Fehler: 0, erfolgreich: 3951, übersprungen: 3, gesamt: 3954, Dauer: 7 m 18 s` |
| Featurenahe Tests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~AcpSessionTests|FullyQualifiedName~OrchestratedAcpSessionShellTests|FullyQualifiedName~ProjectOrchestrationTranscriptMapperTests|FullyQualifiedName~ScmAcpPromptSessionAdapterTests|FullyQualifiedName~OrchestrationPromptComposerTests" --nologo` | Exit 0; `Fehler: 0, erfolgreich: 82, übersprungen: 0, gesamt: 82, Dauer: 4 s` |
| Relevante OS-Interface-ACP-Tests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~AcpSessionServiceTests" --nologo` | Exit 0; `Fehler: 0, erfolgreich: 20, übersprungen: 0, gesamt: 20, Dauer: 7 s`; enthält den realen `exit_plan_mode`-Auto-Response-Test |
| Format | `dotnet format Softwareschmiede.slnx --verify-no-changes` | Exit 0, keine Ausgabe |
| Reale Abnahme | temporäres Harness wie oben; Artefakte unter `acceptance/` | Beide Szenarien bestanden; konkrete Artefaktzeilen oben benannt |
| Coverage | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --collect:"XPlat Code Coverage" --results-directory "$TEMP/sws-coverage-schritt12" --logger "console;verbosity=normal" --nologo` | Coverage-XML erzeugt; Gesamt: line-rate `0.8899` (88,99 %), branch-rate `0.6353` (63,53 %), `115670/129979` Zeilen; Auswertung in `acceptance/coverage-summary.txt` |
| Coverage-Auswertung | `acceptance/coverage-summary.txt` und Cobertura-XML `C:\Users\Martin\AppData\Local\Temp\sws-coverage-schritt12\d31e4a92-4461-4d13-a685-0b1b19a64745\coverage.cobertura.xml` | XML mit `xml.etree.ElementTree` ausgewertet; geänderte zentrale Dateien: `AcpPermissionRequestPolicy.cs` 100 %, `ProjectOrchestrationTranscriptMapper.cs` 92,13 %, `OrchestrationPromptComposer.cs` 98,71 %, `AcpSession.cs` 80,97 % |

## Beobachtete nicht abschließende Ausfälle

Diese Ausfälle werden transparent dokumentiert, gelten aber nicht als finaler Teststand, weil sie fokussiert und/oder im finalen Gesamtlauf bestanden wurden:

1. Erster nicht-instrumentierter stabiler Gesamtlauf: `DevinControlledCompletionTests.DevinControlledCompletion_DrainsInflightAndEndsSessionWithTokenRevokedAndRootDeleted` schlug mit einem 60-s-Timeout beim Start des in-flight Turns fehl (`Fehler: 1, erfolgreich: 3950, übersprungen: 3, gesamt: 3954`). Der Test selbst dokumentiert in `src/Softwareschmiede.Tests/Infrastructure/Orchestration/DevinControlledCompletionTests.cs:55-57`, dass der reale Prozessstart im vollständig parallelen Regressionslauf erheblich verzögert sein kann. Fokussierte Wiederholung: **1 erfolgreich, 0 fehlgeschlagen in 4 s**. Der finale stabile Gesamtlauf war anschließend vollständig grün.
2. Coverage-instrumentierter Gesamtlauf: `TerminalControlTests.Selection_NormalScroll_KeepsLogicalRowAndCopyText` las die Zwischenablage einmal leer (`Expected ... "zweite" ... but ""`), Gesamtzähler `Bestanden: 3950, Nicht bestanden: 1, Übersprungen: 3`. Der Test steht in keiner Beziehung zur Permission-/ACP-Änderung und war im nicht-instrumentierten finalen Gesamtlauf bereits bestanden. Zusätzliche fokussierte Wiederholung ohne Coverage: **1 erfolgreich, 0 fehlgeschlagen in 284 ms**. Das Coverage-XML wurde dennoch vollständig erzeugt und ausgewertet.

## Zusammenfassung

Verbindlicher finaler stabiler Lauf:

- Gesamt: 3954
- Bestanden: 3951
- Fehlgeschlagen: 0
- Übersprungen: 3

Zusätzlich:

- Featurenahe konsolidierte Tests: 82/82 bestanden
- Relevante OS-Interface-ACP-Tests: 20/20 bestanden
- Reale Prozessabnahme: 2/2 Szenarien bestanden

Die drei Übersprungenen im stabilen Lauf sind die bekannten plattform-/umgebungsbedingten Skip-Meldungen; der Lauf wurde mit dem hier vorgeschriebenen `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ausgeführt.

## Testabdeckung

**Abdeckung:** 88,99 % Zeilen (63,53 % Branches), gemessen mit XPlat Code Coverage im stabilen Filter; Auswertung und geänderte Dateien unter `acceptance/coverage-summary.txt`.

Relevante geänderte Dateien unter 80 % Zeilenabdeckung:

| Datei | Abdeckung | Einordnung |
|---|---:|---|
| `src/Softwareschmiede/Infrastructure/Orchestration/OrchestratedAcpSession.cs` | 77,01 % | große, vorhandene Prozess-/Teardown-/Recovery-Hülle; der neue Permission-Pfad ist durch Unit-, Integrations- und reale Prozessnachweise abgedeckt |
| `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationCertifier.cs` | 12,58 % | realer Copilot-Zertifizierer ist bewusst opt-in-/umgebungsgebunden und nicht Teil der regulären Lane |
| `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationRealServerCertifier.cs` | 0,00 % | realer Server-Zertifizierer ist bewusst opt-in-/umgebungsgebunden und lief nicht; die Änderung betraf nur die semantische Zählerverwendung |
| `src/Softwareschmiede.AcpTestServer/Program.cs` | 73,29 % | Testwerkzeug, kein Produktivcode |

## Fehlende Tests

Quelle: `Coverage-Daten`

- Keine fehlende Testdatei oder 0-%-Abdeckung bei der neuen zentralen Policy `AcpPermissionRequestPolicy.cs` (100 % Zeilenabdeckung) oder beim Transcript-Mapping.
- Die oben genannten niedrigen Abdeckungen betreffen vorhandene, umgebungs-/opt-in-gebundene Zertifizierungs- und Prozesspfade beziehungsweise das Testwerkzeug. Sie sind keine neu eingeführten ungetesteten Featurepfade.

## Residuen-Nacharbeit der unabhängigen Abnahme

Die unabhängige Abnahme endete mit „abgenommen mit Residuen". Nachbearbeitet wurde:

- **Befund 1 (behoben):** `AcpSession.InteractionRequested` ist jetzt ein benachrichtigungsfähiges
  Event mit custom add/remove-Accessoren. Wird der letzte Subscriber entfernt, während noch
  Interaktionen pendeln, werden diese mit derselben `AcpPermissionRequestPolicy` nachbeantwortet —
  inklusive Audit-Eintrag mit maschinellem Grund `supervision_ended` und sichtbarem Hinweis
  „Aufsicht beendet ohne Antwort". `OrchestratedAcpSession` ist nicht betroffen: Diese Hülle hat kein
  Subscriber-Modell und beantwortet jede Anfrage definitionsgemäß sofort zum Eingangszeitpunkt
  (unbeaufsichtigt per Konstruktion) — ein analoges Verhungern ist dort unmöglich.
  Neue Tests in `AcpSessionTests`: `RequestPermission_LastSubscriberRemoved_AutoAnswersPendingAndAudits`,
  `InteractionSubscriberRemoved_WithoutPendingInteractions_NothingHappens`,
  `RequestPermission_SubscriberRemovedAfterManualAnswer_NoDoubleAnswer` (Doppelbeantwortungs-Schutz).
- **Befund 4 (behoben, Minimal-Fix):** Der Klick auf eine bereits anderweitig beantwortete
  Berechtigungskarte schlägt in `AcpSessionViewModel` nicht mehr mit einer endlos wiederholbaren
  Fehlermeldung fehl. Stattdessen wird die stale Karte geschlossen und der Verlauf erhält einen
  kurzen Hinweis („Die Berechtigungsanfrage wurde bereits anderweitig beantwortet."). Neuer Test:
  `AcpSessionViewModelTests.PendingInteraction_AlreadyAnsweredElsewhere_ClosesCardWithNotice`.
- **Befunde 2, 3 und 5 (dokumentiert, bewusst akzeptierte Restrisiken):** „Beaufsichtigt ohne Mensch"
  (UI-Subscription ≠ tatsächliche Antwortbereitschaft; Nutzerentscheidung 1), Race bei gerade
  öffnender UI (schmales, dynamisches Auto-Grant-Fenster) und einstufiges Sicherheitsniveau
  (Schutz allein über Profil-Exklusion plus `smart`-mode-Deny-Regeln; Nutzerentscheidung 2) sind im
  Abschnitt „Restrisiken (bewusst akzeptiert)" der `plan.md` begründet festgehalten.

## OS-Interface-Nacharbeit

Anlass: PR-#599-CI (OS-Interface-Lane, Job 158530115731) schlug in drei Tests der Datei
`src/Softwareschmiede.Tests/Application/Services/AiExecutionServiceAcpTests.cs` fehl —
jeweils `WaitUntilAsync`-Timeout („der erwartete ACP-Zustand muss erreicht werden"), weil
`session.PendingInteraction` nie sichtbar wurde.

### Fehleranalyse je Test

Gemeinsame Ursache: Alle drei Tests starten echte ACP-Prozesse **ohne** `InteractionRequested`-Subscriber.
Das ist seit Schritt 12 definitionsgemäß eine *unbeaufsichtigte* Session: Der hostseitige Auto-Response
(`AcpSession.HandleIncomingRequestAsync`, keine Subscriber → `AcpPermissionRequestPolicy` beantwortet synchron
zum Eingangszeitpunkt) schließt die Berechtigungsanfrage sofort — sie pendelt niemals beobachtbar. Die alte
Testprämisse „Permission pendelt von allein" existierte nur in der Welt vor dem Auto-Response. Das
Produktverhalten ist in allen drei Fällen korrekt und gewollt (Issue #598); kein Produktionsfix nötig.

1. **`StopCliAsync_DuringPermission_SendsSessionCancelAndStopsProcess`** — Prämisse veraltet, kein
   Produktdefekt. Schutzintention: geordnetes Stoppen während einer *pendelnden* Permission sendet
   `session/cancel`, schließt die Permission mit `cancelled` und beendet den Prozess. Diese Intention ist
   nur in einer *beaufsichtigten* Session überhaupt erreichbar (unbeaufsichtigt gibt es korrekterweise nie
   eine pendelnde Permission). Der Stop-Pfad in `AiExecutionService.StopCliAsync` arbeitet zudem gezielt an
   `PendingInteraction` — sein Nachweis *verlangt* die beaufsichtigte Ausgangslage.
2. **`StopCliAsync_CallerCancellation_Propagates_ButProcessIsFinallyKilled`** — Prämisse veraltet, kein
   Produktdefekt. Gleiche Situation: Die pendelnde Permission ist das Szenario-Vehikel; der Test muss sie
   über einen Subscriber künstlich offen halten.
3. **`StartTerminalSession_AcpMode_StartsAcpSessionAndRecordsTranscript`** — Prämisse veraltet, kein
   Produktdefekt. Die manuelle Beantwortung per `RespondToInteractionAsync(..., "allow_once")` ist das
   beaufsichtigte UI-Szenario und benötigt ebenfalls einen registrierten Subscriber.

### Getroffene Entscheidung und Umsetzung

Kein Test war obsolet — alle drei sichern beaufsichtigte Pfade, die es in der neuen Welt weiterhin gibt und
die nicht vom bereits vorhandenen Unbeaufsichtigt-Nachweis
(`AcpSessionServiceTests.SendPrompt_UnattendedExitPlanModePermission_AutoGrantsAllowOnceAgainstRealServer`,
realer Prozess gegen denselben Testserver) abgedeckt sind. Umsetzung: Die Tests registrieren nun explizit den
nicht antwortenden Aufsichts-Subscriber `HoldPermissionOpen` — exakt das Produktionsbild der geöffneten
Taskansicht. Dadurch pendelt die Permission real, und sämtliche ursprünglichen Assertions (session/cancel im
Transkript, cancelled-Permission-Response, Prozessende trotz Aufrufer-Cancellation, manuelle
allow_once-Beantwortung, strukturierte Updates) laufen unverändert weiter. Die Begründung ist jeweils im
XML-Dokumentationskommentar des Tests festgehalten. Kein Produktionscode geändert.

### Verifikationszahlen

- Voller Build `dotnet build Softwareschmiede.slnx`: 0 Fehler, 0 Warnungen.
- Gefilterte Lane `dotnet test ... --filter "FullyQualifiedName~AiExecutionServiceAcpTests"`
  (mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`): **11/11 bestanden**, zuvor 3 Fehler.
- Gesamte OS-Interface-Lane `--filter "Category=OsInterface"`: **115 bestanden, 12 übersprungen, 2 Fehler**
  (Dauer 24 min). Die zwei Fehler sind `Settings_ProcessingMode_DevinProbeWaitCancelAndGate_E2E` und
  `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` — **nachgewiesen vorab existierend und
  unabhängig von Schritt 12**: Beide scheitern bit-identisch (gleiche Timeout-Stelle) auch auf dem
  Basis-Commit `e65c47a9` (pre-Feature, ohne `AcpPermissionRequestPolicy`) in dieser Sandbox. Indiz im
  App-Log: Die Aktivierung der smarten Orchestrierung wird verweigert, weil der Probe-Abruf gegen den
  Loopback-Status-Server-Stub mit „Arbeitsauftrag nicht gefunden"/HTTP 405 scheitert — eine
  Umgebungs-/Stub-Thematik der fensterbasierten E2E-Tests, die in der CI ohnehin über
  `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1` übersprungen werden und mit dem Permission-Auto-Response nichts
  zu tun haben. Separat zu untersuchen; nicht Gegenstand dieser Nacharbeit.
- `dotnet format Softwareschmiede.slnx --verify-no-changes`: sauber.

## TOCTOU-Fix #600

Auftragsfremder Mitbefund, hier bewusst mitbearbeitet wegen CI-Kopplung: konstruktiv bewiesene
Produktions-Race in der Ereignis-Zustellung. Der vorgelagerte Enabled-Gate in
`ProjectOrchestrationSessionHost.PrepareNextDeliveryAsync` las den Projektschalter
`SmartOrchestrationEnabled` mehrere SQLite-Roundtrips vor der eigentlichen Batchbildung; fielen
Deaktivierung und Ingestion in dieses Fenster, wurden Ereignisse eines inzwischen deaktivierten
Projekts dennoch gebündelt und zugestellt — Vertragsbruch der Schalter-Semantik.

### Fix

`ProjectOrchestrationEventStore.CreateDeliveryBatchCoreAsync` liest den Projektschalter nun
innerhalb derselben SQLite-Transaktion wie die Batchbildung erneut (Präzedenzfall:
Sammelfenster-Unterdrückung). Bei deaktiviertem oder fehlendem Projekt (fail-safe) wird kein Batch
gebildet; der durable Bestand bleibt unverändert vorgehalten und setzt nach einer Reaktivierung
sequenzgetreu fort. Die Entscheidung ist zur Batchbildung lückenlos serialisierbar, weil SQLite
Schreiber datenbankweit serialisiert.

**Entscheidung `recoveryOnly`:** Die Sperre gilt ausnahmslos auch für Recovery-Batches des
kontrollierten Abschlusses. Begründung: Der bestehende Host-Gate unterscheidet dort bewusst nicht
— sein Kommentar benennt ausdrücklich, dass die Schalterprüfung „auch für Wiederzustellungen mit
ungeklärtem Verarbeitungsstand" vollständig greift. Eine Recovery-Ausnahme im transaktionalen
Rückhalt würde genau im Race-Fenster Zustellungen freigeben, die der Gate deterministisch
verweigert. Der reguläre kontrollierte Abschluss bleibt unverändert möglich, weil der
Moduswechsel den projektbezogenen Schalter nicht verändert (kein Codepfad setzt
`SmartOrchestrationEnabled` beim Übergang auf `false`). Die Revokationslogik in
`PrepareNextDeliveryAsync` ist unverändert; `CreateDeliveryBatch*` hat produktiv genau einen
Aufrufer (per grep verifiziert).

### Verifikationszahlen

- Voller Build `dotnet build Softwareschmiede.slnx`: 0 Fehler, 0 Warnungen.
- Reguläre Lane `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter
  "Category!=OsInterface"` (synchron, mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`):
  **3955 bestanden, 3 übersprungen, 1 Fehler, gesamt 3959** (Dauer 7 min). Der eine Fehler
  (`ConsoleTestViewModelTests.StepBefore_UntilEnd_ShowsStatusCompleted`) ist ein nachgewiesen
  timing-flaky, fachlich nicht verwandter ViewModel-Test (8-ms-Überschreitung einer
  WaitUntil-Polling-Bedingung): isoliert erneut ausgeführt **bestanden**, ohne jede
  Codeänderung an dieser Stelle.
- Garantie-Nachweis `RunningHost_ShouldPauseEventDelivery_WhenDisabled_ButKeepUserPromptsAndResumeOnReactivation`:
  unverändert **bestanden**.
- Neuer deterministischer Store-Test
  `CreateDeliveryBatch_DisabledProject_NeverFormsBatch_UntilReactivation`: beweist die
  transaktionale Sperre direkt am Store ohne Timing-Rennen — deaktiviertes Projekt bildet weder
  normale noch fensterbewusste noch Recovery-Batches, der Bestand bleibt unverändert, nach der
  Reaktivierung setzt die Bündelung sequenzgetreu fort. Gesamte
  `ProjectOrchestrationEventStoreTests`: **16/16 bestanden** (inkl. des neuen Tests).
- `dotnet format Softwareschmiede.slnx --verify-no-changes`: sauber (Exit 0).
