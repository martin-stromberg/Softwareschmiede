# Test-Ergebnisse

Stand: 2026-12-26

## Ergebnis

**Status:** Feature- und Regressionsnachweis bestanden; die reguläre Gesamtlane ist vollständig grün. Die OS-Interface-Lane enthält zwei nachgewiesen vorab existierende, nicht featurebezogene Loopback-Stub-Ausfälle der fensterbasierten Devin-/Pluginwechsel-E2E-Tests; alle anderen 115 OS-Interface-Tests bestanden.

Die zwei Ausfälle sind keine neuen Schritt-13-Regressionen: Sie scheitern an derselben Aktivierungsfalle wie bereits in Schritt 12 dokumentiert und bit-identisch auf dem damaligen Basis-Commit `e65c47a9` nachgewiesen. Der aktuelle App-Log zeigt erneut, dass die Aktivierung der smarten Orchestrierung vor jedem Agentenstart abgelehnt wird, weil der Probe-Abruf der smarten Arbeitsaufträge gegen den Loopback-Status-Server-Stub die Pending-Schnittstelle nicht findet („Der SCM-Arbeitsauftrag wurde auf dem Status-Server nicht gefunden"). Die Schritt-13-Transkriptverarbeitung ist in diesen beiden Läufen daher gar nicht erst beteiligt.

## Fehlgeschlagene Tests im finalen OS-Interface-Lauf

1. `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` — Timeout beim Warten auf `session/end`.
2. `Settings_ProcessingMode_DevinProbeWaitCancelAndGate_E2E` — Timeout beim Warten auf `certification-start plugin=devin-acp`.

Gemeinsame Ursache nach aktuellem Log und Schritt-12-Vorabnachweis: Loopback-Stub-/Umgebungsproblem bei der Aktivierung der smarten Orchestrierung, nicht die Transkriptkonsolidierung. Beide Tests sind in dieser Sandbox bekanntermaßen nicht grün; in CI werden fensterbasierte WPF-E2E-Tests ohnehin über `SOFTWARESCHMIEDE_SKIP_WPF_E2E_TESTS=1` getrennt behandelt.

## E2E-Abdeckung

| Szenario aus `plan.md` / Akzeptanzmatrix | Test / Nachweis | Ergebnis |
|---|---|---|
| Tokenweise Fragmente werden zu einer persistenten Agentenkarte konsolidiert; bereits während des Turns durable sichtbar; keine Einzelfragmente wie `EDE_DEVIN_OR`/`CHESTRATOR_PROFILE` als eigene Zeilen | `ProjectOrchestrationTranscriptConsolidationTests.Turn_ShouldPersistConsolidatedAgentAndToolRows_WhileTurnIsStillRunning` über echtes SQLite-Harness | Bestanden |
| Werkzeugstart und `tool_call_update` bleiben über `CorrelationId` in einer fortgeschriebenen Zeile | Derselbe Integrationsnachweis mit `tool-42` | Bestanden |
| TurnId/Sequence/GroupId/CorrelationId durable, geordnet und eindeutig; kuratierte Ereigniseingabe liegt sequenziell vor der Antwort | Derselbe Integrationsnachweis | Bestanden |
| Neustart/Replay erzeugt keine Duplikate; `session/load` bleibt nachgewiesen | `ProjectOrchestrationTranscriptConsolidationTests.Restart_ShouldNotDuplicateConsolidatedRows_FromReplayedUpdates` | Bestanden |
| Kuratierte Ereigniszeilen ohne Boundary-Marker, Host-Prompt oder Rohpayload; fehlende/beschädigte Felder neutral | `ProjectOrchestrationEventTranscriptCuratorTests` | Bestanden |
| Alte Fragmente/Event-Batches/Host-Prompts werden nur leseseitig zusammengeführt, kuratiert oder neutralisiert; Originalzeilen bleiben unverändert | `ProjectOrchestrationTranscriptCompatibilityTests`, `ProjectOrchestrationInsightTranscriptCompatibilityTests` | Bestanden |
| Permission-Notice-Regression und Detailmapping | erweiterte `ProjectOrchestrationTranscriptMapperTests` | Bestanden |
| Reale UI: Sichtbarkeit, Opt-in, kuratierter Verlauf, Zwischenprompt, Größenvalidierung, projektbezogener Prompt, Pause/Bündelung, Auditfilter, Deaktivierung | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Bestanden (fokussiert erneut: 25 s) |

Der konsolidierte featurenahe Lauf aus Mapper-, Curator-, Kompatibilitäts-, Insight-, Host- und SQLite-Integrations-Tests umfasste **41 erfolgreiche Tests, 0 Fehler, 0 übersprungen** in 25 s.

## Reale End-to-End-Abnahme

Die reale FlaUI-Abnahme `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` wurde gegen eine echte gestartete `Softwareschmiede.App.exe` und ihre reale Testdatenbank ausgeführt. Sie wurde nach der finalen Implementierung fokussiert erneut ausgeführt:

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E" --nologo
Bestanden! : Fehler: 0, erfolgreich: 1, übersprungen: 0, gesamt: 1, Dauer: 25 s
```

Der Test deckt in einer einzigen realen App-Instanz ab:

1. klassischer Modus verbirgt die Orchestrierungskachel,
2. Neustart mit durable vorgehaltenem Ereignis und zunächst deaktiviertem Projekt-Schalter,
3. Aktivierung über die UI und Fortsetzung ohne Neustart,
4. sichtbarer kuratierter Verlauf mit „Issue erstellt" und ohne `BEGIN_UNTRUSTED_EVENT_DATA_`,
5. Zwischenprompt-FIFO und durable quittierte Zustellung,
6. 64-KiB-Ablehnung bei Zwischenprompt und Projekt-Prompt ohne Trunkierung,
7. Pause ohne Zustellung und gemeinsame Batchzustellung nach Pausenende,
8. sichtbare kuratierte Zeilen beider Pausenereignisse,
9. Auditfilter,
10. Deaktivierung mit persistentem Schalterzustand.

Für die neue fachliche Ereignisdarstellung seedet `AppendPendingEventAsync` jetzt eine realistische normalisierte Vertrags-Payload (`reference.titleOrName`, `repository.fullName`, `sender.login`). Dadurch prüft die Abnahme die kuratierte Anzeige und nicht mehr das unerwünschte Durchscheinen roher EventKeys als Verlaufstext.

## Sichtprüfung der Abnahme-Screenshots

Alle neun erzeugten Screenshots in `acceptance/` wurden selbst geöffnet und visuell geprüft:

- `orch-01-hidden-classic.png`: klassische Ansicht ohne Orchestrierungskachel,
- `orch-02b-smart-toggle-active.png`: aktivierter Projektschalter und verständlicher Statustext,
- `orch-02-session-history.png`: initialer Verlauf mit kuratierter Ereigniskarte und Agentenantwort,
- `orch-03-intermediate-prompt.png`: Anwenderkarte, Agentenantwort und Zwischenprompt-Verlauf,
- `orch-04-project-prompt.png`: Promptbereich und zugestellter Zwischenprompt,
- `orch-05-paused.png`: pausierter Zustand mit bisherigem Verlauf,
- `orch-06-resumed-batch.png`: zwei kuratierte Ereigniszeilen mit Batch-Kennung und anschließender Agentenkarte,
- `orch-07-audit-filter.png`: Auditbereich mit wirksamem Freitextfilter,
- `orch-08-smart-toggle-disabled.png`: deaktivierter Projektschalter mit bestehendem Verlauf.

Sichtbefund: keine abgeschnittenen Verlaufstexte, keine technischen Boundary-Marker oder Host-Promptbestandteile, keine überlagernden Bedienelemente; die Ereignis-Badges sind lesbar und farblich konsistent zur bisherigen Ereigniskategorie. Details stehen in `review-usability.md`.

## Ausführungsnachweise

| Behauptung / Nachweis | Selbst ausgeführter Befehl oder geprüftes Artefakt | Ergebnis / Beleg |
|---|---|---|
| Vollständiger Build vor den Tests | `dotnet build Softwareschmiede.slnx --nologo` | Exit 0; `0 Warnung(en)`, `0 Fehler`; Dauer 2,51 s |
| Reguläre stabile Gesamtlane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | Exit 0; `Fehler: 0, erfolgreich: 3970, übersprungen: 3, gesamt: 3973, Dauer: 7 m 10 s` |
| OS-Interface-Lane separat | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"` | Exit 1 nur wegen der zwei oben benannten vorab existierenden E2E-Ausfälle; `Fehler: 2, erfolgreich: 115, übersprungen: 12, gesamt: 129, Dauer: 23 m 54 s` |
| Featurenahe Tests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~ProjectOrchestrationTranscriptConsolidationTests|FullyQualifiedName~ProjectOrchestrationEventTranscriptCuratorTests|FullyQualifiedName~ProjectOrchestrationTranscriptCompatibilityTests|FullyQualifiedName~ProjectOrchestrationInsightTranscriptCompatibilityTests|FullyQualifiedName~ProjectOrchestrationTranscriptMapperTests|FullyQualifiedName~ProjectOrchestrationSessionHostTests" --nologo` | Exit 0; `Fehler: 0, erfolgreich: 41, übersprungen: 0, gesamt: 41, Dauer: 25 s` |
| Reale Orchestrierungs-UI-Abnahme | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E" --nologo` | Exit 0; `Fehler: 0, erfolgreich: 1, übersprungen: 0, gesamt: 1, Dauer: 25 s` |
| Format | `dotnet format Softwareschmiede.slnx --verify-no-changes` | Exit 0, keine Ausgabe |
| EF-Migration wird real angewendet | App-Log `src/Softwareschmiede.App/bin/Debug/net11.0-windows10.0.17763.0/logs/softwareschmiede-20261226.log` | Mehrfach `Applying migration '20261225223803_AddOrchestrationTranscriptConsolidation'`; u. a. 01:19:01 während der finalen fokussierten realen Abnahme |
| Keine neue Abhängigkeit | `git diff` über Projektdateien / `license-check.md` | Keine `.csproj`-, `.props`- oder `.targets`-Änderung; kein Paketdiff |

## Hinweis zur Ausführungstechnik

Die Testkommandos wurden nicht absichtlich als Hintergrundtasks gestartet. Das Ausführungswerkzeug stellte langlaufende synchron gestartete Kommandos nach wenigen Sekunden selbst auf Hintergrundbeobachtung um; jeder Lauf wurde anschließend bis zum tatsächlichen Prozessende weiter synchron beobachtet und nicht parallel zu einem zweiten `dotnet test` gestartet.

## Analyse der zwei OS-Interface-Ausfälle

1. **`ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E`** scheiterte nach 40 s in `WaitForFileTextAsync(..., "session/end")` (`E2E_ProjectOrchestration.cs:279`). Im App-Log um 01:07:54 steht die Ablehnung der smarten Aktivierung: Der Probe-Abruf habe die Pending-Schnittstelle auf dem Status-Server nicht gefunden; der SCM-Arbeitsauftrag sei auf dem Status-Server nicht gefunden. Ohne erfolgreiche Aktivierung startet der zu beendende Orchestrierungs-Host gar nicht, weshalb `session/end` nicht rechtzeitig erscheinen kann.
2. **`Settings_ProcessingMode_DevinProbeWaitCancelAndGate_E2E`** scheiterte nach 23 s in `WaitForFileTextAsync(..., "certification-start plugin=devin-acp")` (`E2E_SettingsProcessingModeTests.cs:181`). Um 01:12:58 steht im App-Log dieselbe vorherige Aktivierungsablehnung wegen der nicht gefundenen Pending-Schnittstelle. Der erwartete Zertifizierungsstart liegt hinter diesem Gate.

Der Schritt-12-Abschlussbericht dokumentiert zusätzlich, dass beide Tests bit-identisch auch auf dem Basis-Commit `e65c47a9` scheiterten. Dort wurden sie als vorab existierende Umgebungs-/Stub-Thematik eingestuft. Die aktuelle Schritt-13-Änderung betrifft weder `SmartOrchestrationPullProbe` noch das Aktivierungs-Gate noch den Loopback-Status-Server-Stub.

## Zusammenfassung der finalen Zahlen

### Reguläre Lane

- Gesamt: 3973
- Bestanden: 3970
- Fehlgeschlagen: 0
- Übersprungen: 3

### OS-Interface-Lane

- Gesamt: 129
- Bestanden: 115
- Fehlgeschlagen: 2 (beide oben analysiert, vorab existierend/umgebungsbedingt)
- Übersprungen: 12

### Zusätzlich fokussiert

- Featurenahe konsolidierte Tests: 41/41 bestanden
- Reale Orchestrierungs-UI-Abnahme: 1/1 bestanden

## Testabdeckung / fehlende Tests

Keine separate Coverage-Instrumentierung wurde für diesen Abschluss benötigt; der verbindliche Plan verlangte die beiden Lanes, die featurenahen Integrationsnachweise und die reale End-to-End-Abnahme. Diese Nachweise liegen vor. Die zentralen neuen Pfade sind direkt benannt abgedeckt:

- `ProjectOrchestrationTranscriptTurnBuffer`: SQLite-Integrationstest für In-turn-Persistenz, Fortschreibung, Text-/Gedankengruppen, Werkzeugkorrelation und Sequence,
- `ProjectOrchestrationEventTranscriptCurator`: repräsentative, fehlende und beschädigte Normalpayloads sowie verbotene Inhalte,
- `ProjectOrchestrationTranscriptCompatibility`: Legacy-Fragmente, technische Host-Prompts, auflösbare und nicht auflösbare Event-Batches,
- `ProjectOrchestrationInsightService`: echte Leseschicht inklusive aufbereiteter Klone,
- Replay-/Neustartpfad: dedizierte SQLite-/Managerintegration.

Keine bewusst ungetestete neue Produktivfunktion bekannt.

## Ehrliche Grenzen

- Der zeitnahe Pump ist nicht tokenweise synchron. Ein harter Prozessverlust unmittelbar zwischen Drain und nächstem Save kann noch nicht entnommene Backend-Speicherupdates nicht rekonstruieren; das ist die im Plan dokumentierte Grenze des destruktiven `DrainUpdates`-Vertrags. Turn-Ende und kontrollierte Fehler haben dagegen einen finalen Drain.
- Die zwei oben genannten fensterbasierten E2E-Ausfälle bleiben als separate, vorab existierende Umgebungs-/Stub-Baustelle bestehen. Sie wurden nicht durch auftragsfremde Produktänderungen in diesem Schritt verdeckt oder „repariert".
