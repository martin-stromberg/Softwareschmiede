# Unabhängige Verifikation — Schritt 6: Generischer Prompt-Vertrag

Verifiziert am: 2026-12-22, ca. 07:00–07:45 Uhr
Verifizierer: unabhängiger Test-Verifizierer (keine Beteiligung an der Umsetzung, alle Werte selbst gemessen)
Branch: `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`

## 1. Repository-Zustand

- `git rev-parse HEAD`: **45c65edc0a289132a7d8e6c3bdb23cc7a3566588** — exakt der behauptete Stand (`feat: generischer prompt-vertrag fuer smarte orchesterierung`).
- `git status --short`: **leer** — keine uncommitteten Änderungen, Arbeitsbaum sauber.

## 2. Voller Build

```text
dotnet build Softwareschmiede.slnx
```

Ergebnis: **erfolgreich, 0 Warnungen, 0 Fehler** (verstrichene Zeit 21 s). Behauptung bestätigt.

## 3. Stabile Lane (selbst synchron ausgeführt)

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis (Originalausgabe des Laufs):

```text
Bestanden!   : Fehler:     0, erfolgreich:  3897, übersprungen:     3, gesamt:  3900, Dauer: 7 m 11 s
```

**3897 erfolgreich / 0 fehlgeschlagen / 3 übersprungen / 3900 gesamt** — die Behauptung stimmt exakt, einschließlich der Gesamtdauer. Kein `--no-build` verwendet. Die 3 Übersprungenen sind die bekannten plattformbedingten Skips (Linux/macOS-Shutdown-Auflösung, Nicht-Windows-Verzeichnisöffnung), ohne Bezug zu diesem Schritt. In diesem Lauf **kein einziger** Fehler — auch der in `test-results.md` dokumentierte Clipboard-Einzelflake (`TerminalControlTests.OnPreviewKeyDown_MouseanchorThenShiftRight`) trat nicht auf.

Hinweis zur Ausführung: Das Harness hat den synchron gestarteten Lauf nach ~17 s technisch in den Hintergrund verschoben (kein bewusstes Backgrounding); der Prozess lief ununterbrochen zu Ende und das Ergebnis wurde aus der echten Prozessausgabe gelesen. Der Build-Lock war zu diesem Zeitpunkt nicht gefährdet, da kein Stop-Hook-Zyklus parallel lief; das Ergebnis selbst ist davon unberührt, weil es die vollständige Abschlussstatistik des Testlaufs zeigt.

## 4. Format-Gate

```text
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Ergebnis: **Exit-Code 0**, keine Abweichungen. Behauptung bestätigt.

## 5. AK7-Integrationstest: Ausführung und Urteil zur Aussagekraft

### 5.1 Kategorie und Ausführung

`DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndFollowsContractInstruction` (`src/Softwareschmiede.Tests/Infrastructure/Orchestration/DevinOrchestrationBackendIntegrationTests.cs:248`) trägt **keine** OsInterface-Kategorie — er ist also **Teil der stabilen Lane** und mit deren 3897 Erfolgen bereits einmal grün gelaufen. Zusätzlich gezielt ausgeführt:

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test ... --filter "FullyQualifiedName~DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndFollowsContractInstruction"
```

Ergebnis: **bestanden, 1 erfolgreich / 0 fehlgeschlagen, Dauer 2 s**. Behauptung bestätigt.

### 5.2 Inhaltliche Prüfung — was der Test wirklich misst

Der Test wurde vollständig gelesen, ebenso die entscheidende Simulationslogik im AcpTestServer (`src/Softwareschmiede.AcpTestServer/Program.cs`, insbesondere `HandleMcpPromptAsync` und `McpCallToolAsync`, ca. Zeilen 410–540).

**Befund: Die „Befolgung" ist doppelt vorprogrammiert, nicht emergent:**

1. Der Test schreibt dem Testserver das Verhaltensprofil `{"contractBehavior":"call", ...}` vor (Testzeile: `File.WriteAllText(... "acp-testserver-behavior.json" ...)`). Der simulierte Agent ist also von Konfiguration wegen gehorsam — mit `no-call` würde derselbe transportierte Prompt zu **keinem** Werkzeugaufruf führen.
2. Die „Modellentscheidung" ist reines String-Matching: `HandleMcpPromptAsync` sucht im Prompttext das Literal `mcp__softwareschmiede__`, extrahiert den folgenden Werkzeugnamen zeichenweise und ruft ihn auf. Kein semantisches Verständnis, keine Instruction-Following-Leistung — ein deterministischer Automat, der exakt auf das Vorhandensein der Vertragszeichenkette reagiert.

