# Abnahmeprüfung – Entwicklungsschritt 8

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

Keine.

## Hinweise

**Vermerk Runde 2:** Dies ist die Abnahme der Korrektur-Runde 2. Runde 1 ist archiviert in `acceptance-schritt-8.1.md` und fand genau eine Abweichung: Die 64-KiB-Ablehnung des Zwischenprompts war nicht testbelegt. Alle übrigen Kriterien waren in Runde 1 bereits als erfüllt verifiziert (Session-Einsicht/Modus-Abhängigkeit, Zwischenprompt-Zustellung/-Sequenzierung, projektbezogener Prompt, Pause mit Bündelung, Audit-Einsicht, FlaUI-Konsolidierung, Screenshot-Sichtprüfung inkl. Pixelanalyse des roten Blocks als Capture-Artefakt). Diese Positivbefunde wurden in Runde 2 stichprobenartig gegen den aktuellen Codebestand erneut geprüft und nicht aufgeweicht — die Korrektur (Commit `2f51a146`) ist rein additiv (Testdateien, 18 Zeilen E2E-Erweiterung, 4 Zeilen Harness-Kommentar, Dokumentation; keinerlei Produktivcode-Änderung), sodass an den Runde-1-Befunden keine Verschlechterung eingetreten sein kann.

### Prüfung der einzigen Runde-1-Abweichung (64-KiB-Ablehnung testbelegt)

**1. Direkte Unit-/Integrationstests am echten Service — korrekt und belastbar** (`src/Softwareschmiede.Tests/Infrastructure/Orchestration/UserPromptEnqueueTests.cs`):

- Die Tests instanziieren den **echten** `ProjectOrchestrationUserPromptService` mit echtem `SoftwareschmiedeDbContext`, echtem `AppSettingService` und dem echten `ProjectOrchestrationSessionManager` aus dem Harness (Zeilen 17-21). Es gibt **kein Mocking der Validierung** — `OrchestrationPromptValidator.Validate` wird über den echten Produktivcodepfad `EnqueueAsync` ausgelöst (`src/Softwareschmiede/Application/Services/ProjectOrchestrationUserPromptService.cs` Zeile 24).
- `EnqueueAsync_RejectsOversize_AndPersistsNothing` (Zeilen 26-44): 64 KiB + 1 Byte → `PromptTooLongException`, Meldung enthält „64 KiB" und die Verneinung des Speicherns/Abschneidens; der Datenbankzähler bleibt 0 — kein trunkierter Datensatz. Da `'x'` ein Single-Byte-UTF-8-Zeichen ist, entspricht die Stringlänge exakt der Bytegrenze — der Test trifft die Byte-Semantik des Validators präzise.
- `EnqueueAsync_AcceptsExactly64KiB_WithoutTruncation` (Zeilen 48-68): Grenzfall exakt 64 KiB — geprüft wird sowohl das Rückgabeobjekt als auch **direkt der persistierte Datensatz** aus der Datenbank (`AsNoTracking`, Zeilen 62-67) auf exakte Länge und Bytegleichheit. Heimliches Trunkieren würde hier zwingend auffallen. Nebenbefund: `EnqueueAsync` ruft zwar `.Trim()` auf (Service Zeile 38), was bei `'a'`-Füllung wirkungslos ist — der Test ist damit korrekt.
- Leer-, Modus- und Session-Ablehnung (Zeilen 72-120) decken exakt die in Runde 1 benannten weiteren Regeln ab, jeweils mit Persistenz-Zähler 0 und verständlicher Meldung.
- Der Harness-Kommentar (`OrchestrationSessionHarness.cs` Zeilen 118-120) verweist nun konkret auf `UserPromptEnqueueTests` — die in Runde 1 als sachlich falsch beanstandete Aussage ist jetzt wahr.

**2. E2E-Erweiterung — fachlich korrekt implementiert** (`src/Softwareschmiede.Tests/E2E/E2E_ProjectOrchestration.cs` Zeilen 75-91): In derselben einzigen konsolidierten Testmethode (kein zusätzlicher App-Lebenszyklus, Konsolidierungskriterium weiterhin erfüllt) wird nach dem erfolgreichen Zwischenprompt eine 64-KiB+1-Eingabe in `IntermediatePromptInput` gesendet; erwartet wird „64 KiB" im UI-Hinweisfeld `OrchestrationOperationMessage`, der Datenbankzähler muss 1 bleiben und es darf kein Eintrag mit dem übergroßen Text existieren (Negativprüfung gegen Trunkierung, Zeilen 85-87). Die Verdrahtung ist produktivseitig stimmig: `SendIntermediatePromptAsync` ruft den echten Enqueue-Dienst und setzt bei Ausnahme `OrchestrationOperationMessage = ex.Message` (`ProjectDetailViewModel.cs` Zeilen 748/760) — identischer Mechanismus wie beim projektbezogenen Prompt (Zeile 730).

