# Testergebnisse — Schritt 6: Generischer Prompt-Vertrag

Ausgeführt am: 2026-12-22  
Branch: `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`

## Ergebnis

**Status: Lokal bestanden.** Voller Solution-Build fehlerfrei (0 Warnungen, 0 Fehler), stabile Testlane vollständig grün, Format-Verify sauber und die lokale Praxisabnahme AK7 gegen den deterministischen ACP-Testserver bestanden. Die externe Restverifikation mit dem echten, vom Nutzer erstellten Skill und den realen Agenten-CLIs bleibt ausdrücklich offen und ist in `docs/projects/projekt-ereignisverarbeitung/pending-verification.md` registriert.

## Build

```text
dotnet build Softwareschmiede.slnx
```

Ergebnis: **erfolgreich**, 0 Warnungen, 0 Fehler.

## Stabile Testlane (Client)

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Finaler Lauf nach Abschluss der ersten Reviewiteration: **bestanden** — 3897 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3900 gesamt, Dauer 7 min 11 s.

**Finaler Lauf nach Abschluss der zweiten Reviewiteration (unabhängige Reviews): bestanden — 3905 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3908 gesamt, Dauer 7 min 4 s.** Der Zuwachs um acht Tests umfasst die neuen Regressionstests der Iteration (Skill-Brücken-Härtung 6×, Regelwerk-fail-closed `ORCHESTRATION_RULEBOOK_MISSING`, Fingerabdruck-gebundener Neuaufbau). Die Übersprungenen sind die bekannten plattformbedingten Skips (Linux/macOS-Shutdown-Auflösung sowie Nicht-Windows-Verzeichnisöffnung) ohne Bezug zu diesem Schritt. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ist der ausschließlich für diese Agentensandbox vorgeschriebene Schalter.

Zwischenstand der zweiten Iteration: Der erste volle Lauf nach den Produktionsfixes zeigte 3895 erfolgreich / 4 fehlgeschlagen — alle vier waren nicht angepasste Testbehauptungen auf das neue Sollverhalten (geänderter DF-4-Meldungstext, Fingerabdruck in der Plugin-Bindungs-Testfixture, Revokations-Kontinuitätserwartung) und keine Produktdefekte; sie wurden testseitig korrigiert, die gezielten Nachläufe der betroffenen Klassen waren vollständig grün (29/29, 15/15, 6/6), und der oben genannte finale Gesamtlauf bestätigt die Lane.

### Testverlauf / Flake-Einordnung

