# Code-Review

## Ergebnis

**Status:** Keine offenen Befunde mit Korrekturbedarf. Die in derselben Iteration erkannten Test-/Textabweichungen wurden behoben; verbleibende Punkte sind dokumentierte Entwurfsentscheidungen oder bewusst offene externe Verifikation.

Geprüft wurde der vollständige Produktionsdiff in:

- `src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationService.cs`
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs`
- `src/Softwareschmiede/Infrastructure/Orchestration/OrchestrationSkillBridge.cs`
- `src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationLayoutFactory.cs`
- `src/Softwareschmiede/Infrastructure/Orchestration/CopilotOrchestrationLayoutFactory.cs`
- `src/Softwareschmiede/Infrastructure/Orchestration/DevinOrchestrationAgentBackend.cs`
- `src/Softwareschmiede.AcpTestServer/Program.cs` (nur Testwerkzeug)
- den beiden geänderten XAML-Dateien sowie den zugehörigen Tests.

## Bewertung nach Bereichen

### Prompt-Zusammensetzung

- Die Trennung ist sauber: `BuildSystemPrompt` ist der anwendungsverwaltete Host-Vertrag, `BuildOrchestrationRulebook` der anwenderhoheitliche Steuerabschnitt, `BuildUserPromptOnlySystemPrompt` die eingeschränkte Zwischenprompt-Variante. Dadurch ist die DF-1/DF-2-Grenze im Code wiedererkennbar und nicht nur in Kommentaren behauptet.
- Die Konfliktregel ist im Prompt explizit: Das Anwenderregelwerk steuert fachlich innerhalb der Hostgrenzen, kann aber Schnittstelle, Idempotenz oder Injection-Schutz nicht außer Kraft setzen. Das ist die bestmögliche Prompt-seitige Behandlung; die deterministische Absicherung verbleibt korrekt bei MCP/Host.
- Der Injection-Schutz ist zweistufig sinnvoll: statische Verhaltensregeln plus nicht vorhersagbares Boundary-Token pro Batch. `RandomNumberGenerator` ist hier angemessen; das Token wird nicht persistiert und muss nur für den jeweiligen Batch unvorhersagbar sein.
- Unparsebare `NormalizedPayload`-Werte werden als JSON-Stringdatum transportiert. Das verhindert sowohl stille Datenverluste als auch einen Ausnahmepfad, der Ereignisse unverarbeitbar machen würde.
- Der Regelabschnitt wird vor den untrusted Ereignisdaten wiederholt. Damit ist die gewünschte Verankerung nicht nur einmal am Sessionanfang, sondern im selben Kontext wie die fachliche Verarbeitung sichtbar.

### Session-Host und DF-4-Laufzeitverhalten

- Der Session-Snapshot (`_sessionOrchestrationRulebook`) ist die richtige Konsistenzentscheidung: Profil, Initialprompt und Batchprompts einer bereits laufenden Session verwenden denselben Regelstand. Gleichzeitig wird die Wirksamkeit des Regelwerks je Zustellrunde frisch geprüft, sodass nachträgliches Entfernen fail-closed erkannt wird.
- `userPromptOnlySession = !smartOrchestrationEnabled || !hasEffectiveRulebook` verhindert korrekt, dass ein fehlendes Regelwerk durch die Zwischenprompt-Ausnahme faktisch umgangen wird. Ereignisdaten werden zusätzlich bereits gar nicht gebündelt.
- Der Übergang von prompt-only zu regelwerkverankerter Arbeit nutzt kein riskantes in-place-Profilupdate, sondern den bestehenden evidenzgebundenen Teardown. Bei unvollständigem Teardown wird ein Ersatzstart zurückgehalten; Parallelagenten werden vermieden.
- `_lastUnhandledError` bleibt bis zum ersten erfolgreichen quittierten Fortschritt sichtbar. Das ist konsistent zur bestehenden Fehlersemantik und verhindert, dass ein bloßer späterer Leerlauf den Befund fälschlich ausblendet.
- `HasEffectiveOrchestrationRulebookAsync` führt zwei kleine lesende Datenbankabfragen je Prüfung aus. Das ist angesichts der Batch-/Sessionfrequenz unkritisch und einfacher als eine fragilere kombinierte Projektion.

### Aktivierungsgate

- Die fail-closed-Verweigerung erfolgt vor dem Schreiben des Schalterwerts; ein persistenter Halbzustand ist ausgeschlossen.
- Die bewusste Verwendung von `InvalidOperationException` ist zwar kein eigenes Ergebnisobjekt, folgt aber dem bestehenden Muster des Services. Der UI-Pfad zeigt die handlungsleitende `Message` über den vorhandenen generischen Fehlerfang, und Service-/Hosttests sichern den Text ab.
- Die Deaktivierung bleibt regelwerkunabhängig zulässig — korrekt, weil ein Ausschalter niemals durch einen Konfigurationsmangel blockiert werden darf.

### Skill-Brücke

- Die Brücke erzeugt keine Inhalte und besitzt einen engen Scope: genau ein kanonischer Ordnername, keine allgemeine Benutzer-Skill-Übernahme. Das erfüllt die Scope-Entscheidung und begrenzt die Angriffs-/Fehlerfläche.
- Das Kopieren über einen vollständig aufgebauten temporären Geschwisterordner ist robuster als direktes Überschreiben einzelner Dateien: Ein Kopiermangel lässt den alten Snapshot unverändert, während ein fehlender Quellbestand den alten Snapshot entfernt.
- Reparse-Points werden sowohl am Wurzelordner als auch an Dateien/Verzeichnissen abgelehnt. Das passt zur Windows-Isolationsentscheidung und verhindert, dass der Snapshot auf Ziele außerhalb des kontrollierten Homes verweist.
- Die Brücke verwendet keine MCP-Konfiguration und verändert die kontrollierte `mcp_config.json` nicht; der Devin-Namenskollisionsmechanismus bleibt unangetastet.
- Die Kopplung an beide Layout-Factories ist klein und nicht in Worker-Backends oder allgemeine Dienste verteilt. Die Architekturtests sichern diese Negativgrenze.

### AcpTestServer-Erweiterung

- Das neue `mcpLog`-Verhalten ist auf das Testwerkzeug beschränkt und wird über die bestehende Verhaltensdatei aktiviert. Es verändert keine produktive MCP- oder Orchestrierungslogik.
- Der AK7-Test prüft mit diesem Log eine tatsächliche `tools/call`-Beobachtung statt nur Textcontainern. Das ist methodisch deutlich stärker, bleibt aber korrekt als Simulation ausgewiesen.

### UI/XAML

- Die Textänderungen sind rein deklarativ; keine neuen Commands, Bindings oder Interaktionszustände. Das XAML ist nach der Korrektur der deutschen Anführungszeichen wieder wohlgeformt — der abschließende volle Build kompiliert die Views fehlerfrei.
- Die Pflichtbedingung ist nun logisch eindeutig als Weder-noch formuliert; der konkrete Skill-Ablagepfad verbessert die Handlungsfähigkeit ohne einen neuen Interaktionspfad.

### Tests und Testcode

- Die Testmatrix deckt positive und negative Kernfäden ab: generischer Host-Vertrag, Verankerung in Profil/Initial/Batch, Injection-Abgrenzung, prompt-only-Garantie, DF-4-Aktivierung und Laufzeit, Skill-Refresh/Entfernung/Kollision, UI-Texte, Negativarchitektur.
- Die bestehende konsolidierte Orchestrierungs-E2E wurde mit einem globalen Testregelwerk DF-4-kompatibel gemacht. Das ist korrekt: Ihr Zweck ist die allgemeine Orchestrierungs-UI, nicht das Fehlen jeglichen Regelwerks; ohne diese Anpassung würde sie die neue gewünschte Blockade als vermeintlichen Regressionstestfehler auslösen.
- Der fokussierte Clipboard-Fehler in einem früheren Lane-Lauf wurde isoliert erneut grün ausgeführt und steht codepfadseitig außerhalb dieses Schritts. Er ist in `test-results.md` transparent dokumentiert.

## Bewusst akzeptierte Entwurfsentscheidungen / Restrisiken

- Die tatsächliche Befolgung von Prompt-Verankerungen durch ein LLM kann nicht deterministisch garantiert werden. Der Code verankert sie deshalb mehrfach und prüft sie lokal in einer Simulation; zusätzlich bleiben MCP-/Host-seitige Sperren deterministisch. Die echte CLI-/Skill-Restverifikation ist extern registriert.
- Dieselben Layout-Factories werden auch von Kompatibilitätsproben verwendet; ein vorhandener Nutzerskill kann damit auch dort vorhanden sein. Das spiegelt einerseits das spätere Laufzeitlayout realitätsnäher, macht die Probe andererseits nutzerabhängiger. Der Plan verlangt keine getrennte Zertifizierungsausnahme; daher wurde dies nicht als Fehler, sondern als transparente Entwurfskonsequenz eingeordnet.
- Prompt-Aktualisierungen wirken nicht in einer bereits laufenden Session. Das ist ausdrücklich gewünscht (konsistenter Snapshot) und in UI/Doku erklärt.

## Fazit

Der Produktionscode ist klein gehalten, folgt den bestehenden Host-/Factory-/Service-Mustern und erzwingt die sicherheitsrelevanten Entscheidungen fail-closed. Es wurden keine ungenutzten Abstraktionen, keine Worker-Ausweitung und keine neue Persistenz eingeführt. Aus Code-Sicht ist der Schritt nach den behobenen Reviewpunkten abschlussfähig.
