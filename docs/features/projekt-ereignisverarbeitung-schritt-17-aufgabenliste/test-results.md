# Test-Ergebnisse

Stand: 2026-12-26

## Ergebnis

**Status:** Feature- und Regressionsnachweis bestanden. Beide Lanes vollständig grün — reguläre Lane **3989 erfolgreich bei 0 Fehlern**, OS-Interface-Lane **119 erfolgreich bei 0 Fehlern**. Die schrittbezogene reale Abnahme (zwei konsolidierte FlaUI-Szenarien über den echten MCP-Werkzeugweg) ist Bestandteil der grünen OS-Interface-Lane und zusätzlich fokussiert mit Screenshot-Erzeugung bestanden.

## Ausführungsnachweise

| Nachweis | Selbst ausgeführter Befehl / geprüftes Artefakt | Ergebnis |
|---|---|---|
| Vollständiger Build | `dotnet build src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj` (projektweit transitive) | Exit 0, „Der Buildvorgang wurde erfolgreich ausgeführt." |
| Fokussierte Schritt-17-Abnahme (beide Szenarien) | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR=<shots> dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~OrchestratedTaskListE2ETests"` | Exit 0; **2 erfolgreich, 0 Fehler, 0 übersprungen**, Dauer 37 s |
| Reguläre stabile Lane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` | Exit 0; **3989 erfolgreich, 0 Fehler, 3 übersprungen, 3992 gesamt**, Dauer 7 min 22 s |
| OS-Interface-Lane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface"` | Exit 0; **119 erfolgreich, 0 Fehler, 12 übersprungen, 131 gesamt**, Dauer 27 min 42 s |

| Formatprüfung | `dotnet format Softwareschmiede.slnx --verify-no-changes` | Exit 0, keine Ausgabe |

## E2E-Abdeckung der Akzeptanzkriterien

| Akzeptanzkriterium | Test / Nachweis | Ergebnis |
|---|---|---|
| 1. Orchestrierte Aufgabe in zentraler aktiver Liste UND projektinterner Liste, aus beiden aufrufbar | `OrchestratedTaskList_McpCreationDedupeAndControl_E2E`: `WorkItemNavigate:{titel}` in `ActiveWorkItemsListMenu` gefunden und angeklickt; Detailansicht mit laufender CLI und Titel im Info-Panel; anschließend `OpenWorkItemsList`-ListItem im Projekt per Doppelklick geöffnet, erneuter Nachweis | Bestanden |
| 2. Geöffnete orchestrierte Aufgabe funktional wie klassische (eigene Prompts, Berechtigungen) | `OrchestratedTaskAcp_McpSendPromptChatVisibilityAndEditing_E2E`: manueller Prompt über Standard-`SendAcpPrompt`-Weg; Berechtigungskarte erscheint, „Einmal erlauben" beantwortbar; `ACP_TEST_DONE` für den manuellen Prompt | Bestanden |
| 3. Orchestrierer-`send_prompt` im selben Aufgabenchat, keine Technikansicht | Szenario B: echter MCP-JSON-RPC-Weg (initialize, `start_cli`, `send_prompt` mit CONFIRMATION_REQUIRED-Schranke und bestätigter Zustellung `delivered`); `ORCH-ACP-PROMPT-*` per `WaitForAcpEntryText` im selben Session-Chat; Negativnachweis: kein `OrchestrationQueueList`/`OrchestrationQueueTitle` in der Aufgabenansicht. Szenario A zusätzlich im CLI-Modus: `send_prompt`-Zustellung in dieselbe laufende Session | Bestanden |
| 4. sourceKey-Dedupe unverändert, keine Duplikate, keine separate Orchestrierungsliste | Szenario A: wiederholter `start_issue_task` meldet vertragsgemäß `ALREADY_ACTIVE` mit derselben workItemId in `error.details` (laufende Wiederverwendung — der `deduplicated:true`-Erfolgspfad ist in `OrchestrationMcpToolServiceTests.StartIssueTask_CreatesStartsAndDeduplicates` unit-abgesichert); DB-Nachweis genau einer `IssueReference` zu Issue 42; `Assert.Single` über alle ListItems mit dem Titel; kein `OrchestrationWorkItemsList`-Element | Bestanden |
| 5. Ist-Verifikation dokumentiert, kleine Lücken behoben oder begründet | `inventory.md` (struktureller Ist-Nachweis), `review.md`, `review-usability.md`: L2 einheitliche Sprecheranzeige bewusst belassen; L3 test-only geschlossen | Bestanden |

