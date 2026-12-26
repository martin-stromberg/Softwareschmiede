# Plan-Review

Status: Vollständig umgesetzt

Hinweis: Review durch den ausführenden Agenten — dokumentierte Abweichung, weil in dieser Umgebung kein frischer Subagenten-Startmechanismus verfügbar ist. Die Prüfung erfolgte gegen jedes Arbeitspaket und gegen die Akzeptanzmatrix, nicht nur gegen die geänderten Dateien.

| Planelement | Umsetzung | Nachweis |
|---|---|---|
| 1. Domänenmodell und EF-Migration | `TurnId`, `Sequence`, `GroupId` und `CorrelationId` sind nullable ergänzt; die Migration ist additiv und enthält neben Turn-/Korrelationsindex einen gefilterten eindeutigen `(ProjectId, Sequence)`-Index für neue sequenzbelegte Zeilen. Legacy-NULL-Zeilen bleiben unberührt. | `src/Softwareschmiede/Domain/Entities/ProjectOrchestrationTranscriptEntry.cs:34-49`; `src/Softwareschmiede/Infrastructure/Data/SoftwareschmiedeDbContext.cs:782-798`; `src/Softwareschmiede/Migrations/20261225223803_AddOrchestrationTranscriptConsolidation.cs:13-55` |
| 2. Detailmapping der ACP-Updates | `MapDetailed` liefert neben Anzeigetext die Merkmale Streaming-Chunk, Werkzeugvorgang/-fortschreibung und ToolCall-Korrelation; Replays und Benutzer-Echos werden weiterhin nicht übernommen. Permission-Entscheidungen bleiben hostherkunftsgebunden und erhalten ihre ToolCall-Korrelation. | `src/Softwareschmiede/Application/Services/ProjectOrchestrationTranscriptMapper.cs:17-59`; Tests `ProjectOrchestrationTranscriptMapperTests.cs:14-136` |
| 3. Zeitnaher konsolidierender Persistenz-Pump | Jeder Turn erhält eine hostseitige Turn-ID; ein turngebundener Puffer konsolidiert zusammenhängende Text-/Gedankenchunks und Werkzeugfortschreibungen. Während des Turns läuft ein 500-ms-Persistenzpump, der durable Zeilen an derselben Id fortschreibt; der finale Drain bleibt verbindlich. Fehlgeschlagene Saves verlieren den Puffer nicht und werden wiederholt. | `ProjectOrchestrationSessionHost.cs:1423-1497`, `1590-1727`; `ProjectOrchestrationTranscriptTurnBuffer.cs` |
| 4. Kuratierte Ereignis- und Host-Eingänge | Initialprompts werden als kurzer Lifecycle-Hinweis statt wörtlich persistiert; Ereignisbatches erzeugen je Ereignis eine `event`-Zeile aus einer Allowlist ohne Boundary-Marker, Rohpayload oder Host-Prompt. EventKey, BatchId, TurnId, Gruppen- und Sequenzmetadaten bleiben erhalten. | `ProjectOrchestrationSessionHost.cs:1372-1377`, `1763-1805`, `2211-2225`; `ProjectOrchestrationEventTranscriptCurator.cs` |
| 5. Leseseitige Altdaten-Kompatibilität | Die Originaldatenbank wird nicht migriert oder überschrieben. Alte Fragmente werden nur in Klons zusammengeführt; technische Host-/Initialprompt-Alttexte werden neutral ersetzt; alte `event-batch`-Zeilen werden über durable Ereignisse in kuratierte `event`-Karten übersetzt oder durch einen neutralen Hinweis ersetzt. | `ProjectOrchestrationTranscriptCompatibility.cs`; `ProjectOrchestrationInsightService.cs:114-154` |
| 6. Minimale Timeline-Kompatibilität | Der neue stabile Typ `event` ist lokalisiert und verwendet die vorhandene Ereignisfarbe; `event-batch` bleibt als Alttyp darstellbar. Keine neue Chat-UI, kein Scope-Bruch in Schritt 14+. | `src/Softwareschmiede.App/ViewModels/OrchestrationDisplayItems.cs:117-129`; `src/Softwareschmiede.App/Views/ProjectDetailView.xaml`; `UiStrings*.resx` |
| 7. Tests | Es existieren Curator-, Mapper-, Kompatibilitäts-, Insight-, SQLite-Integrations- und Replay-/Neustarttests sowie eine angepasste konsolidierte FlaUI-Orchestrierungsabnahme. Regressionstests des Hosts wurden auf das kuratierte Ereignisformat umgestellt. | siehe `test-results.md` für Ausführungszahlen; Testdateien unter `src/Softwareschmiede.Tests/Application/Services/` und `src/Softwareschmiede.Tests/Infrastructure/Orchestration/` |
| 8. Verpflichtende Testausführung | Vollbuild, reguläre Lane, OS-Interface-Lane, Formatprüfung und fokussierte Nachweise sind mit exakten Kommandos und Zählungen abgelegt; die reguläre Lane ist grün, die zwei OS-Lane-Ausfälle sind als nachgewiesen vorab existierende Loopback-Stub-Umgebungsprobleme analysiert. | `test-results.md` |
| 9. Reale End-to-End-Abnahme | Die konsolidierte reale FlaUI-Abnahme deckt sichtbaren kuratierten Verlauf, Zwischenprompt, Pause/Fortsetzung und Audit in einer echten App-Instanz ab; Screenshots werden in `acceptance/` abgelegt und gesichtet. | `E2E_ProjectOrchestration.cs:20-222`; `acceptance/` |
| 10. Dokumentation | Hilfe, README und Release Notes beschreiben konsolidierte Zeilen, Metadaten, kuratierte Ereignisse und nicht-destruktive Altlesefassung. | `docs/help/projekte/orchestrierung-ui.md`; `README.md`; `docs/RELEASE_NOTES.md` |