- Ein früherer vollständiger Lauf vor dem AK7-Zusatz war bereits vollständig grün (3896 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3899 gesamt).
- Der erste vollständige Lauf nach dem AK7-Zusatz zeigte genau einen Fehler in `TerminalControlTests.OnPreviewKeyDown_MouseanchorThenShiftRight_DrawsSelectionAndCopiesText` (Clipboard leer statt Auswahltext „er"). Der Test steht in keinem fachlichen oder codepfadbezogenen Zusammenhang mit diesem Schritt.
- Derselbe Test wurde anschließend isoliert erneut ausgeführt: **bestanden** (1/1). Der sofort folgende vollständige Lane-Lauf war ebenfalls vollständig grün. Der Einzelfehler wird daher als umgebungssensitive Clipboard-Flakiness dokumentiert, nicht als Produktbefund.

## Format

```text
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Ergebnis: **sauber** (Exit-Code 0, keine Abweichungen) — bestätigt nach Abschluss beider Reviewiterationen.

## Lokale Praxisabnahme AK7

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~DevinOrchestrationBackendIntegrationTests.DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndTransportsContractInstruction"
```

Ergebnis: **bestanden** — 1 erfolgreich, 0 fehlgeschlagen, Dauer ca. 2 s.

Der Test `DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndTransportsContractInstruction` nutzt den realen produktiven Devin-Orchestrierungsbackend-Pfad mit der deterministischen ACP-Testserver-CLI und weist die vollständige lokale Produktkette nach:

1. Globales und projektbezogenes Regelwerk enthalten eindeutige Befolgungstoken (`GLOBAL-BEFOLGUNGSTOKEN-6A41`, `PROJEKT-BEFOLGUNGSTOKEN-9C27`).
2. Beide Token stehen in der tatsächlich geschriebenen `AGENTS.md` des isolierten Devin-Homes und im über ACP transportierten Initialprompt.
3. Die Test-Skillquelle liegt als Datei-Snapshot unter `skills/softwareschmiede-scm-events/SKILL.md` im isolierten Devin-Home.
4. Der ACP-Testserver protokolliert die eingehenden MCP-Nachrichten; das MCP-Log enthält den tatsächlichen `tools/call` für `list_project_events` als beobachtbare Befolgung der im Regelwerk enthaltenen vertraglichen Werkzeuganweisung.

Ehrliche Grenze: Das ist eine lokale CLI-Simulation gegen den kontrollierten ACP-Testserver. Sie ersetzt nicht die externe Restverifikation mit der echten Devin-/Copilot-CLI und dem realen, vom Nutzer erstellten Skill. Diese externe Verifikation bleibt offen.

## Abdeckung der Akzeptanzkriterien

| AK | Nachweis | Ergebnis |
|----|----------|----------|
| **AK1 — generischer Systemprompt** | `OrchestrationPromptComposerTests.SystemPrompt_ShouldCarryMandatoryControlContent` prüft den generischen Host-Vertrag und das Fehlen der bisherigen SCM-Verhaltenspolitik; `SessionSystemPrompt_ShouldAnchorRulebook_OnlyWhenPresent` trennt Host-Regeln und anwenderhoheitliches Regelwerk | bestanden |
| **AK2 — verankerter Ergänzungsprompt** | `InitialPrompt_FirstStart_ShouldContainReinforcementAndPrompts`, `InitialPrompt_Restart_ShouldInstructContinuation`, `InitialPrompt_Rebuild_ShouldInstructStateRecovery`, `BatchPrompt_ShouldReanchorOrchestrationRulebookBeforeEventData`, `SessionSystemPrompt_ShouldAnchorRulebook_OnlyWhenPresent`; Layoutnachweise in `DevinLayoutFactory_WritesControlledConfigMcpConfigAndAgentsProfile` | bestanden |
| **AK3 — Orchestrierer-Skill-Brücke** | `DevinLayoutFactory_BridgesDeclaredSkillAsRefreshingSnapshotWithoutMcpCollision`, `DevinUserToolingInventoryScanner_SkillFilesAlone_DoNotFailClosed`, `LayoutFactory_BridgesDeclaredSkillIntoIsolatedCopilotHome`; zusätzlich die Datei-Snapshot-Prüfung in der AK7-Praxisabnahme | bestanden lokal; externer echter Skill offen |
| **AK4 — Regelwerk als Pflicht** | `SetSmartOrchestrationEnabledAsync_WithoutRulebook_IsDeniedWithActionableFinding`, `SetSmartOrchestrationEnabledAsync_AcceptsProjectOrGlobalRulebook`, `EnabledProject_WithoutRulebook_ShouldBlockEventDelivery_UntilRulebookExists`, `UserPromptOnlySession_ShouldRestartWithRulebook_WhenProjectBecomesGoverned` | bestanden |
| **AK5 — ehrliche Anhangskennzeichnung** | `OrchestrationPromptUiTextTests.SettingsView_ShouldMarkAllClassicAppendicesAndExplainSmartRulebook` prüft alle fünf `scm.prompt.append.*`-Kennzeichnungen und die smarte Regelwerk-Erklärung in den Einstellungen; `ProjectDetailView_ShouldExplainCombinedRulebookAndActivationFinding` prüft die Projektansicht | bestanden |
| **AK6 — Regression und Negativscope** | `SmartOrchestrationProductionCode_DoesNotReadClassicPromptAppendices` und `OrchestrationSkillBridge_IsNotWiredIntoWorkersOrGeneralApplicationServices` als Architektur-/Negativscope-Tests; bestehende klassische Prompt-Anhangs- und SCM-Verarbeitungstests laufen unverändert in der stabilen Lane mit | bestanden |
| **AK7 — lokaler Praxistest** | `DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndTransportsContractInstruction` mit real geschriebenem Profil, transportiertem Prompt, Skill-Snapshot und beobachtetem MCP-`tools/call` | bestanden lokal; externe Restverifikation offen |

## Weitere sicherheitsrelevante Nachweise

- `BatchPrompt_ShouldEmbedInjectionAttempts_OnlyAsData` und `BatchPrompt_ShouldUseFreshBoundaryTokenPerBatch` prüfen die Datenabgrenzung und Batch-Boundary-Tokens.
- `InitialPrompt_UserPromptOnly_ShouldNotInstructEventReconstruction` sowie `DisabledProject_UserPromptOnlySession_ShouldNotAnchorOrchestrationRulebook` belegen die prompt-only-Zwischenprompt-Ausnahme ohne Ereignisregelwerk.
- `DevinLayoutFactory_BridgesDeclaredSkillAsRefreshingSnapshotWithoutMcpCollision` und das Copilot-Gegenstück prüfen Snapshot-Erneuerung, Entfernen veralteter Spiegel sowie das Fehlen jeder MCP-Namensänderung.
- Die Brücke kopiert ausschließlich den dokumentierten einzelnen Skill-Ordner; sie verändert weder die reale Benutzerkonfiguration noch Worker-Startpfade.

## E2E/UI

Fokussierte UI-Texttests:

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~OrchestrationPromptUiTextTests"
```

Ergebnis: **bestanden** — 2 erfolgreich, 0 fehlgeschlagen.

Zusätzlich wurde die bestehende konsolidierte reale Orchestrierungs-E2E nach ihrer DF-4-Korrektur gezielt ausgeführt:

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~End2EndTest.ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E"
```

Ergebnis: **bestanden** — 1 erfolgreich, 0 fehlgeschlagen, Dauer 23 s. Die E2E deckt weiterhin Sichtbarkeit, Opt-in, Session/Verlauf, Zwischenprompt, Prompt-Persistenz und -Ablehnung, Pause/Bündelung, Auditfilter sowie Deaktivierung in einer realen App-Instanz ab. Ihre Fixture nutzt jetzt ein globales Testregelwerk, damit der später im Szenario zurückgesetzte projektbezogene Prompt die DF-4-Voraussetzung nicht unbeabsichtigt entfernt.

Korrektur der Stabilitätsaussage nach der unabhängigen Verifikation (Befund F2): Die Einmalbeobachtung „bestanden (1/1)" ist als Stabilitätsaussage nicht belastbar — in der unabhängigen Verifikation schlug derselbe Test bei identischem Code in 2 von 3 Läufen an identischer Stelle fehl (Timeout beim Wiederauffinden der Projektkachelliste nach dem kontrollierten App-Neustart), ein Lauf war grün. Es handelt sich um einen echten Flake im Neustart-Wiederauffinden der Kachelliste, nicht um einen Schritt-6-Produktdefekt (Fehlstelle liegt vor jeder smarten Aktivierung). Der in demselben Zug aufgefallene wiederholte Hintergrundfehler `SQLite Error 1: no such table: PullRequestReferenzen` wurde in der Review-Iteration ursächlich behoben: Der `PullRequestMonitoringService` startete als Hosted Service vor Abschluss der Datenbankmigration und pollt jetzt — wie die übrigen Hintergrunddienste — erst nach dem `ScmEventStartupGate`; der Neustart-Flake selbst (FlaUI-Wiederauffinden) ist eine eigene, weiterhin offene Beobachtung ohne erkannten Produktzusammenhang.

Eine vollständige OS-Interface-Lane wurde nicht ausgeführt; sie ist in dieser Sandbox weiterhin nicht Teil der stabilen Lane. Der Schritt erzeugt keinen neuen Navigationsfluss; die konkreten XAML-Texte sind zusätzlich quellnah abgesichert.

## Externe Restverifikation

Offen bleibt gemäß AK3/AK7 die produktive oder reale CLI-Verifikation mit dem vom Nutzer erstellten Skill `softwareschmiede-scm-events` im Benutzerverzeichnis. Sie ist in `docs/projects/projekt-ereignisverarbeitung/pending-verification.md` als Schritt-6-Zeile registriert.

## Umgebungshinweise

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst.
- Kein Push und kein Merge wurden ausgeführt.
- Der AcpTestServer wurde ausschließlich als Testwerkzeug erweitert (`mcpLog`-Beobachtung); er ist kein produktiver Orchestrierungspfad.

## Nachtrag Mikro-Iteration

Finaler Stand nach der Re-Review-Mikro-Iteration (Commit 9a4e068b): **3909 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3912 gesamt** — synchron gelaufen, Format-Gate sauber.