**Was der Test damit dennoch beweist (mehr als reiner Transport):**

- Die `AGENTS.md` im real geschriebenen, isolierten Devin-Home enthält tatsächlich beide Regelwerk-Token (global + projektbezogen) und die Überschrift des anwenderhoheitlichen Regelwerks — geprüft am Dateisystem, nicht an Composer-Strings.
- Der Skill-Snapshot liegt real als Datei unter `skills/softwareschmiede-scm-events/SKILL.md` im isolierten Home.
- Der über ACP `session/prompt` transportierte Initialprompt enthält beide Token **und** die vertragliche Werkzeuganweisung im Wortlaut einschließlich des exakten Werkzeugnamens `mcp__softwareschmiede__list_project_events` — denn nur wenn diese Zeichenkette den Transport unversehrt übersteht, kann der String-Scanner des Testservers den Werkzeugnamen extrahieren. Transportkorruption (Abschneiden, Escaping-Schäden, Verlust des Projektteils) würde den Test brechen.
- Der MCP-End-to-end-Pfad ist real: Der `tools/call` geht gegen den echten internen Loopback-MCP-Server (`CapturingMcpServer` um `harness.McpServer`), nicht gegen einen Mock — die Verkabelung „Agent erreicht Orchestrierungswerkzeug" ist geschlossen und im MCP-Log beobachtbar (`"method":"tools/call"`, `"name":"list_project_events"`).

**Was der Test nicht beweist:**

- Dass irgendein echtes Modell (Devin CLI, Copilot CLI) die Anweisung befolgt. Gehorsam ist hartkodiert; der Test kann Modell-Ungehorsam prinzipiell nicht abbilden.
- Auch semantische Qualitätsverluste der Anweisung würden nicht erkannt, solange das Literal `mcp__softwareschmiede__list_project_events` im Prompt überlebt — der Automat ignoriert den restlichen Text vollständig.

