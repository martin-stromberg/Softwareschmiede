# Bestandsaufnahme

Stand: 2026-12-26, Branch `projekt-ereignisverarbeitung-schritt-13-transkript-konsolidierung`, Basis `projekt-ereignisverarbeitung` (`b89de07c`).

> Technische Abweichung vom Lifecycle: Diese Umgebung stellt dem Hauptagenten keinen Subagenten-Startmechanismus bereit; die Bestandsaufnahme wurde daher direkt mit denselben Eingaben und Belegpflichten erstellt.

## Zentrale Fundstellen

| Bereich | Befund | Fundstelle |
|---------|--------|------------|
| Persistenzmodell | `ProjectOrchestrationTranscriptEntry` enthält nur `Id`, `ProjectId`, `TimestampUtc`, `EntryType`, `Text`, `SessionId`, `BatchId`; keine Turn-ID, keine Sequenz, keine Tool-/Event-Korrelation und keine Gruppenidentität. | `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationTranscriptEntry.cs:7-34` |
| EF-Konfiguration | Tabelle besitzt Index `(ProjectId, TimestampUtc)` und `BatchId`-Index; keine eindeutige oder zusammengesetzte Ordnungs-/Korrelationsstruktur. | `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs:771-789` |
| Update-Mapping | `ProjectOrchestrationTranscriptMapper.Map` bildet jedes einzelne Update auf eine eigene Darstellung ab; Chunks werden unverändert als Text übernommen; `toolCallId` wird nicht extrahiert. | `src/Softwareschmiede/Application/Services/ProjectOrchestrationTranscriptMapper.cs:17-35,49-69` |
| Persistenzzeitpunkt | `PersistAgentUpdatesAsync` liest `session.DrainUpdates()` erst nach dem Turn und schreibt jedes gemappte Update als eigene Datenbankzeile. | `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1515-1544` |
| Turn-WarteLogik | `SendPromptWithTurnTimeoutAsync` wartet zentral auf den quittierten Prompt-Frame; dieser Punkt ist der geeignete einzige Ort für einen begleitenden Persistenz-Pump pro Turn. | `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs:1396ff` |
| Batch-Prompt | Vor der Zustellung wird der vollständig komponierte Batch-Prompt als `event-batch` in `Text` persistiert. | `ProjectOrchestrationSessionHost.cs:1335-1360` |
| Initialprompt | Der technische Initialprompt wird derzeit ebenfalls vollständig als `system`-Transkripttext persistiert. | `ProjectOrchestrationSessionHost.cs:1963-1971` |
| Permission-Audit | `host_permission_decision` wird nur bei `IsHostGenerated` als Notice abgebildet und Replay-sicher unterdrückt; diese Garantie muss erhalten bleiben. | `ProjectOrchestrationTranscriptMapper.cs:31,36-47`; Tests `ProjectOrchestrationTranscriptMapperTests.cs` |
| ACP-Tool-Korrelation | Das ACP-Protokoll trägt Tool-Korrelation als `toolCallId` oder `id`; diese Information geht im Orchestrierungsmapper derzeit verloren. | `src/Softwareschmiede/Infrastructure/Acp/Protocol/AcpProtocolDtos.cs:111-119` |
| Live-Updates | `IOrchestrationAgentSession.DrainUpdates()` ist destruktiv, aber thread-sicher implementiert; zeitnahes Entleeren während eines Turns ist technisch möglich. | `src/Softwareschmiede/Infrastructure/Orchestration/IOrchestrationAgentBackend.cs:53-57`; `OrchestratedAcpSession.cs:136-144` |
| Lesepfad | `ProjectOrchestrationInsightService.ListTranscriptAsync` liefert Rohzeilen nach Zeitstempel; keine Kompatibilitätsaufbereitung und keine Ereignisanreicherung. | `src/Softwareschmiede/Application/Services/ProjectOrchestrationInsightService.cs:113-126` |
| Anzeige | Die Schritt-10-Timeline rendert die gelieferten Einträge direkt; `event-batch` besitzt eigene Badge-/Artbehandlung. | `src/Softwareschmiede.App/ViewModels/OrchestrationDisplayItems.cs:17-58,101-129` |
| Ereignisdaten | `ProjectOrchestrationEvent` enthält `LocalSequence`, `EventKey`, `EventType`, `Kind`, `NormalizedPayload`, `OccurredUtc`, `BatchId`; `NormalizedPayload` enthält den serialisierten `ScmNormalizedEvent` inklusive `RawPayload` und ist daher nicht als Anzeigequelle im Ganze zulässig. | `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationEvent.cs:18-65`; `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs:125-155` |
| SQLite-Härtung | Tests und produktive Registrierung verwenden `SqliteHardeningConnectionInterceptor` (WAL/Busy-Timeout); neue Schreibzyklen müssen kurz und selten genug bleiben. | `OrchestrationSessionHarness.cs:53-58`; produktive Registrierung gesucht und vorhanden |
| Test-Harness | `FakeOrchestrationAgentBackend` kann Prompts verzögern/scripten und ACP-Updates emitieren; dadurch sind zeitnahe Persistenz und Recovery ohne echten CLI-Prozess testbar. | `src/Softwareschmiede.Tests/Infrastructure/Orchestration/FakeOrchestrationAgentBackend.cs:56-63,196-230` |

