# Code-Review

## Ergebnis

**Status:** Keine Befunde

## Schließung des kritischen Befunds der Vorrunde (review-code.2.md)

Der kritische Befund (Zwischenprompt-Ausnahme nicht prompt-only: Initialprompt wies zur eigenständigen Ereignisrekonstruktion an, MCP-Werkzeuge ungeprüft) ist geschlossen — beide vom Befund geforderten Schutzseiten sind umgesetzt und regressionstest-abgesichert:

1. **Deterministische MCP-Grenze:** `OrchestrationMcpToolService.ListProjectEventsAsync` (`src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs:152-169`) verweigert bei deaktiviertem Projekt fail-closed mit `ORCHESTRATION_DISABLED`, bevor irgendein Datenbankzugriff auf Ereignisdaten erfolgt. Der Schalter wird je Aufruf frisch aus der Datenbank gelesen (`ProjectOrchestrationService.IsSmartOrchestrationEnabledAsync`, `ProjectOrchestrationService.cs:96-104` — `AsNoTracking`-Projektion ohne Cache, fehlender Projektdatensatz gilt durch die bool-Projektion automatisch als deaktiviert). Der Test `ListProjectEvents_DisabledProject_ExposesNoEventData_UntilReactivation` (`OrchestrationMcpToolServiceTests.cs:540`) belegt: kein Leak von EventKey/Nutzlastinhalt, fail-closed bei unbekanntem Projekt, sofortige Wiedersichtbarkeit nach Reaktivierung, unberührter Aufgabenstand.
2. **Prompt-only-Initialprompt:** `OrchestrationPromptComposer.BuildInitialPrompt(userPromptOnly:)` (`OrchestrationPromptComposer.cs:136-209`) enthält im eingeschränkten Modus weder Neustart-/Neuaufbau-Rekonstruktionsanweisungen noch die reguläre Systemprompt-Verstärkung (die Ereignisbewertung als Aufgabe beschreibt); stattdessen richtet der Modusabschnitt die Session verbindlich auf die ausschließliche Entgegennahme von Benutzer-Zwischenprompts aus, und `BuildUserPromptOnlyReinforcement()` (Zeilen 78-118) wiederholt nur die modusunabhängigen Kernregeln — die Lesewerkzeug-Empfehlung darin nennt zutreffend nur `list_work_items`/`get_work_item_status`, nicht das gesperrte `list_project_events`. `EnsureSessionAsync` übergibt `userPromptOnly: !smartOrchestrationEnabled` mit frisch gelesenem Schalter (`ProjectOrchestrationSessionHost.cs:835, 981-986`). Der Integrationstest `DisabledProject_ShouldDeliverHeldUserPrompts_AfterRestart_ButNeverEventWork` (`ProjectOrchestrationSmartEnabledTests.cs:320-334`) prüft den konkreten Bestandsfall der Vorrunde (geladene persistierte Session) jetzt direkt am gesendeten Initialprompt — genau die in der Vorrunde geforderte Regressionsabsicherung.

## Verifizierte Schwerpunktfragen des Endrunden-Auftrags

### MCP-Inventar: systematische Prüfung aller 11 Vertragswerkzeuge auf Ereignisinhalt-Exposition

`list_project_events` ist nach dieser Iteration der einzige Expositionspfad für Ereignisdaten — und er ist gesperrt. Durchgang durch das vollständige Inventar (`McpToolContract`/`internal-mcp-tools-v1.md`):