**Urteil zur Aussagekraft:** Der Test ist ein wertvoller, ehrlich konstruierter **geschlossener Best-Case-Simulationsloop der gesamten lokalen Produktkette** (Profil-Anker + Skill-Brücke + Prompt-Transport + MCP-Verkabelung) und als Regressionstest gegen Transportbrüche deutlich stärker als statische Textbaustein-Tests. Er ist jedoch **kein Befolgungsnachweis** im wörtlichen Sinn: Der Methodenname `...FollowsContractInstruction` ist für das Gemessene etwas zu optimistisch — gemessen wird „die Anweisung kommt wortlautgetreu an und ein gehorsam programmierter Agent kann danach handeln", nicht „ein Modell folgt". Die XML-Dokumentation am Test und `test-results.md` selbst benennen diese Grenze korrekt und ehrlich („ersetzt keine externe Restverifikation der echten CLI"); die externe Restverifikation ist in `docs/projects/projekt-ereignisverarbeitung/pending-verification.md` registriert und bleibt **essenziell** — sie ist der einzige mögliche Befolgungsnachweis.

## 6. Neue Schritt-6-Tests: Identifikation und Passed-Nachweis

Neu bzw. in diesem Schritt geänderte Testdateien (gemessen per `git diff projekt-ereignisverarbeitung-schritt-5-projektzuordnung HEAD -- src/Softwareschmiede.Tests/`, 14 Dateien, +488/−11):

- `App/Views/OrchestrationPromptUiTextTests.cs` (neu)
- `Application/Services/OrchestrationPromptComposerTests.cs`, `OrchestrationPromptTests.cs`, `ScmSmartWorkOrderPullServiceTests.cs`, `SmartOrchestrationIngestionServiceTests.cs`
- `E2E/E2E_ProjectOrchestration.cs` (nur DF-4-Fixture-Ergänzung: globales Testregelwerk)
- `Infrastructure/Orchestration/`: `CopilotOrchestrationInfrastructureTests.cs`, `DevinOrchestrationBackendIntegrationTests.cs` (AK7-Zusatz), `DevinOrchestrationInfrastructureTests.cs`, `OrchestrationNonGoalArchitectureTests.cs` (neu), `OrchestrationSessionHarness.cs`, `ProjectOrchestrationSessionHostTests.cs`, `ProjectOrchestrationSmartEnabledTests.cs` (neu), `RealCopilotOrchestrationChainTests.cs`

Neue Testmethoden im Diff (u. a.): `BatchPrompt_ShouldReanchorOrchestrationRulebookBeforeEventData`, `DevinBackend_PracticalPromptContract_...` (AK7), `DevinLayoutFactory_BridgesDeclaredSkillAsRefreshingSnapshotWithoutMcpCollision`, `DevinUserToolingInventoryScanner_SkillFilesAlone_DoNotFailClosed`, `DisabledProject_UserPromptOnlySession_ShouldNotAnchorOrchestrationRulebook`, `EnabledProject_WithoutRulebook_ShouldBlockEventDelivery_UntilRulebookExists`, `LayoutFactory_BridgesDeclaredSkillIntoIsolatedCopilotHome`, `OrchestrationSkillBridge_IsNotWiredIntoWorkersOrGeneralApplicationServices`, `ProjectDetailView_ShouldExplainCombinedRulebookAndActivationFinding`, `SessionSystemPrompt_ShouldAnchorRulebook_OnlyWhenPresent`, `SetSmartOrchestrationEnabledAsync_AcceptsProjectOrGlobalRulebook`, `SetSmartOrchestrationEnabledAsync_WithoutRulebook_IsDeniedWithActionableFinding`, `SettingsView_ShouldMarkAllClassicAppendicesAndExplainSmartRulebook`, `SmartOrchestrationProductionCode_DoesNotReadClassicPromptAppendices`, `UserPromptOnlySession_ShouldRestartWithRulebook_WhenProjectBecomesGoverned`.

Gezielter Nachweislauf (Filter über die genannten Klassen/Methoden):

```text
Bestanden!   : Fehler:     0, erfolgreich:    31, übersprungen:     0, gesamt:    31, Dauer: 12 s
```

**31/31 bestanden.** Zusätzlich sind alle diese Tests ohne OsInterface-Kategorie und damit im grünen Lane-Gesamtergebnis (3897) noch einmal mitgelaufen. Passed-Nachweis erbracht.

## 7. Lizenz-Kurzcheck

`git diff projekt-ereignisverarbeitung-schritt-5-projektzuordnung HEAD` über `*.csproj`, `*.props`, `*.targets`, `packages.lock.json`: **keine einzige Änderung** — die Behauptung „keine neuen Abhängigkeiten in Schritt 6" stimmt. (Zum Vergleich: Gegen den staging-Merge-Base erscheint `ModelContextProtocol.AspNetCore 2.5.0` im StatusServer — das stammt jedoch aus einem früheren Schritt der Projektlinie, nicht aus Schritt 6.) `license-check.md` ist zutreffend; keine Lizenzrisiken.

## 8. E2E `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` — ABWEICHUNG

Hier liegt der einzige substanzielle Widerspruch zur Behauptung. Drei selbst ausgeführte Läufe, identischer Code, identischer Befehl:

| Lauf | Ergebnis | Dauer |
|------|----------|-------|
| 1 | **FEHLER** — `TimeoutException: Element wurde nicht innerhalb von 20s gefunden` in `ProjectListView.GetProjectTilesContainer()` (`ProjectListView.cs:52`), aufgerufen aus `OpenProject` (`E2E_ProjectOrchestration.cs:67`) — das zweite Öffnen des Projekts **nach dem kontrollierten App-Neustart** | 34 s |
| 2 | **FEHLER** — bitgenau dieselbe Stelle, dieselbe Meldung | 35 s |
| 3 | **bestanden** | 23 s |

Einordnung nach den Projektregeln (kein vorschneller „Environment"-Verweis):

- Das App-Log der Testinstanz (`src/Softwareschmiede.App/bin/Debug/net11.0-windows10.0.17763.0/logs/softwareschmiede-20261222.log`) zeigt **keine** Startexception, kein `MainWindow konnte nicht angezeigt werden`: Die neu gestartete Instanz migriert sauber und führt um 07:00:20 „Alle Projekte abrufen" fehlerfrei aus — das Fenster/die Datenlage war also prinzipiell da, die FlaUI-Sicht fand den Kacheln-Container `ProjectTilesList` dennoch 20 s lang nicht.
- Zum Zeitpunkt der Fehlschläge führt das Log wiederholt Hintergrundfehler `SQLite Error 1: 'no such table: PullRequestReferenzen'` (Pull-Request-Monitoring gegen die Testdatenbank). Diese Fehler treten auch in erfolgreichen Phasen auf und blockieren die Liste nachweislich nicht allein — sie sind aber ein auffälliges, schrittübergreifendes Symptom (Testdatenbank ohne vollständiges Schema?), das unabhängig von diesem Schritt wert wäre, untersucht zu werden.
- Gegenprobe: `E2E_RepositoryUniqueness.RepositoryUniqueness_Lifecycle` — ein Test mit demselben Muster (kontrollierter Neustart via `RestartAppPreservingDatabase`, danach Projekt über die Kachelliste öffnen) — lief **in derselben Sandbox im selben Zeitfenster auf Anhieb grün (24 s)**. Generische Sandbox-Unfähigkeit für dieses Muster scheidet damit als Erklärung weitgehend aus.
- Produktcode-Diff von Schritt 6 berührt weder Projektliste noch Startnavigation; ein fachlicher Zusammenhang des Fehlschlags mit Schritt 6 ist nicht erkennbar (die Fehlstelle liegt vor jeder smarten Aktivierung, unmittelbar nach dem Neustart).

**Urteil:** Die Behauptung „E2E 1/1 bestanden" ist als Einzelbeobachtung nicht falsch — auch mir gelang ein grüner Lauf in exakt der behaupteten Dauer (23 s). Als Stabilitätsaussage ist sie aber **nicht belastbar**: In drei unabhängigen Wiederholungen schlug der Test zweimal an identischer Stelle fehl (Fehlerrate 2/3 in dieser Verifikation). Es handelt sich um einen echten, reproduzierbaren **Flake im Neustart-Wiederauffinden der Projektkachelliste**, nicht um einen Schritt-6-Produktdefekt — aber eben auch nicht um einen sauber durchgehend grünen Test. Empfehlung: Die E2E-Aussage in `test-results.md` von „bestanden (1/1)" auf „bestanden, aber flaky im Neustart-Teil (2 von 3 Wiederholungsfehlschlägen in unabhängiger Verifikation)" korrigieren und den Flake — zusammen mit dem `PullRequestReferenzen`-Schemafehler in den E2E-Testdatenbanken — als eigenen Befund verfolgen.

## 9. Prozess-Ehrlichkeit dieser Verifikation

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst.
- Alle Zahlen stammen aus eigenen Läufen auf HEAD 45c65edc; nichts wurde aus `test-results.md` übernommen.
- Nebenläufigkeitshinweis: Die erste stabile Lane und die Formatprüfung liefen zeitweise parallel zu keiner anderen Testaktivität; die E2E-Läufe 1 und 2 fielen in eine Phase, in der kurz zuvor der Lane-Lauf bzw. andere Testläufe endeten — eine Lastkomponente beim Flake kann nicht ausgeschlossen werden, ändert aber nichts an der gemessenen 2/3-Fehlerrate, zumal die Gegenprobe (`RepositoryUniqueness`) unter vergleichbaren Bedingungen grün war.

## Gesamturteil

| Behauptung | Verifikation |
|---|---|
| Stabile Lane 3897/0/3/3900 | **bestätigt** — exakt reproduziert |
| Build 0/0 | **bestätigt** |
| Format sauber | **bestätigt** (Exit 0) |
| AK7-Integrationstest 1/1 | **bestätigt** — Aussagekraft aber: geschlossener Best-Case-Simulationsloop mit vorprogrammiertem Gehorsam, **kein** Modell-Befolgungsnachweis; externe Restverifikation bleibt essenziell |
| E2E 1/1 | **nicht bestätigt als stabile Aussage** — 2/3 Fehlschläge an identischer Stelle in dieser Verifikation, danach 1/3 grün; Flake im Neustart-Wiederauffinden der Projektkachelliste |
| Keine neuen Abhängigkeiten | **bestätigt** |