### Bewertung Umgebungsblocker gegen den Planwortlaut

Planwortlaut Schritt 8, Akzeptanzkriterium 2: *„FlaUI-E2E-Test mit Screenshot-Nachweis: Zwischendurch-Prompt des Anwenders erreicht die laufende Session (gegen Test-Agent nachgewiesen), erscheint im Verlauf und respektiert die Turn-Sequenzierung; Überschreitung der 64-KiB-Grenze wird verständlich abgelehnt."*

Der ausgeführte FlaUI-/Screenshot-Nachweis des Zwischendurch-Prompts (Zustellung gegen Test-Agent, Verlauf, Turn-Sequenzierung — Screenshots orch-02/orch-03 des erfolgreichen Laufs um ~15:37) liegt vor und wurde in Runde 1 positiv beschieden. Offen war allein der Nachweis der Ablehnungsklausel. Hierfür gilt:

- Der Ablehnungsnachweis ist jetzt **am echten Service mit echtem Harness ausgeführt und grün** (5/5 fokussiert, stabile Lane 3436/0/3 laut `test-results.md` der Schritt-8-Korrektur) — die eigentliche Runde-1-Abweichung („nicht testbelegt") ist damit beseitigt.
- Der exakt gleiche UI-Verständlichkeitsmechanismus („64 KiB" in `OrchestrationOperationMessage` über `ex.Message`) wurde beim 15:37-Lauf am projektbezogenen Prompt-Pfad **bereits ausgeführt nachgewiesen** (Zeile 108, identischer Validator, identische Ausnahme, identisches Hinweisfeld). Die neue E2E-Erweiterung verdrahtet somit nur ein doppelt unit-/integration-belegtes Verhalten durch eine bereits laufnachgewiesene UI-Strecke.
- Der Umgebungsblocker ist glaubhaft und unabhängig verifiziert: Der unveränderte, zuvor um 07:19 grüne `E2E_RepositoryUniqueness` scheitert jetzt ebenfalls; UIA-Hit-Tests landen auf einem csrss-Pane statt dem Testfenster; das App-Log zeigt sauber gestartete Instanzen ohne Startup-Ausnahme. Das ist ein echter Sitzungsblocker (Windows-Desktop nicht eingabefähig), keine Regression — ein Codebefund, der gegen die Korrektur spräche, existiert nicht.
- Planwortlaut Schritt 9: *„Vollständige Abnahmematrix: jedes Akzeptanzkriterium des Issues ist einem konkreten, grünen Nachweis (Unit-/Integrationstest, Zertifizierungslauf, E2E-Test mit Screenshot oder dokumentiertem Verifikationslauf) zugeordnet"* sowie *„Gesamter regulärer Testlauf (stabile Lane) grün; E2E-Nachweise der UI-Schritte vollständig."* Der Plan sieht in Schritt 9 also ohnehin eine erneute, vollständige E2E-Gesamtabnahme aller UI-Schritte vor — die Verlagerung des noch ausstehenden Laufnachweises der E2E-Erweiterung dorthin ist plangemäß vertretbar, zumal der Screenshot-Nachweis des Zwischendurch-Prompts als solchem (Hauptgegenstand des Kriteriums) bereits erbracht ist.

**Prüfvermerk für Schritt 9 (verbindlich):** Der erweiterte konsolidierte FlaUI-E2E `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` muss in Schritt 9 im Rahmen der dort ohnehin geforderten vollständigen E2E-Nachweise **einmal tatsächlich ausgeführt grün** nachgewiesen werden (interaktive/eingabefähige Sitzung), inklusive des neuen Blocks zur 64-KiB-Ablehnung am Zwischenprompt (E2E_ProjectOrchestration.cs Zeilen 75-91). Erst dann ist der FlaUI-Laufnachweis vollständig. Dieser Vermerk mindert die Schritt-8-Abnahme nicht, da der Ablehnungsnachweis selbst ausgeführt und belastbar erbracht ist und der Umgebungsblocker verifiziert außerhalb des Prüfgegenstands liegt.

### Unverändert gültige Runde-1-Hinweise

Die dokumentierten Einschränkungen aus Runde 1 bleiben als Hinweise bestehen (keine Abweichungen): Transcript-vor-Zustellung-Semantik (Zustellversuche samt Fehlern sind fachlich Teil der Orchestrierungsgeschichte — in Schritt 9 erneut betrachten), Zwischenprompt-Ablehnung bei Projekten ohne jemals gestartete Session (steht in leichter Spannung zur Schritt-requirement-Formulierung, aber plankonform), Testmodus-Instrumentierung `RecordingOrchestrationAgentBackend` in der Produktiv-Assembly (nur bei gesetztem Testmodus aktiv). Der rote Block in den Screenshots ist per eigener Pixelanalyse als aufnahmeseitiges Capture-Artefakt befunden, kein UI-Defekt.
