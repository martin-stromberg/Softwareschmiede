# Bestandsaufnahme — Schritt 17: Einheitliche Aufgabenliste und unveränderte Aufgabenfunktionsweise

**Datum:** 2025 (Schritt 17, Verifikations-Schritt)
**Verfahren:** Code-basierte Ist-Analyse der drei Perspektiven (zentrale Liste, Projektliste, Aufgabendetailansicht) plus Dedupe-/send_prompt-Pfad. Zeilenangaben beziehen sich auf HEAD `ca3fb991`.

## 1. Zentrale aktive Aufgabenliste (Seitenleiste / Dashboard)

**Datenfluss:**

- `MainWindowViewModel.RefreshActiveWorkItemsAsync` (`src/Softwareschmiede.App/ViewModels/MainWindowViewModel.cs:450-471`) ruft `IActiveWorkItemsService.GetActiveWorkItemsAsync` auf und mappt jedes Element über `MapActiveWorkItemPanelItem` (Zeilen 492-559) in ein `ActiveWorkItemPanelItem`.
- Filter liegt ausschließlich in `WorkItemService.GetActiveWorkItemsAsync` (`src/Softwareschmiede/Application/Services/WorkItemService.cs:1238`): `IsActiveOrWaitingPredicate` (Status Started/Waiting). **Es gibt keinerlei Filterung nach Entstehungspfad** (manuell vs. orchestriert) — eine Aufgabe ist entweder in diesem Status oder nicht.
- `MapActiveWorkItemPanelItem` verwendet nur allgemeine Aufgabenfelder (Titel, Repository, KI-Plugin, Kind, Laufstatus). Kein Sonderweg für orchestrierte Aufgaben.
- UI: `ActiveTasksListControl` in `MainWindow.xaml:172-176`, `ItemsSource={Binding ActiveWorkItemsList}`, Klick über `NavigateToWorkItemCommand` → `NavigateToWorkItem(Guid)` (Zeile 474-490), das ein `TaskDetailViewModel` erzeugt und `WorkItemId` setzt. **Derselbe Öffnen-Pfad wie für klassische Aufgaben.**
- Dashboard nutzt dieselbe `ActiveWorkItemsList`-Collection (`MainWindowViewModel.cs:347`).

**Zwischenfazit:** Eine orchestriert gestartete Aufgabe hat Status `Started` (durch `StartCreatedWorkItemAsync`/OrchestratedWorkItemStarter) und erscheint damit zwangsläufig in der zentralen Liste. Strukturell kein Ausschluss möglich. Verbleibender Verifikationspunkt: tatsächliche Sichtbarkeit per E2E-Screenshot belegen.

## 2. Projektinterne Aufgabenliste

**Datenfluss:**

- `ProjectDetailViewModel.LoadAsync` nutzt `WorkItemService.GetByProjectAsync` (`WorkItemService.cs:60`): Filter `projectId + Status != Archived`. Kein Entstehungspfad-Filter.
- Aufteilung offene/nicht abgeschlossene Listen in `UpdateWorkItemViews()` (`ProjectDetailView.xaml` ~Zeile 770: `OpenWorkItemsList`/`NotFinishedWorkItems`).
- Öffnen über `OpenWorkItem` → `TaskDetailViewModel` (`ProjectDetailViewModel` ~Zeile 1504) — identischer Detailpfad wie in der zentralen Liste.

**Zwischenfazit:** Orchestrierte Aufgaben sind reguläre `WorkItem`-Entities desselben Projekts; die projektinterne Liste kann sie strukturell nicht ausschließen. E2E-Beleg ausstehend.

## 3. Aufgabenerzeugung und Dedupe über sourceKey

- `OrchestrationMcpToolService.StartIssueTaskAsync` (`src/Softwareschmiede/Application/Services/OrchestrationMcpToolService.cs:673-711`):
  - `sourceKey = ScmEventTaskResolver.IssueSourceKey(reference)` (Zeile 706) — kanonischer Quellschlüssel wie im Ingestions-Pfad.
  - Vorabprüfung `db.IssueReferences.AnyAsync(x => x.SourceKey == sourceKey)` (Zeile 707) bestimmt vertragliche `created`/`deduplicated`-Felder.
  - `CreateFromIssueEventAsync(session.ProjectId, info, repositoryId, sourceKey, ct)` (Zeilen 708-709) — **derselbe Service wie der manuelle/klassische Pfad**; es gibt keine separate Orchestrierungs-Aufgabentabelle und keine eigene Orchestrierungsliste.
  - Start über gemeinsames `StartCreatedWorkItemAsync` (Zeile 710) → `OrchestrationExecutionGateway.StartOrRestartAsync` → `IOrchestratedWorkItemStarter` (nutzt dieselbe Plugin-Auflösung inkl. Projekt-Scope, `IOrchestrationExecutionGateway.cs:96-124`).