- **`list_work_items` / `get_work_item_status`** (`OrchestrationMcpToolService.cs:246-353`): exponieren Aufgaben-Stammdaten (Titel, Status, Referenznummern/URLs, Laufstatus). Titel und Referenzen sind Aufgabenattribute, keine Ereignisnutzlasten — keine `eventKey`-, Sequenz-, Batch- oder Payload-Felder. Die Verfügbarkeit ist ausdrücklich Design (Kommentar Zeilen 161-163): die Zwischenprompt-Arbeit benötigt den Aufgabenstand. Kein Rekonstruktionsvektor für unbearbeitete Ereignisse, da nur bereits angelegte Aufgaben sichtbar sind.
- **`start_issue_task` / `start_security_issue_task` / `start_pull_request_task`** (Zeilen 562-781): Antworten enthalten ausschließlich `workItemId`, `created`, `deduplicated`, `started`, `status`, `executionStatus` — keinerlei Ereignisinhalt. Fachinhalte stammen live vom Provider (`ReadIssueAsync`/`ReadPullRequestAsync`/Alerts), nicht aus dem Ereignisspeicher.
- **`start_cli` / `stop_cli` / `complete_work_item` / `set_project_pause` / `send_prompt`** (Zeilen 783-985): Antwortpayloads enthalten nur Zustandsfelder (`state`, `stopped`, `completed`, `paused`, `sent`) — kein Ereignisbezug.
- Die einzige serverseitige Nutzung von Ereignisnutzlasten außerhalb von `list_project_events` ist die Knotenkennungs-Auflösung (`MatchesRepositoryNodeIdAsync`/`ResolveReferenceNumberAsync`, Zeilen 1129-1289). Sie ist ein reines Existenz-Orakel: Der Agent kann höchstens eine geratene Knotenkennung bestätigen lassen, niemals Titel, Bodies oder Payload-Inhalte extrahieren. Kein Expositionspfad.
- Audit-Payloads (`RedactedParameters`) enthalten nur agentenseitig übergebene Argumente, keine Ereignisdaten.

### Filterrichtung und `retryable`-Semantik

- **Fail-closed auch bei DB-Ausnahmen:** Wirft die Schalterabfrage selbst (oder die Projektverbindung), propagiert die Ausnahme in den Catch von `DispatchReadOnlyAsync` (Zeilen 143-149) und erzeugt `INTERNAL_ERROR` ohne jede Ereignisdaten-Exposition — die Sperre kann niemals fehloffen (fail-open) ausfallen. Fehlender Projektdatensatz → `false` → gesperrt (durch Test belegt).
- **`retryable: true` ist semantisch richtig:** Der Zustand ist nicht permanent — nach der Reaktivierung des Schalters gelingt derselbe Aufruf sofort wieder (frischer Read, durch den Reaktivierungszweig des Tests belegt). Das ist deckungsgleich zur bestehenden `PAUSED`-Semantik (ebenfalls retryable) und damit konsistent im Vertrag.

### Missbrauch der `start_*`-Werkzeuge / Restrisiko Session-Verlauf — akzeptables Residuum, kein Befund

Das verbleibende Restrisiko wurde realistisch bewertet: Bereits vor der Deaktivierung zugestellte Batchprompts (mit Ereignisinhalt und Knotenkennungen) stehen im Verlauf einer geladenen Session, und die mutierenden Werkzeuge sind nicht schaltergeprüft. Ein Agent, der den ausdrücklichen Modusanweisungen aktiv zuwiderhandelt, könnte theoretisch aus dem Verlauf bekannte Vorgänge fortsetzen. Dies ist **kein Befund**, aus vier Gründen:

1. **Deterministisch nicht schließbar ohne Feature-Bruch:** Die mutierenden Werkzeuge sind der eigentliche Zweck der Zwischenprompt-Ausnahme — ein Anwenderprompt wie „starte die Aufgabe zu Issue 5" erfordert genau diese Werkzeuge. Serverseitig ist eine vom Anwender beauftragte Mutation nicht von einer eigeninitiierten unterscheidbar; die Vorrunden-Empfehlung selbst begrenzte die MCP-Erzwingung ausdrücklich auf „soweit technisch unterscheidbar". Genau diese technisch unterscheidbare Grenze (Ereignisexposition/Recovery) ist jetzt erzwungen.
2. **Der Doppelverarbeitungsschaden der Vorrunde ist strukturell entschärft:** Alle `start_*`-Pfade deduplizieren über kanonische Quellschlüssel (`IssueSourceKey`, Alert-`SourceKey`, PR-Zuordnung, Zeilen 599-606, 646-655, 746-759). Selbst im worst case einer vorzeitigen Verarbeitung dedupliziert die Wiederzustellung nach der Reaktivierung auf dieselbe Aufgabe statt eine doppelte fachliche Verarbeitung zu erzeugen — der Idempotenz-/Recovery-Vertrag des Systems ist genau für at-least-once-Zustellung ausgelegt.
3. **Kein Anreiz-/Anweisungskanal mehr:** Weder Initialprompt noch Systemprompt-Verstärkung noch Batchprompts weisen in prompt-only-Sessions zu Ereignisarbeit an; das Restrisiko erfordert aktive Zuwiderhandlung gegen eine explizite, unmissverständliche Modusanweisung — das ist dieselbe LLM-Compliance-Kategorie, deren Absicherung im gesamten Design bewusst den deterministischen Grenzen (jetzt: MCP-Sperre) vorbehalten ist.
4. **Kohärenz bei statischem Profiltext:** Der prozessweise etablierte Agent-Profil-Systemprompt (`BuildSystemPrompt`, übergeben beim Launch in `ProjectOrchestrationSessionHost.cs:867-872`) beschreibt weiterhin generisch die Ereignisbewertung. Das ist keine Inkonsistenz, die sich besser lösen ließe: Der Schalter kann mitten in einer laufenden Session wechseln, sodass ein statischer Profiltext schlechthin nicht moduskohärent sein kann — die kohärente Durchsetzungsstelle ist notwendigerweise die MCP-Ebene plus der je Sessionstart modusabhängige Initialprompt. Genau so ist es implementiert.

