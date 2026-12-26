# Querschnittsliste: Verwendungen der Orchestrierungs-Transkriptdaten

Repoweite relevante Verwendungsstellen (Suchmuster `ProjectOrchestrationTranscriptEntry`, `ProjectOrchestrationTranscriptEntries`, `ListTranscriptAsync`, `event-batch`):

| Fundstelle | Verwendung | Auswirkung des Schritts |
|------------|------------|--------------------------|
| `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationTranscriptEntry.cs` | Entity | Schemaerweiterung |
| `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs` | EF-Konfiguration | Felder/Indizes ergänzen |
| `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs` | einziger produktiver Schreiber neuer Orchestrierungs-Transkripte | zentraler Implementierungsort |
| `src/Softwareschmiede/Application/Services/ProjectOrchestrationTranscriptMapper.cs` | Update-Kuratierung | um Detailmapping/Korrelation erweitern |
| `src/Softwareschmiede/Application/Services/ProjectOrchestrationInsightService.cs` | einziger produktiver Lesepfad für Projektansicht | Kompatibilitätsaufbereitung zentral hier |
| `src/Softwareschmiede.App/ViewModels/OrchestrationDisplayItems.cs` | Timeline-Mapping | `event`-Typ ergänzen; keine UI-Neukonzeption |
| `src/Softwareschmiede.App/Views/ProjectDetailView.xaml` | DataTrigger/Farben für EntryTypes | minimaler `event`-Trigger, falls erforderlich |
| `src/Softwareschmiede.App/Localization/UiStrings*.resx` | Typname | lokalisierter `TranscriptKindEvent` |
| `src/Softwareschmiede.Tests/Application/Services/ProjectOrchestrationTranscriptMapperTests.cs` | Mappertests | erweitern |
| `src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSessionHostTests.cs` | Host/Recovery/Batching | neue Persistenztests, Regressionsschutz |
| `src/Softwareschmiede.Tests/App/ViewModels/*Orchestration*` | Anzeigetests | ggf. Kompatibilitätstests der Darstellung |
| `src/Softwareschmiede/Application/Services/OrchestrationRetentionService.cs` | Retention über Transkripte prüfen | sicherstellen, dass neue Felder die Löschlogik nicht brechen |
| `src/Softwareschmiede.Tests/Infrastructure/Orchestration/Real*OrchestrationChainTests.cs` | OS-/ACP-nahe Tests | Pflicht-Lane OS-Interface beachten |

## Negative Suchbefunde

- Es existiert kein zweiter produktiver Schreiber von `ProjectOrchestrationTranscriptEntries` außerhalb `ProjectOrchestrationSessionHost` (Suchmuster `ProjectOrchestrationTranscriptEntries.Add` in `src/Softwareschmiede`, Stand dieser Bestandsaufnahme).
- Es existiert kein zweiter produktiver Lesepfad der Transkripttabelle für die Projektansicht außer `ProjectOrchestrationInsightService.ListTranscriptAsync` (Suchmuster `ListTranscriptAsync`/`ProjectOrchestrationTranscriptEntries` in `src/Softwareschmiede.App` und `src/Softwareschmiede`).

Diese Aussagen werden im Code-Review anhand des Endstands erneut geprüft.