## Reale End-to-End-Abnahme und Sichtprüfung

Die Abnahme lief gegen real gestartete `Softwareschmiede.App.exe`-Instanzen; der Orchestrierer-Verkehr
ging über den echten internen MCP-Server per HTTP-JSON-RPC mit Bearer-Token (Zugang über die
test-only Aufzeichnungsnaht). Neun Screenshots wurden erzeugt, selbst geöffnet und visuell geprüft;
sie liegen unter `acceptance/`:

- `schritt17-a-01-zentrale-liste.png` — Seitenleiste „Aktive Aufgaben" mit „SCM Referenz 42" einheitlich neben klassischer Aufgabe,
- `schritt17-a-02-detail-aus-zentraler-liste.png` — aus der zentralen Liste geöffnete Detailansicht: Standard-Ribbon, Status „Started", gefülltes Protokoll,
- `schritt17-a-03-projektliste.png` / `schritt17-a-04-detail-aus-projektliste.png` — Projektansicht mit Orchestrierungs-Kachel und aus der Projektliste geöffnete Aufgabe,
- `schritt17-a-05-projektliste-nach-dedupe.png` — projektinterne Aufgabenliste: „SCM Referenz 42 / Started" genau einmal als oberster Eintrag zwischen klassischen Aufgaben, keine separate Orchestrierungsliste,
- `schritt17-b-01-orchestrierer-prompt-im-chat.png` — Orchestrierer-Prompt `ORCH-ACP-PROMPT-*` als Benutzernachricht im selben ACP-Aufgabenchat mit anschließender Plan-/Ergebnisfolge,
- `schritt17-b-02-permission-karte.png` — unveränderte Berechtigungskarte,
- `schritt17-b-03-manueller-prompt-abgeschlossen.png` — Orchestrierer- und manueller Prompt vollständig abgearbeitet im selben chronologischen Chat; Eingabefeld frei.

Die Sichtprüfung bestätigt: keine optische Sonderbehandlung orchestrierter Aufgaben, verständliche
Status-/Chatdarstellung, keine abgeschnittenen oder leeren Bereiche, dunkles Theme konsistent.

## Umgebungsbefund während der Iteration (kein Produktfehler)

Während der Testiteration blockierte ein verwaister Windows-Firewall-Zustimmungsdialog
(`PickerHost`, „Windows-Sicherheit" für ein fremdes Testprogramm `FinanceManager.Tests.E2E` aus
einer anderen Maschinensession) die Vordergrund-Mauseingabe der gesamten Sandbox und ließ
sämtliche FlaUI-Klicks ins Leere laufen. Nach dem Schließen des verwaisten Dialogs liefen beide
Szenarien ohne weitere Umgebungsfehler. Die Navigation im Test wurde zusätzlich gegen solche
Interferenz gehärtet (klickwiederholende Zustandsnavigation statt Einzelklick).

## Release-Notes-Bewertung

Schritt 17 ändert kein anwendersichtbares Verhalten: Die Produktivänderung ist ausschließlich die
test-only MCP-Zugangsnaht im Aufzeichnungs-Backend (nur aktiv mit gesetzter Test-Umgebungsvariable).
Die verifizierte einheitliche Aufgabenliste war bereits das seit Schritt 6 bestehende Verhalten.
Daher wird **kein** neuer Release-Notes-Eintrag erzeugt; die verbindliche Verhaltenszusage wurde
stattdessen in der Hilfe (`docs/help/projekte/orchestrierung-betrieb.md`) und der README präzisiert.
