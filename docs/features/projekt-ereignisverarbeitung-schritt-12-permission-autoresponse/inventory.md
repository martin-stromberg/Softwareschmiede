# Bestandsaufnahme

Hinweis zur Lifecycle-Ausführung: Diese Instanz ist selbst ein Subagent ohne technische Möglichkeit, weitere frische Subagenten zu starten. Die Lifecycle-Schritte werden daher — entsprechend der dokumentierten Ausnahme — direkt, aber artefaktgetrennt ausgeführt.

## Geprüfte Fakten (selbst geprüft)

### Klassische/Worker-ACP-Sessions (`AcpSession`)

- `src/Softwareschmiede/Infrastructure/Acp/AcpSession.cs`, `HandleIncomingRequestAsync` (~Zeilen 352–378): Jeder `session/request_permission` wird als `PendingPermission` registriert, setzt `CliRuntimeStatus.WaitingForInput`, schreibt einen Notice-Eintrag („Berechtigungsanfrage…“) und löst `InteractionRequested` aus. Die JSON-RPC-Antwort ist die erst später zu erfüllende `pending.Completion.Task`; ohne Beantworter pendelt sie unbegrenzt.
- `RespondToInteractionAsync` (~Zeilen 309–350) validiert die Options-ID, markiert die Anfrage als beantwortet, entfernt sie aus den Pending-Listen, setzt den Status bei laufendem Turn wieder auf `Running` und erfüllt die korrelierte JSON-RPC-Antwort mit `selected` oder `cancelled`.
- Produktiv abonniert ausschließlich `src/Softwareschmiede.App/ViewModels/AcpSessionViewModel.cs` das Ereignis: Konstruktorzeilen ~125–139 (`_session.InteractionRequested += OnInteractionRequested`), Dispose-Zeilen ~592–599 entfernen die Subscription wieder. `TaskDetailView.xaml.cs` Zeilen ~185–199 erzeugt dieses ViewModel nur beim Einbinden einer ACP-Session in die geöffnete Detailansicht und verwirft es beim Wechsel/Schließen.
- Das Eventlog (`AcpSessionEvent`) enthält Sequenz und `TimestampUtc` und ist die Grundlage der Reattach-Hydratation (`AcpSessionViewModel` Zeilen ~134–139). Ein zusätzlicher Notice-Eintrag ist daher im Session-Verlauf sichtbar und überlebt ein UI-Reattach innerhalb derselben App-Laufzeit.
- `AcpTranscriptRecorder` zeichnet unabhängig die JSON-RPC-Frames auf. Die tatsächliche Response ist damit ebenfalls als `session/request_permission.response` nachweisbar; der Mitschnitt ist aber flüchtig (vgl. Hinweis in `AiExecutionService` ~Zeilen 633–660).
- Mehrere überlappende Permission-Requests werden bereits einzeln verwaltet (`_pendingPermissions` plus `_pendingPermissionOrder`, Zeilen ~19–20); die Beantwortung ist daher grundsätzlich wiederholungsfest.

### Orchestrierer-ACP-Sessions (`OrchestratedAcpSession`)

- `src/Softwareschmiede/Infrastructure/Orchestration/OrchestratedAcpSession.cs` besitzt eine eigene, UI-lose `HandleIncomingRequestAsync` (~Zeilen 584–596). Sie beantwortet jede Berechtigungsanfrage aktuell sofort mit `PermissionCancelledOutcome()` und zählt sie in einer bewusst geheimnisfreien Diagnose.
- Diese bestehende Behandlung verhindert zwar ewiges Pendeln, erfüllt aber nicht die bestätigte Policy „gewähren inkl. exit_plan_mode“: Gerade mode-transition-Permissions würden weiterhin abgebrochen.
- Der Orchestrierungshost persistiert kuratierte Agenten-Updates durable: `ProjectOrchestrationSessionHost.PersistAgentUpdatesAsync` (~Zeilen 1515–1544) entnimmt `DrainUpdates()`, mappt sie über `ProjectOrchestrationTranscriptMapper` und speichert `ProjectOrchestrationTranscriptEntry` inklusive `TimestampUtc`.
- `ProjectOrchestrationTranscriptMapper` bildet derzeit `agent_message_chunk`, `agent_thought_chunk`, `tool_call`, `tool_call_update`, `plan` und `current_mode_update`; unbekannte Arten werden verworfen (Zeilen ~22–32). Ein hostseitig erzeugtes Permission-Audit-Update benötigt daher eine explizite Mapping-Regel.

### Bestehende Sichtbarkeit manuell bedienter Sessions

