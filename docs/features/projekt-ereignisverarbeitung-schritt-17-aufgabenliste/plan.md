# Umsetzungsplan — Schritt 17: Einheitliche Aufgabenliste und unveränderte Aufgabenfunktionsweise

**Typ:** Verifikationsdominant mit begrenztem Feinschliff — kein Neubau.
**Basis:** `inventory.md` (Bestandsaufnahme mit Lücken-Vorbewertung L1–L5).

## Zielbild

Die fünf Akzeptanzkriterien werden durch einen konsolidierten, echten End-to-End-Nachweis belegt: Eine über den **realen MCP-Werkzeugweg** (`start_issue_task`/`send_prompt` als JSON-RPC über den echten Loopback-MCP-Server) erzeugte und gesteuerte Aufgabe erscheint in beiden Aufgabenlisten, ist aus beiden öffnenbar, verhält sich in der Detailansicht wie eine klassische Aufgabe und zeigt Orchestrierer-Prompts im selben Aufgabenchat. Dedupe wird per Wiederholungsaufruf ohne Duplikat nachgewiesen.

## Entscheidungen aus der Bestandsaufnahme

1. **L2 (kein Herkunftsmerkmal für Orchestrierer-Prompts):** Bewusst einheitliches Verhalten — wird dokumentiert, **kein Umbau**. Begründung: Das Schritt-Ziel „keine separaten Sonderwege, unveränderte Aufgabenfunktionsweise" verlangt gerade die identische Darstellung; eine Sondermarkierung wäre ein neuer Sonderweg.
2. **L3 (MCP-Testseam):** Einziger vorab absehbarer Produktivcode-Eingriff, test-only und klein: Das ohnehin test-only `RecordingOrchestrationAgentBackend` erzeugt beim Sessionstart — analog zum Produktivbackend — den sessionbezogenen MCP-Zugang über `IOrchestrationMcpServer.StartSessionAsync` und schreibt Endpunkt+Token atomar in eine Zugangsdatei neben dem Aufzeichnungslog. Ohne diesen Seam kann kein Test den echten MCP-Server erreichen, weil Tokens nur im Klartext an den (hier nicht existierenden) Agentenprozess gingen. Der Seam verändert kein Produktivverhalten (registriert nur im instrumentierten Testmodus, App.xaml.cs:485-497).
3. **L1/L4/L5:** Reine Verifikation per E2E/Screenshot, keine Codeänderung erwartet.

## Architektur des Nachweises

### Zerlegung der Akzeptanzkriterien in zwei konsolidierte E2E-Szenarien

Der echte `start_issue_task`-Pfad erfordert ein `IScmEventSource`-fähiges SCM-Plugin (nur GitHub) mit providerseitiger Repository- und Issue-Auflösung. Die vorhandene SCM-E2E-Infrastruktur (`ScmE2EFixture`, dateibasierter GitHub-Simulator über `SOFTWARESCHMIEDE_SCM_TEST_CONFIG`) kapselt genau das — schränkt die KI-Plugins aber auf den Konsolen-KiSimulator ein. Der ACP-Chat-Nachweis (Kriterium 3, Schritt-13/14/15-Abhängigkeit) braucht dagegen den ACP-Testserver im Devin-Plugin. Daher zwei Szenarien in **einer neuen konsolidierten Testklasse** mit je einer App-Instanz:

**Szenario A — `OrchestratedTaskList_McpCreationDedupeAndControl_E2E` (SCM-Fixture-Modus, eine App-Instanz):**
1. Fixture: `ScmE2EFixture` (GitHub-Simulator, Repository `scm-owner/scm-e2e`), zusätzlich `SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG` aktiv.
2. Projekt mit smarter Orchestrierung + Regelwerk seeden → Orchestrierungshost startet Recording-Session → Seam schreibt MCP-Zugangsdatei.
3. Test agiert als Orchestrierer: echter HTTP-JSON-RPC `tools/call start_issue_task` (issueNumber ohne vorhandene Aufgabe, z. B. 42 — Simulator liefert generisches Issue) mit requestId → **created:true**; Aufgabe erscheint in DB als reguläres WorkItem mit Status Started und laufender KiSimulator-Session.
4. Zentrale Liste: Titel in `ActiveWorkItemsListMenu` sichtbar (Screenshot) → Öffnen per Klick → Detailansicht der Aufgabe.
5. Projektinterne Liste: Navigation ins Projekt → Aufgabe in offener Aufgabenliste sichtbar (Screenshot) → Öffnen per Klick → Detailansicht.
6. `send_prompt` über echten MCP-Weg inkl. echter einmaliger Bestätigungsschranke (erster Aufruf ohne confirm → confirmation-required, zweiter mit confirm+confirmationId → delivered) → Prompt erreicht dieselbe Aufgaben-Session nachweislich im KiSimulator-Protokoll (`prompts.jsonl` bzw. Session-Protokoll).
7. Manuelle Eingabe in derselben geöffneten Detailansicht funktioniert weiterhin (Konsolenpfad: Terminal-Eingabe oder Prompt-Eingabe je nach Modus).
8. Dedupe-Nachweis: erneuter `start_issue_task` mit gleichem Issue und **neuer** requestId → **created:false/deduplicated**, keine zweite Aufgabe in DB, keine Doppelanzeige in den Listen.
9. Keine separate Orchestrierungsliste: Negativbeleg über UI-Baum/Screenshots.