## Detaildokumente

- `inventory/transkript-persistenz.md`: technische Detailanalyse des Persistenzpfads und Designzwänge.
- `inventory/leser-compat-ereignisse.md`: Detailanalyse der Altaufbereitung und kuratierten Ereignisfelder.
- `inventory/querschnitt.md`: repoweite Verwendungsstellen der Transkriptfelder und Darstellung.

## Bewertung der Ausgangslücke

Die Ausgangsdiagnose des Projektplans ist zutreffend: Die durable Wahrheit ist fragmentiert und nicht korrelationsreich. Eine nur anzeigeseitige Nachkorrektur kann neue Daten zwar optisch glätten, aber nicht verlässlich Turn-/Tool-Zusammenhänge rekonstruieren. Deshalb ist Persistenzseitigkeit zwingend. Gleichzeitig bleibt eine leseseitige Kompatibilitätsschicht erforderlich, weil Bestandsdaten nicht migriert oder umgeschrieben werden dürfen.

## Risiken und Randbedingungen

1. **SQLite-Schreibdruck:** Tokenweise Updates dürfen nicht zu tokenweisen Schreibtransaktionen führen. Ein Pump muss gebündelt und in kurzen Intervallen fortgeschriebene Zeilen aktualisieren.
2. **Destruktives Drain:** Nach dem Drain liegt der Update-Strom nur im Host-Speicher, bis er persistiert ist. Diese bestehende inhärente Grenze wird durch schnelle, wiederholte Persistierung minimiert; eine absolute Absturzatomizität einzelner noch nicht persistierter Netzwerk-Notifications kann ohne tiefergehende ACP-Rohprotokoll-Persistenz nicht ehrlich versprochen werden. Der geforderte Nachweis bezieht sich daher auf durable persistierte Teile sowie die bestehenden Recovery-Garantien der Zustellverarbeitung.
3. **Datenminimierung:** Die NormalizedPayload enthält `RawPayload` als Teilobjektfeld. Nur eine Allowlist einzelner normalisierter Felder darf in die Anzeige gelangen; niemals die komplette serialisierte Payload.
4. **Mehr-session-fest:** `SessionId` bleibt erhalten und neue Korrelationsfelder sind nicht projekt- oder session-global eindeutig angenommen; die Datenstruktur verlangt keine 1:1-Beziehung Projekt↔Session.
5. **Auftragsfremde Befunde:** Turn-Stall #603 und klassische Kommentar-Ingestion #602 sind nicht Teil dieses Schritts. Der zeitnahe Persistenzpfad verbessert allenfalls die Sichtbarkeit langer Turns, behandelt aber keine Stall-Ursache.