- Security-Alert- und Pull-Request-Pfade analog (`StartSecurityIssueTaskAsync` Zeilen 713+, Dedupe über `GetByAlertSourceKeyAsync`).

**Zwischenfazit:** Dedupe-Vertrag unverändert und dokumentiert; Wiederaufruf desselben Events erzeugt keine Duplikate. Zu verifizieren: keine Doppelanzeige in den Listen, keine separate Orchestrierungsliste existiert (bestätigt — keine gefunden).

## 4. send_prompt und Transkript-Sichtbarkeit

- `send_prompt` (`OrchestrationMcpToolService` ~Zeilen 1100-1145): prüft Projektbindung, Pausen, `execution.IsRunning`, einmalige Bestätigungsschranke, dann `execution.SendPromptAsync(workItemId, promptText, ct)`.
- `OrchestrationExecutionGateway.SendPromptAsync` (`IOrchestrationExecutionGateway.cs:128-167`): holt **dieselbe aktive CLI-Session** über `aiExecution.GetCliSession(workItemId)` und ruft `session.WritePromptAsync(promptText, ct)` auf — identischer Transportweg wie manuelle Prompts aus der Aufgabendetailansicht.
- ACP-Pfad: `AcpSession.SendPromptAsync` (`src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs:178-205`) schreibt ein **lokales User-Echo** in den Verlauf (`_pendingUserEcho`, Zeile 205). Da das Echo in der Session selbst entsteht, erscheint ein über `send_prompt` zugestellter Orchestrierer-Prompt als gewöhnliche Benutzernachricht im selben Aufgabenchat — unabhängig davon, ob die Detailansicht gerade offen ist (Transkript wird beim Öffnen wiederangebunden).

**Beobachtung / mögliche Feinschliff-Frage:** Das lokale Echo unterscheidet nicht zwischen manuell eingegebenem Prompt und Orchestrierer-Prompt — beide erscheinen als Benutzernachricht (🗨). Die Anforderung verlangt nur, dass die Eingaben „in derselben Aufgabenchat-Ansicht nachvollziehbar erscheinen". Eine Herkunftsmarkierung ist nicht gefordert; Bewertung im Plan, ob dies als Lücke gilt oder als bewusst einheitliches Verhalten („unveränderte Funktionsweise") durchgeht. **Votum: kein Umbau** — ein Unterscheidungsmerkmal würde dem Schritt-Ziel „keine separaten Sonderwege" widersprechen; optional kann ein Vermerk in der Verifikationsdoku festhalten, dass die Darstellung bewusst identisch ist.

## 5. Aufgabendetailansicht (unveränderte Funktionsweise)

- `TaskDetailView.xaml:482` bettet `AcpSessionControl x:Name="AcpSessionPanel"` ein; `TaskDetailView.xaml.cs` `SetAcpSession` (Zeilen ~100-120) erzeugt pro Session ein `AcpSessionViewModel`.
- **Wiederanbindung:** `TaskDetailViewModel.LoadAsync` (`TaskDetailViewModel.cs:786-815`) bindet eine bereits laufende Session über `_aiService.GetCliSession(_workItemId)` wieder an und feuert `AcpSessionStarted` — d. h. eine orchestriert gestartete Session wird beim Öffnen der Detailansicht angehängt, ohne Neustart. Expliziter Kommentar Zeilen 803-808 (Issue-86-Fix aus früherem Schritt).
- `PreInputContent`: In `TaskDetailView.xaml` wird `PreInputContent` **nicht gesetzt** (leer). Das `ContentControl` in `AcpSessionControl.xaml:325-326` rendert dann nichts (null Content → keine Höhe). Die Warteschlangen-UI aus Schritt 14/15 erscheint nur im Projektchat (`ProjectDetailView.xaml:342-481`). **Keine unbeabsichtigte Übernahme in die Aufgabenansicht feststellbar** — E2E-Sichtprüfung zur Absicherung vorgesehen.
- Eingabefeld/Senden-Button (`AcpSessionControl.xaml:349-368`) sind generisch; manuelle Prompts aus einer orchestriert gestarteten Aufgabe laufen über denselben `WritePromptAsync`-Transport. Permission-Karten (`AcpPendingInteractionCard`) und Busy-Indikator sind sessionbezogen und damit identisch.
- Busy-Schutz: `AcpSession.SendPromptAsync` Zeilen 187-194 lehnt überlappende Prompts atomar ab — gilt gleichermaßen für UI- und Orchestrierer-Prompts (vertragliche Busy-Semantik unverändert).