**Szenario B — `OrchestratedTaskAcp_SendPromptChatVisibilityAndEditing_E2E` (Standard-Testmodus mit Devin-ACP-Testserver, eine App-Instanz):**
1. Devin-Plugin auf ACP-Modus + AcpTestServer-Executable konfigurieren (Muster aus `E2E_AcpSessionMode`).
2. Projekt mit smarter Orchestrierung; Seam liefert MCP-Zugang.
3. Aufgabe im Projekt anlegen und über echten MCP `start_cli` + `send_prompt` (mit Bestätigungsschranke) steuern — das ist exakt der produktive Orchestrierer-Zustellweg in eine ACP-Session.
4. Detailansicht öffnen: Orchestrierer-Prompt erscheint als Benutzernachricht im `AcpEntriesList`-Verlauf (Kriterium 3); Screenshot.
5. `PreInputContent` leer: keine Warteschlangen-UI in der Aufgabenansicht (Negativbeleg + Screenshot, Schritt-14/15-Seiteneffekt-Prüfung).
6. Eigener Prompt über die UI funktioniert; Busy-Verhalten/Texterhalt unverändert (Busy-Ablehnung des Servers bzw. Direktzustellung nach Turn-Ende — Muster aus `E2E_AcpSessionMode`); Permission-Karte erscheint und ist beantwortbar (Kriterium 2).
7. Screenshots + visuelle Sichtprüfung.

**Begründung der Zerlegung (wird in der Verifikationsdoku festgehalten):** Kriterien 1/4/5 (Listensichtbarkeit, Dedupe, Erzeugung) werden in Szenario A über den vollständig echten Erzeugungspfad belegt. Kriterien 2/3 (Detailansicht/Chat) hängen nicht am Erzeugungsweg — eine Aufgabe ist ab dem ersten Start ein reguläres WorkItem, und `send_prompt`/`start_cli` sind in beiden Szenarien derselbe reale MCP-Transport in dieselbe Session. Die Zerlegung ist dem Moduswechsel der Testinfrastruktur (SCM-Simulator ↔ ACP-Testserver schließen sich aus) geschuldet, nicht einer Schwächung des Nachweises.

### Implementierungsteile

| # | Teil | Art | Umfang |
|---|------|-----|--------|
| 1 | MCP-Zugangs-Seam im `RecordingOrchestrationAgentBackend` + Factory + App.xaml.cs-Übergabe von `IOrchestrationMcpServer` | test-only Feinschliff | klein (~80 Zeilen) |
| 2 | E2E-Hilfsbausteine: MCP-JSON-RPC-Client (HttpClient, Bearer, tools/call, Envelope-Parsing, confirmation-required/delivered), Warten auf Zugangsdatei | Testcode | klein |
| 3 | Szenario A (konsolidiert, SCM-Modus) | Testcode | mittel |
| 4 | Szenario B (konsolidiert, ACP-Modus) | Testcode | mittel |
| 5 | Verifikationsdokument `verification.md` mit Screenshot-Verzeichnis und Befund je Akzeptanzkriterium | Doku | klein |
| 6 | Produktivcode-Fixes **nur** falls die Verifikation echte Lücken zeigt | bedingt | minimal |

## Verifikations- und Qualitätsplan

1. Voller Build (`dotnet build Softwareschmiede.slnx`), danach fokussierter temporärer E2E-Lauf der neuen Tests (schnelle Iteration), dann **beide vollständige Lanes** synchron, niemals im Hintergrund, inline `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`:
   - regulär: `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`
   - OS-Interface: `--filter "Category=OsInterface"`
2. Screenshots aller Schlüsselzustände, anschließend visuelle Sichtprüfung (gelesen und bewertet).
3. Reviews: `review.md` (Plan-Review bedingt), `review-code.md`, `review-usability.md` (UI-relevant), `license-check.md` (keine neuen Abhängigkeiten erwartet — Testcode nutzt BCL-HttpClient).
4. Unit-Tests ergänzen wo sinnvoll (Seam ist test-only; Tool-Dedupe ist bereits in `OrchestrationMcpToolServiceTests` umfassend abgedeckt — kein Duplikat).

## Risiken und Nebenbedingungen

- FlaUI-Laufzeit: Zwei konsolidierte Methoden, je eine App-Instanz — entspricht der Konsolidierungsregel.
- SCM-Fixture-Init (17 Git-Workspaces) kostet Sekunden, ist aber etabliert; falls möglich wird eine schlankere Seed-Variante genutzt, ohne das Fixture-Modell zu ändern.
- Kein `Softwareschmiede.App.exe` beenden; bei Build-Locks Teilbuild + transparente Dokumentation.
- Bestätigungsschranke von `send_prompt`: Der erste Aufruf erzeugt einmalig eine Confirmation, erst der zweite liefert zu — der Test bildet genau diesen Vertrag ab (kein Umgehungshaken).
- Die MCP-Zugangsdatei enthält ein Bearer-Token im Klartext — liegt ausschließlich im temporären Testverzeichnis, wird wie das Aufzeichnungslog nie committed und ist nur im instrumentierten Testmodus wirksam.

## Offene Punkte (vor Implementierung zu prüfen)

- Genaues Envelope-Format der `tools/call`-Antwort und der confirmation-required-Payload (aus `OrchestrationMcpToolService`/`OrchestrationMcpServer` lesen).
- Ob `start_cli` für eine noch nie gestartete Aufgabe ohne lokalen Klon ausreicht oder die Aufgabe vorab klassisch gestartet werden muss (Szenario B) — wird beim ersten Implementierungsdurchlauf geklärt.
- Ob `start_issue_task`/`send_prompt` an die Regelwerkverankerung der Session gebunden sind (nicht-userPromptOnly) — Seam übernimmt den Modus aus dem Launch; die Host-Session mit Regelwerk ist der Normalfall bei vorhandenem Regelwerk.