### Initialprompt-Variante und Gegenprobe

- Die Variante enthält keinerlei Rekonstruktionsanweisungen: verifiziert am Implementierungsstand (`OrchestrationPromptComposer.cs:139-153` — explizites Verbot der Wiederherstellung, der Auswertung und der Fortsetzung; Benennung der MCP-Sperre) und durch die Tests `InitialPrompt_UserPromptOnly_ShouldNotInstructEventReconstruction` (inkl. Negativproben auf alle früher problematischen Formulierungen) sowie den integrativen Bestandsfall-Test am tatsächlich gesendeten Prompt.
- **Gegenprobe regulärer Pfad unverändert:** Der Default-Parameter `userPromptOnly = false` erhält das bisherige Verhalten vollständig (restart/rebuilt-Zweige, reguläre Verstärkung); `InitialPrompt_EnabledProject_ShouldKeepRegularReconstructionGuidance` und die Bestandstests `InitialPrompt_Restart_ShouldInstructContinuation`/`InitialPrompt_Rebuild_ShouldInstructStateRecovery` belegen das.
- Das durable Wiedervorhalten nicht abgeschlossener Ereignisse beim Sessionstart (`ResetUnfinishedToPendingAsync`, `ProjectOrchestrationSessionHost.cs:933-948`) erfolgt weiterhin auch im prompt-only-Start. Das ist zustandsseitig korrekt und notwendig — ohne den Reset blieben `Processing`/`Delivered`-Ereignisse nach einem Abbruch dauerhaft klemmend statt bei der Reaktivierung mit Recovery-Hinweis wieder zugestellt zu werden. Der Vorrunden-Schaden entstand nicht aus dem durable Reset selbst, sondern aus dessen agentensichtbarer Rekonstruktion; beide Sichtbarkeitspfade (Batchzustellung, `list_project_events`) sind jetzt geschlossen, das Ereignis verbleibt schlicht `Pending` — ununterscheidbar vom Nie-verarbeitet-Zustand.

### Race-Kohärenz bei Flag-Wechsel während laufender Session

Kohärent mit den anderen Gates: Batch-Gate liest je Zustellrunde frisch (`ProjectOrchestrationSessionHost.cs:585-589`), Sessionstart-Gate je Hoststart (Zeilen 514-546), MCP-Gate je Werkzeugaufruf (Zeile 164). Ein Wechsel wirkt ohne Neustart in allen drei Ebenen in Sperrrichtung sofort. Der einmal gesendete Initialprompt ist per Konstruktion sessionsstatisch — in beiden Richtungen aber unschädlich: Deaktivierung nach Start mit regulärem Prompt wird durch die frischen deterministischen Gates aufgefangen (kein Batch, keine Ereignislektüre); Reaktivierung nach prompt-only-Start stellt die Ereignisarbeit über die nachfolgenden Batch-Zustellprompts wieder her, die ihrerseits vollständige Arbeitsanweisungen tragen. Die Richtung der zeitlichen Schiefstände ist damit stets fail-closed bzw. selbstheilend.