## 6. E2E-Verifikationsinfrastruktur (vorhanden)

- `RecordingOrchestrationAgentBackend`/`...Factory` (test-only, aktiv bei `TestModeDetector.IsTestMode()` + env `SOFTWARESCHMIEDE_TEST_ORCHESTRATION_LOG`): prozessloser Orchestrierer-Backend-Ersatz mit Kontrolldatei `SOFTWARESCHMIEDE_TEST_ORCHESTRATION_CONTROL` (Ack-Modi, Fault Injection). Registrierung in `App.xaml.cs` ~Zeile 490.
- `OrchestrationMcpServer`: echter Loopback-HttpListener mit Bearer-Token pro Projekt/Session — ermöglicht echte `tools/call`-Aufrufe (`start_issue_task`, `send_prompt`) aus dem Test heraus, sofern Token/Endpoint zugänglich. **Offener Punkt:** Der Token wird aktuell nur im Orchestrierer-Prompt/Environment transportiert; für einen testseitigen Direktzugriff wäre eine kleine test-only Exposition nötig (z. B. im Recording-Backend die Session-Etablierung mitschreiben). Alternative: E2E erzeugt die Aufgabe über den normalen Simulationspfad und ruft `send_prompt` semantisch über dieselbe Gateway-Schicht ab.
- Bestehende Referenzen: `E2E_ProjectOrchestration.cs` (orchestrierte Session mit Recording-Backend, Screenshots `orch-*.png`), `E2E_AcpSessionMode.cs` (ACP-Testserver-Muster, `WaitForAcpEntryText`, Permission-Karten), `ScmE2EFixture` (GitHub-Simulator, liefert `IScmEventSource`-fähige Remote-Stubs für `ReadIssueAsync` — Grundlage für echte `start_issue_task`-Aufrufe).

## 7. Identifizierte Lücken und Risiken (Vorbewertung)

| # | Befund | Bewertung |
|---|--------|-----------|
| L1 | Kein struktureller Ausschluss orchestrierter Aufgaben in beiden Listen (nur Statusfilter) | Verifikation per E2E ausreichend, kein Fix erwartet |
| L2 | Orchestrierer-Prompts erscheinen als generische Benutzernachrichten (kein Herkunftsmerkmal) | Bewusst einheitlich — dokumentieren, kein Umbau (siehe §4) |
| L3 | E2E-Zugriff auf echten MCP-`send_prompt`/`start_issue_task` benötigt ggf. test-only Token-Exposition | Kleiner, begrenzter Test-Seam-Eingriff möglich; im Plan entscheiden |
| L4 | `PreInputContent` in Aufgabenansicht leer — nur statisch geprüft | Visueller Screenshot-Nachweis im E2E |
| L5 | Wiederanbindung laufender orchestrierter Sessions beim Öffnen der Detailansicht | Code-seitig vorhanden (Issue-86-Fix); E2E-Beleg offen |

## 8. Konsequenz für den Plan

Der Schritt ist wie erwartet verifikationsdominant: Die Kernarchitektur (gemeinsame `WorkItem`-Entities, gemeinsame Listen-Services, gemeinsamer Session-Transport) erzwingt die Einheitlichkeit bereits strukturell. Der Plan konzentriert sich auf:

1. E2E-Hauptnachweis (FlaUI, konsolidiert in möglichst wenigen Testmethoden): orchestrierte Aufgabe erscheint in zentraler Liste **und** Projektliste, aus beiden öffnenbar, Detailansicht zeigt Session, Orchestrierer-`send_prompt` im selben Chat sichtbar, manuelle Eingabe weiterhin möglich, keine Duplikate bei erneutem `start_issue_task` desselben Issues.
2. Screenshots + visuelle Inspektion als Pflichtbeleg.
3. Kleinster Feinschliff nur falls der E2E reale Lücken zeigt; Entscheidung zum MCP-Testseam (L3) als einziger vorab absehbarer Eingriff.
