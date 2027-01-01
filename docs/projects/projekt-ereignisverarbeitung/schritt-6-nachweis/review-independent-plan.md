# Unabhängiger Plan-Review — Schritt 6: Generischer Prompt-Vertrag

Reviewart: **unabhängiger, skeptischer Plan-Review** (Prüfung der Akzeptanzkriterien gegen den realen Code, nicht gegen die Selbstauskünfte der Umsetzungsdokumente)
Reviewer: unabhängiger Prüfer ohne Beteiligung an der Umsetzung
Datum: 2026-12-22
Branch: `projekt-ereignisverarbeitung-schritt-6-prompt-vertrag`
Review-Head: `45c65edc` (`feat: generischer prompt-vertrag fuer smarte orchesterierung`); die beiden darüberliegenden Commits `6a5d7b4c`/`277d4212` sind reine Anforderungs-/Dokumentationsänderungen ohne Codebezug.

## Methode und Prüfumfang

Jedes Akzeptanzkriterium wurde direkt am produktiven Code und an den Tests verifiziert. Die Selbstreview-Artefakte des Feature-Verzeichnisses (`review.md`, `review-code.md`, `test-results.md`) wurden nicht als Beleg gewertet, sondern bestenfalls als Suchindex. Ergänzend liegt die eigenständig erstellte `test-results-independent-verification.md` vor (unabhängige Ausführung von Build, stabiler Lane, Format-Gate und gezielten Tests); ihre Messwerte wurden hier plausibilisiert und in die Befundbewertung einbezogen. Die klassische SCM-Verarbeitung wurde über den Commit-Diff auf Regression berührt.

---

## Bewertung je Akzeptanzkriterium

### AK1 — Generischer Systemprompt ohne Ereignis-Verhaltenspolitik: **erfüllt**