## Übrige Iterationsinhalte

- **Usability-Text** (`ProjectDetailViewModel.cs:402-404`): Der aktivierte Statustext enthält den geforderten Warnhinweis (endgültige Ablehnung neu eingehender Ereignisse bei Deaktivierung, Hinweis auf die Pause als verlustfreie Alternative) und hält die strikte Begriffstrennung Aktiviert/Deaktiviert vs. Pause ein.
- **Harness-Seeds:** Die vier genannten Testklassen (`OrchestrationSessionHarness.cs:71,117`, `OrchestrationMcpServerTests.cs:71`, `RealCopilotOrchestrationChainTests.cs:122`, `RealDevinOrchestrationChainTests.cs:249`) setzen `SmartOrchestrationEnabled = true` explizit — die Default-Verschärfung auf den sicheren CLR-Default `false` bricht die Bestandstests nicht, und die Schaltertests steuern den Zustand explizit über `SetSmartOrchestrationEnabledAsync`.
- **Vertragsdoku:** `docs/contracts/internal-mcp-tools-v1.md:28,71` dokumentiert den neuen stabilen Fehlercode in der Fehlercode-Liste und am Werkzeug selbst konsistent zur Implementierung (retrybar, frischer Read, Reaktivierungsverhalten).
- **Testqualität der Neuzugänge:** saubere Arrange-Act-Assert-Struktur, ein fachlicher Fall je Methode (der MCP-Test prüft einen zusammenhängenden Sperr-/Reaktivierungs-Lebenszyklus an derselben Arrange-Basis), Assertion am fachlichen Verhalten (Fehlercode, Nicht-Leak-Marker, Wiederkehr) statt an Implementierungsdetails. Keine Smells, kein toter Code, keine Konventionsabweichungen im Iterationsdelta festgestellt.

## Prüfrahmen

Reine statische Review-Prüfung des Working Trees auf Basis von `e662b0f` (merge-base gegen `projekt-ereignisverarbeitung`) plus uncommitteter Iterationen. Gemäß Vorgabe wurden keine Builds und keine Tests ausgeführt und keine Produktiv- oder Testdateien geändert. Endrunde mit Fokus auf der Schließung des Vorrunden-Befunds und den auftragsgemäßen Schwerpunktfragen; die vollständige Erstprüfung der übrigen Branch-Inhalte erfolgte in den Vorrunden (review-code.1.md/review-code.2.md), deren sonstige Feststellungen unverändert Bestand haben.

## Geprüfte Dateien

- `src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs` (vollständig)
- `src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs` (vollständig)
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs` (relevante Abschnitte: Zustellschleife, Schalter-Gates, EnsureSessionAsync)
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs` (Schalter-/Pausen-Lesepfade)
- `src/Softwareschmiede.App/ViewModels/ProjectDetailViewModel.cs` (Statustexte Abschnitt ~380-404)
- `src/Softwareschmiede.Tests/Application/Services/OrchestrationMcpToolServiceTests.cs` (neuer Test und Harness-Kontext)
- `src/Softwareschmiede.Tests/Application/Services/OrchestrationPromptComposerTests.cs` (vollständig gelesener relevanter Kopf inkl. aller Initialprompt-Tests)
- `src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSmartEnabledTests.cs` (Testliste und erweiterter Bestandsfall-Test)
- `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationSessionHarness.cs` (Seeds, Diff-Ausschnitt)
- `src/Softwareschmiede.Tests/Infrastructure/Orchestration/OrchestrationMcpServerTests.cs` / `RealCopilotOrchestrationChainTests.cs` / `RealDevinOrchestrationChainTests.cs` (Seed-Fundstellen)
- `src/Softwareschmiede.Tests/Application/Services/OrchestrationPromptTests.cs` (Schalter-Roundtrip-Tests)
- `docs/contracts/internal-mcp-tools-v1.md` (Fehlercode-Liste, list_project_events-Abschnitt)
- `docs/features/projekt-ereignisverarbeitung-schritt-1-projekt-schalter/review-code.2.md` (Vorrunden-Befund als Verifikationsmaßstab)