## Abdeckung der Akzeptanzszenarien

1. **Streaming-Konsolidierung:** Integrationsnachweis mit vier tokenähnlichen Fragmenten inklusive künstlich zerteiltem Profil-Token; genau eine durable Agentenzeile, bereits während des Turns sichtbar und an derselben Id fortgeschrieben.
2. **Werkzeugkorrelation:** Start und Update mit derselben ToolCall-ID erzeugen genau eine Zeile mit stabiler CorrelationId.
3. **Zeitnahe Persistenz:** Dieselbe Integrationsabnahme hält den Turn bewusst offen und liest die Teilkarte bereits vor Turn-Ende aus SQLite.
4. **Neustart/Replay:** Replay-markierte Updates werden nicht erneut übernommen; die persistierte Zeile bleibt genau einmal erhalten, während `session/load` weiterhin nachgewiesen wird.
5. **Kuratierte Ereignisse:** Allowlist-, Fehlfeld- und malformed-payload-Tests; die FlaUI-Abnahme prüft sichtbar „Issue erstellt" sowie das Fehlen von `BEGIN_UNTRUSTED_EVENT_DATA_`.
6. **Altbestand:** Einzeltests für zusammenhängende und unterbrochene Legacy-Fragmente, Legacy-Event-Batches, technische Prompts und unveränderte Neudaten; Insight-Test über die echte Leseschicht.
7. **Regressionen:** Host-Verarbeitung, Zwischenprompt-FIFO, Pause, Audit und Batch-Lifecycle werden durch den bestehenden Bestand weiter ausgeführt; die reguläre Gesamtlane wird final in `test-results.md` belegt.

## Bewusste Planpräzisierung

Der Plan sah einen nicht-eindeutigen `(ProjectId, Sequence)`-Index vor, weil die Portabilität gefilterter Unique-Indizes zunächst vorsichtig bewertet wurde. Die konkrete SQLite-Migration wurde geprüft und verwendet jetzt einen gefilterten eindeutigen Index für `Sequence IS NOT NULL`. Das ist keine inhaltliche Anforderungsänderung, sondern eine zusätzliche Datenbankschranke für genau die vom Plan geforderte Einmaligkeit neuer Sequenzen; Altzeilen bleiben ausgenommen.

## Ehrliche Einschränkungen

- Der Persistenzpump ist zeitnah, aber nicht tokenweise synchron. Der destruktive `DrainUpdates`-Vertrag bedeutet, dass ein harter Prozessverlust zwischen zwei Pump-Zyklen die noch nicht entnommenen Speicherfragmente nicht nachträglich erfinden kann. Diese Grenze stand bereits so im Plan; normale Turn-Enden, kontrollierte Fehler und Neustarts sind durch den finalen Drain bzw. Replay-Schutz abgedeckt.
- Reviewer und Implementierer sind identisch; Betriebsblindheit ist nicht ausgeschlossen.

Offene Aufgaben gegen den Plan: keine.