- `OrchestrationPromptComposer.BuildSystemPrompt()` (`src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs:24-73`) enthält ausschließlich Host-Interaktionsmechanismus und Sicherheitsgrenzen: Nichtinteraktivität, kontrollierte MCP-Schnittstelle samt Werkzeugaufzählung, Idempotenz-/Unsicherheitsregeln, Rollen-/Vertrauensmodell und Injection-Schutz. Die frühere „Deine Aufgabe"-SCM-Verhaltenspolitik ist vollständig entfernt; keinerlei fachliche Aussage darüber, *welche* Ereignisse *welche* Aktion auslösen.
- Das Rollen-/Vertrauensmodell (Zeilen 57-63) legt verbindlich fest, dass das anwenderhoheitliche Regelwerk den Host-Vertrag, die Schnittstelle, Idempotenz und den Injection-Schutz niemals außer Kraft setzen kann — Host-Regeln gehen im Konfliktfall vor. Das ist genau die geforderte Trennung.
- Der eingeschränkte Zwischenprompt-Modus besitzt einen eigenen, ebenfalls generischen Systemprompt (`BuildUserPromptOnlySystemPrompt`, Zeilen 121-160), der zusätzlich eigeninitiierte Ereignisrekonstruktion untersagt.
- Testbeleg: `SystemPrompt_ShouldCarryMandatoryControlContent` sowie der Negativbeleg im Host-Test (`ProjectOrchestrationSessionHostTests.cs:66`: Systemprompt enthält nicht „Du bewertest SCM-Ereignisse").
- Grenzpunkt (bewusst als erfüllt gewertet, siehe Hinweis H1): Die Neustart-/Neuaufbau-Initialprompts enthalten Wiederherstellungsanweisungen, die `list_project_events`/`list_work_items` nennen (`OrchestrationPromptComposer.cs:193-219`). Das ist Host-Mechanismus (Verarbeitungsstand rekonstruieren, keine Wiederholung) in einer User-Turn-Nachricht, nicht Ereignis-*Verhaltens*politik im Systemprompt.

### AK2 — Regelwerk-Verankerung über Fortsetzungen hinweg: **erfüllt**

- Systemprompt-Ebene: `EnsureSessionAsync` baut beim Sessionstart den Snapshot `_sessionOrchestrationRulebook` aus globalem und projektbezogenem Prompt (`ProjectOrchestrationSessionHost.cs:1543-1596`) und übergibt `BuildSystemPrompt() + Regelwerk` als `SystemPromptMarkdown` an den Backendstart (Zeilen 1598-1604).
- AGENTS.md/Profil-Ebene: Das Devin-Layout schreibt den Systemprompt in die `AGENTS.md` des isolierten Homes (`DevinOrchestrationLayoutFactory.cs:174`), Copilot in das Agent-Profil (`CopilotOrchestrationLayoutFactory.cs:105/115-116`); bei `session/load`-Fortsetzungen wird das Profil über `CreateOrRefresh` erneut geschrieben (Zeile 104-106).
- Initialprompt-Ebene: Der Initialprompt wiederholt den vollständigen Session-Systemprompt inklusive Regelwerk als „Verstärkung" (`OrchestrationPromptComposer.cs:221-227`) — auch in den Neustart- (`restart`) und Neuaufbau- (`rebuilt`) Varianten.
- Batch-Ebene: Jeder Batchprompt verankert denselben Session-Snapshot **vor** den unvertrauenswürdigen Ereignisdaten (`OrchestrationPromptComposer.cs:306-315` vor den Markern ab Zeile 332; Übergabe in `ProjectOrchestrationSessionHost.cs:1133-1136`). Die Boundary-Tokens sind je Batch frisch kryptografisch zufällig (Zeile 277).
- Testbeleg: `ProjectOrchestrationSessionHostTests.cs:44-66` prüft Initialprompt, Systemprompt, Batch-Verankerung samt Reihenfolge vor den Ereignisdaten; `BatchPrompt_ShouldReanchorOrchestrationRulebookBeforeEventData` und `SessionSystemPrompt_ShouldAnchorRulebook_OnlyWhenPresent` auf Composer-Ebene.
- Snapshot-Semantik ist konsistent: Teardown setzt `_sessionOrchestrationRulebook` zurück (`ProjectOrchestrationSessionHost.cs:2056`), jeder Neuaufbau/Fortsetzungspfad läuft zwingend über `EnsureSessionAsync` mit frisch gelesenem Regelstand. Innerhalb einer laufenden Session bleibt der Snapshot stabil — in UI und Hilfe dokumentiert („wirkt erst beim nächsten kontrollierten Sessionstart", SettingsView.xaml).

### AK3 — Skill-Brücke für Devin und Copilot ohne Kollisions-Fail-closed: **erfüllt**

- `OrchestrationSkillBridge` (`src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationSkillBridge.cs`) spiegelt ausschließlich den anwenderseitig bereitgestellten kanonischen Ordner `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\` als Datei-Snapshot: Reparse-Points/Symlinks werden fail-closed abgelehnt, der Austausch erfolgt atomar über ein temporäres Geschwisterverzeichnis, Kopiermängel lassen den Altbestand unverändert; fehlt die Quelle, wird der Zielspiegel entfernt statt veraltet weiterzuwirken. Die Anwendung erzeugt oder verändert den Skill niemals.
- Verdrahtung in beiden Layouts: Copilot (`CopilotOrchestrationLayoutFactory.cs:62/104/110-113`, Ziel `copilot-home/skills/...`) und Devin (`DevinOrchestrationLayoutFactory.cs:169-171`, Ziel `home/AppData/Roaming/devin/skills/...`). Der Spiegel wird auch bei `session/load`-Fortsetzungen erneuert — die dokumentierte Snapshot-Grenze gilt damit nur innerhalb einer einzelnen ununterbrochenen Sessionlaufzeit.
- Kollisionsprüfung: Der `DevinUserToolingInventoryScanner` leitet `HasNameCollision` ausschließlich aus MCP-Servernamen ab (`DevinUserToolingInventoryScanner.cs:122-126`: `servers.Where(IsCollision)`); Regel-/Skill-Dateien werden lediglich gezählt (`RuleOrSkillFileCount`). Die Brücke legt zudem im isolierten Session-Home ab, das der Scanner gar nicht enumeriert — eine Selbstkollision ist strukturell ausgeschlossen.
- Testbeleg: `DevinLayoutFactory_BridgesDeclaredSkillAsRefreshingSnapshotWithoutMcpCollision`, `DevinUserToolingInventoryScanner_SkillFilesAlone_DoNotFailClosed`, `LayoutFactory_BridgesDeclaredSkillIntoIsolatedCopilotHome`.
- Grenze (ehrlich dokumentiert): Ob die realen CLIs den Skill aus den jeweiligen isolierten Home-Pfaden tatsächlich entdecken, kann lokal nicht bewiesen werden; die externe Restverifikation ist in `pending-verification.md` registriert.

### AK4 — DF-4 fail-closed bei Aktivierung und im Bestand: **erfüllt**

- Aktivierungspflicht: `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` (`src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs:178-193`) verweigert die Aktivierung ohne wirksames Regelwerk mit handlungsleitender, behebbarer Meldung (`MissingRulebookMessage`, Zeilen 14-15). Wirksam ist global **oder** projektbezogen nichtleer (`HasEffectiveOrchestrationRulebookAsync`, Zeilen 20 ff.); reine Whitespace-Texte gelten als nicht wirksam.
- Bestandsschutz: Die Prüfung läuft **je Zustellrunde frisch** (`ProjectOrchestrationSessionHost.cs:950-959`) — nachträgliches Löschen des Regelwerks oder Bestandsprojekte aus der Zeit vor der Pflicht werden blockiert, Ereignisse bleiben durable vorgehalten, keine stille Weiterverarbeitung. Da die Host-Schleife auch ohne Wecksignal periodisch prüft (Leerlaufintervall, Zeile 605), greift die Sperre auch ohne neues Ereignis.
- Sessionstart-Gate: `ShouldSkipSessionStartForDisabledOrUngovernedProjectAsync` (Zeilen 834-879) verhindert regelwerklose Ereignis-Sessionstarts; die Zwischenprompt-Ausnahme startet dann ausdrücklich im eingeschränkten prompt-only-Modus ohne jede Regelwerkverankerung. MCP-seitig ist `list_project_events` in diesem Modus zusätzlich gesperrt.
- Übergang prompt-only → regelwerkverankert ist ein echter evidenzgebundener Sessionübergang (Zeilen 961-971, `RestartUserPromptOnlySessionForGovernedEventWorkIfNeededAsync`), kein in-place-Profilupdate.
- Testbeleg: `SetSmartOrchestrationEnabledAsync_WithoutRulebook_IsDeniedWithActionableFinding`, `..._AcceptsProjectOrGlobalRulebook`, `EnabledProject_WithoutRulebook_ShouldBlockEventDelivery_UntilRulebookExists` (inkl. Wiederaufnahme nach Nachpflege), `UserPromptOnlySession_ShouldRestartWithRulebook_WhenProjectBecomesGoverned` (prüft u. a. identischen Regelwerk-Snapshot in Session und Batch). Die DF-4-Wirkung zeigt sich zusätzlich daran, dass bestehende Pull-/Ingestion-Testfixtures nun ein Fixture-Regelwerk benötigen.
- Umgehungsvektoren geprüft: Der Schalter wird produktiv nur über diesen Dienst geschrieben; es gibt keinen Fallback in den klassischen Modus und keine zweite Zustellquelle neben der Batchbildung (alle Wiederzustellungen laufen durch dieselbe Prüfung).

### AK5 — Ehrliche Kennzeichnung klassischer Prompt-Anhänge: **erfüllt**

- `SettingsView.xaml` kennzeichnet die Überschrift und alle fünf Anhangsfelder mit „wirkt nur im klassischen Modus" und erklärt ausdrücklich, dass die Anhänge im smarten Modus „weder ausgewertet noch migriert" werden; gleichzeitig werden Regelwerkpflicht und Skill-Ablage erklärt (Diff verifiziert; Texte im XAML vorhanden).
- `ProjectDetailView.xaml` erklärt das kombinierte Regelwerk und den behebbaren Aktivierungsbefund.
- Testbeleg: `OrchestrationPromptUiTextTests` (quellnahe XAML-Prüfung ohne FlaUI-Kosten, alle fünf Kennzeichnungen plus Negativprobe auf Markdown-Literalisierung).

### AK6 — Keine Regression, kein Skill-Authoring, keine Worker-Brücke: **erfüllt**

- Commit-Diff (`git diff 45c65edc~1 45c65edc`): Der klassische Verarbeitungspfad (`ScmEventOrchestrator` und verwandte Produktivdateien) ist **überhaupt nicht berührt**; produktiv geändert wurden ausschließlich `OrchestrationPromptComposer`, `ProjectOrchestrationService`, `ProjectOrchestrationSessionHost` sowie die Orchestrierungs-Layout-/Backenddateien. Keine neue Abhängigkeit in irgendeiner Projektdatei (unabhängig verifiziert, `test-results-independent-verification.md` §7).
- Kein Skill-Authoring: Die Brücke liest die kanonische Quelle ausschließlich; kein produktiver Code schreibt nach `%USERPROFILE%\.agents\skills`.
- Negativscope-Architekturtests: `OrchestrationNonGoalArchitectureTests` belegen, dass der smarte Pfad die klassischen Anhänge nicht liest (`scm.prompt.append.*`/`ScmPromptAppend` kommen in keiner Orchestrierungsdatei vor), dass keine Session-zu-Session-/Fremdsitzungsfähigkeit im MCP-Vertrag oder der Host-Oberfläche existiert, dass keine anwendungseigene Kontextkomprimierung implementiert ist und dass die Skill-Brücke weder in Application- noch in Plugin-Dateien (Worker) verdrahtet ist.
- Regressionsevidenz: stabile Lane unabhängig nachgemessen — 3897 erfolgreich / 0 fehlgeschlagen / 3 übersprungen / 3900 gesamt (`test-results-independent-verification.md` §3); die klassischen Anhangstests laufen darin unverändert mit.

### AK7 — Praxistest der Regelwerkswirksamkeit: **erfüllt mit wesentlicher, ehrlich deklarierter Grenze**

- Der Test `DevinBackend_PracticalPromptContract_AnchorsRulebookBridgesSkillAndFollowsContractInstruction` (`DevinOrchestrationBackendIntegrationTests.cs:248-298`) nutzt den realen produktiven Backendpfad und weist am Dateisystem und am Transport nach: beide Regelwerk-Token in der real geschriebenen `AGENTS.md` und im ACP-transportierten Initialprompt, der Skill als realer Datei-Snapshot im isolierten Home, der MCP-`tools/call` gegen den echten internen Loopback-Server im MCP-Log.
- Wesentliche Grenze: Der Gegenpart ist der deterministische ACP-Testserver, dessen „Befolgung" per Verhaltensprofil (`contractBehavior:"call"`) vorprogrammiert ist und per String-Matching auf das Literal `mcp__softwareschmiede__` reagiert (`src/Softwareschmiede.AcpTestServer/Program.cs`, Verhaltenssteuerung ab Zeile 119). Damit ist der Test ein starker geschlossener Best-Case-Simulationsloop von Profil-Anker + Skill-Brücke + Prompt-Transport + MCP-Verkabelung — aber **kein** Nachweis, dass ein echtes Modell dem Regelwerk folgt. Eine Transportkorruption oder ein Verlust des Projektteils würde der Test erkennen; Modell-Ungehorsam prinzipiell nicht.
- Diese Grenze ist in der Testdokumentation und in `test-results.md` ehrlich benannt; die externe Restverifikation mit echter CLI und echtem Skill ist in `pending-verification.md` registriert und bleibt essenziell. Damit ist AK7 im Rahmen dessen, was lokal überhaupt beweisbar ist, erfüllt — der Rest ist zwingend der externen Verifikation vorbehalten. Bewertung als Befund F1.

---

## Nummerierte Restbefunde

### F1 — AK7-Test: vorprogrammierter Gehorsam statt Befolgungsnachweis — Schweregrad: **mittel** (transparent gemanagt)

Der Testname `...FollowsContractInstruction` und die Tabellenzeile in `test-results.md` („beobachtete Befolgung") formulieren etwas stärker als gemessen: Die Befolgung ist doppelt vorprogrammiert (Verhaltensprofil + String-Matching-Automat). Was nachgewiesen wird, ist die wortlautgetreue, unbeschädigte Ankunft der Anweisung samt exaktem Werkzeugnamen sowie die geschlossene MCP-Verkabelung — deutlich mehr als reine Baustein-Texttests, aber kein Modellverhalten. Abschwächend: Die Grenze ist in Test-XML-Doku und `test-results.md` korrekt benannt, die externe Restverifikation ist registriert. **Empfehlung:** externe Verifikation vor projektweiter Verlasslichkeitszusage priorisieren; optional den Testnamen Richtung `...TransportsAndWiresContractInstruction` präzisieren.

### F2 — E2E `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` ist flaky; `test-results.md` überzeichnet die Stabilität — Schweregrad: **mittel**

In der unabhängigen Verifikation schlug derselbe Test bei identischem Code in 2 von 3 Läufen an identischer Stelle fehl (`TimeoutException` beim Wiederauffinden der Projektkachelliste `ProjectTilesList` nach dem kontrollierten App-Neustart, `ProjectListView.cs:52`), ein Lauf war grün. Das App-Log zeigt keine Startexception; die Gegenprobe `RepositoryUniqueness_Lifecycle` mit demselben Neustartmuster lief im selben Zeitfenster grün — generische Sandbox-Unfähigkeit scheidet weitgehend aus. Kein Schritt-6-Produktzusammenhang erkennbar (Fehlstelle liegt vor jeder smarten Aktivierung), aber die Einmal-Behauptung „bestanden, 1/1" in `test-results.md` ist als Stabilitätsaussage nicht belastbar. Begleitbefund: wiederholte Hintergrundfehler `SQLite Error 1: no such table: PullRequestReferenzen` in den E2E-Testdatenbanken — schrittübergreifendes Schema-Symptom, das unabhängig untersucht werden sollte. **Empfehlung:** E2E-Aussage in `test-results.md` auf „bestanden, aber flaky im Neustart-Teil" korrigieren und Flake + Schemafehler als eigene Befunde verfolgen.

### F3 — DF-4-Laufzeitbefund: irreführende Fehlerrahmung und verzögertes Verschwinden nach Behebung — Schweregrad: **niedrig**

Zwei zusammengehörige UX-Schwächen der ansonsten korrekten DF-4-Laufzeitblockade:

1. Der Befund wird über denselben generischen Kanal wie echte Sessionfehler ausgespielt: `BuildOpenOrchestrationErrorText` (`ProjectDetailViewModel.cs:888-898`) rahmt jeden `LastUnhandledError` mit „Ein Orchestrierungsschritt ist fehlgeschlagen. Die Session wird automatisch kontrolliert neu aufgebaut … prüfen Sie das ausgewählte Orchestrierungs-Plugin und dessen Verbindung". Für den Regelwerk-Befund ist diese Anleitung falsch gerichtet — kein Neuaufbau und kein Pluginwechsel behebt ihn; nur das Eintragen eines Prompts. Abmilderung: Die angehängte technische Ursache (`MissingRulebookMessage`) ist selbst handlungsleitend korrekt.
2. Nach Behebung (Regelwerk eingetragen) verschwindet der sichtbare Fehler nicht zeitnah: `_lastUnhandledError` wird ausschließlich in `MarkDeliverySucceeded` (`ProjectOrchestrationSessionHost.cs:1024-1029`) gelöscht, also erst beim nächsten erfolgreich quittierten fachlichen Schritt. Bei leerer Queue bleibt der — inzwischen behebte — Befund auf unbestimmte Zeit als „Fehlerhaft" sichtbar, obwohl die Verarbeitung längst wieder freigegeben ist.

Keine davon berührt die fail-closed-Korrektheit (die Blockade selbst greift vollständig und rechtzeitig); es handelt sich um Verständlichkeits- und Aktualitätsmängel des behebbaren Befunds.

### F4 — Testlücke: Regelwerk-Verankerung in wiederhergestellten Sessions nicht explizit behauptet — Schweregrad: **niedrig**

Die Kontinuitätstests (`TurnTimeout_ShouldEndHangingTurn_AndRebuildSessionWithUncertaintyMarker`, `Session_ShouldLoadPreviousSession_AfterApplicationRestart`, `Session_ShouldRebuildControlled_WhenSessionNotLoadable`) prüfen Neuaufbau, Recovery-Hinweis und Zustellfortsetzung, behaupten aber nicht explizit das Vorhandensein des Regelwerks in den Prompts/Systemprompts der **wiederhergestellten** Session. Mechanistisch ist die Verankerung gesichert (jeder Neuaufbau läuft zwingend über `EnsureSessionAsync`, die Batch-Erzeugung verwendet `_sessionOrchestrationRulebook` unbedingt, und der prompt-only-Übergangstest belegt Re-Ankerung in einem verwandten Pfad) — die Lücke ist damit reine Regressionsschutz-Härtung, kein Funktionsbefund. **Empfehlung:** in mindestens einem Neustart-/Timeout-Test ein eindeutiges Regelwerk-Token mitbehaupten.

---

## Hinweise ohne Befundcharakter

- **H1 (AK1-Grenzpunkt, bewusst entschieden):** Die Neustart-/Neuaufbau-Initialprompts weisen den Agenten an, den Verarbeitungsstand über `list_project_events`/`list_work_items` wiederherzustellen und bereits ausgeführte Aktionen nicht zu wiederholen (`OrchestrationPromptComposer.cs:193-219`). Das ist Wiederherstellungsmechanik des Hosts in einer User-Turn-Nachricht — keine Aussage darüber, wie Ereignisse fachlich zu behandeln sind. AK1 bleibt erfüllt; die Einordnung wird hier der Transparenz halber festgehalten.
- **H2 (Zwischenprompt-Ausnahme bei gelöschtem Regelwerk):** Benutzer-Zwischenprompts werden vor der DF-4-Rundenprüfung zugestellt (`ProjectOrchestrationSessionHost.cs:930-935` vor Zeile 954) — eine bestehende Session nimmt sie also auch nach Regelwerkslöschung weiter an, und zwar unter dem noch verankerten alten Snapshot. Das ist die dokumentierte Designausnahme (ausdrückliche Anwenderaktion; Snapshot-Grenzen sind in UI und Hilfe erklärt) und keine DF-4-Lücke: Die automatische Ereignisverarbeitung bleibt vollständig blockiert.
- **H3 (Scanabdeckung des Negativscope-Tests):** `OrchestrationSkillBridge_IsNotWiredIntoWorkersOrGeneralApplicationServices` scannt `src/Softwareschmiede/Application` und `plugins`, nicht das übrige `Infrastructure`-Nicht-Orchestrierungsverzeichnis. Die praktische Tragweite ist gering (Worker-Ausführungspfade liegen überwiegend in Application); als schmale theoretische Scanlücke vermerkt.

## Gesamturteil

**Der Schritt erfüllt die Akzeptanzkriterien AK1–AK7 im Rahmen dessen, was lokal prüfbar ist.** Die Umsetzung ist in zentralen Punkten stärker als gefordert (frische Boundary-Tokens je Batch, Rollen-/Vertrauensmodell mit Vorrangregel, DF-4-Rundenprüfung statt nur Aktivierungsprüfung, evidenzgebundener Modusübergang, Negativscope-Architekturtests). Der Plan wurde in Buchstabe und Geist eingehalten: keine implizite Verhaltenspolitik, Anwenderhoheit über das Regelwerk, ehrliche Modusgrenzen.

Kein Befund ist ein Blocker für den Schritt. Die wesentlichen Restrisiken liegen außerhalb des lokal Prüfbaren (echte CLI-/Modellverifikation, registriert in `pending-verification.md` — F1) und in der Testinfrastruktur (E2E-Flake F2, dessen Dokumentation korrigiert werden sollte). F3 und F4 sind kleine, gut behebbare Nachschärfungen. Empfehlung: F1-Dokumentationspräzisierung und F2-Korrektur von `test-results.md` zeitnah, F3/F4 als optionale Härtung in einen Folgeschritt übernehmen.