- Bei einem UI-abonnierten Request zeigt `AcpSessionViewModel` eine Berechtigungskarte (`PendingInteraction`, Warteschlange für Überlappungen, Zeilen ~158–170 und ~328–354). E2E-Tests existieren in `src/Softwareschmiede.Tests/E2E/E2E_AcpSessionMode.cs` und warten u. a. über `TaskDetailView` Zeilen ~486–493 auf die Karte und deren Optionsbuttons.
- Der Zustand ist zusätzlich außerhalb der Detailkarte als Laufzeitstatus erkennbar: `AcpSession` setzt `WaitingForInput`; `AiExecutionService.GetLiveRunStatus` (~Zeilen 163–175) projiziert ihn auf `WorkItemRunStatus.WaitingForInput`; `TaskDetailViewModel` zeigt u. a. „CLI-Status: Wartet auf Eingabe“ (~Zeile 1946). Eine zusätzliche neue Statusanzeige ist für diesen Schritt daher nicht zwingend.

## Bewertung der technischen Varianten für „unbeaufsichtigt“

1. **Session-Herkunft/Startmodus (orchestriert vs. manuell gestartet):**
   - Vorteil: konservative Sicherheitsabgrenzung; manuell gestartete Sessions würden nie automatisch gewähren.
   - Nachteil: Die Herkunft sagt nichts über die aktuelle Interaktionsmöglichkeit. Ein orchestrierter Worker kann in der UI geöffnet werden; ein manuell gestarteter Prozess kann unbeobachtet weiterlaufen. Zusätzliche Parameter müssten durch mehrere Serviceschichten verändert werden und blieben trotzdem dynamisch falsch.
2. **Vorhandensein eines `InteractionRequested`-UI-Abonnenten:**
   - Vorteil: beschreibt exakt die aktuelle Interaktionsmöglichkeit. Die einzige produktive Subscription entsteht beim Einbinden der Session in `TaskDetailView` und endet mit deren ViewModel. Ohne Abonnent ist eine Beantwortung durch einen Menschen technisch unmöglich — genau der Issue-#598-Fehlerfall. Die Auswahl ist dynamisch und erfordert keine Herkunftsnachverfolgung.
   - Nachteil: Eine manuell gestartete, aber aktuell nicht geöffnete Session gilt ebenfalls als unbeaufsichtigt. Das entspricht der bestätigten Formulierung „Sessions ohne UI-Interaktionsmöglichkeit“, ist aber sicherheitsrelevant und muss im Plan/der Dokumentation explizit sein.
3. **Hybrid Herkunft + UI-Abonnent:**
   - Vorteil: noch konservativer für klassische Sessions.
   - Nachteil: widerspricht der Anforderung, „unbeaufsichtigt“ als fehlende UI-Interaktionsmöglichkeit zu bestimmen; klassische unbeobachtete Sessions könnten weiterhin verhungern. Hohe Durchziehkomplexität ohne eindeutigen fachlichen Gewinn.

**Bewertete Entscheidung für die Planung:** Variante 2. Maßgeblich ist zum Eingangszeitpunkt des Requests, ob `InteractionRequested` mindestens einen Abonnenten hat. Kein Abonnent bedeutet unbeaufsichtigt und löst die Auto-Policy aus; mindestens ein Abonnent bedeutet UI-angemeldet und lässt das bisherige manuelle Verhalten unverändert. Da die UI-Subscription exakt an die sichtbare Session-Einbettung gebunden ist, ist dies die technisch sauberste verfügbare Annäherung an „aktuell bedienbar“.

## Allow-Auswahl und Protokollfakten

- Die normalisierte Option ist `AcpPermissionOption(OptionId, Name, Kind)` (`AcpSessionEvent.cs` Zeilen ~62–66). Der Fake-Agent und der ACP-Testserver verwenden die ACP-konformen Kind-Werte `allow_once`, `reject_once` (`FakeAcpAgent` ~Zeilen 223–227; Testserver ~Zeilen 846–850).
- Als „beste passende Allow-Option“ bietet `allow_once` die geringste dauerhafte Privilegierung und ist wegen der geforderten Wiederholungsfestigkeit ausreichend. Daher Priorität: exakt/erkennbar `allow_once`, danach sonstige `allow*`-Kinds/IDs (z. B. `allow_always`) in angebotener Reihenfolge. Ohne erkennbare Allow-Option: `cancelled`.

## Querschnittsliste

- Produktiv betroffen: `AcpSession`, `OrchestratedAcpSession`, `ProjectOrchestrationTranscriptMapper`.
- Testseitig betroffen: `AcpSessionTests`, `FakeAcpAgent`, `OrchestratedAcpSessionShellTests`, ggf. Zertifizierungsdiagnosen (`DevinOrchestrationCertifier`, `CopilotOrchestrationCertifier`, `OrchestrationRealServerCertifier`), da die bisherige Zählung „Cancelled“ semantisch nicht mehr zutrifft.
- Nicht betroffen: Devin-CLI, Permission-Mode-Konfiguration `smart`, CLI-/ConPTY-Pfad, Datenbankschema (keine neue persistente Entität nötig).
