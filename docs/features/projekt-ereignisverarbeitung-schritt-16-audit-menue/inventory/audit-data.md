# Audit-Datenquelle und Anzeigemapping

## `ProjectOrchestrationInsightService`

Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationInsightService.cs`

- `ListAuditAsync(Guid projectId, string? filterText = null, string? outcome = null, int maxCount = 300, CancellationToken ct = default)` liefert chronologisch älteste zuerst.
- Die Abfrage liest `ProjectOrchestrationAuditEntries` mit `AsNoTracking` und projektbezogener Einschränkung.
- Der Filter durchsucht Repository-Korrelation, rohen Werkzeugnamen, inverse Treffer der deutschen Werkzeuganzeige, rohes Ergebnis, inverse Treffer der deutschen Ergebnisanzeige, Fehlercode, Batch-Guid und Korrelations-ID.
- Redigierte Parameter werden bewusst nicht als zusätzliche Geheimnisquelle durchsucht.
- Das Ergebnis ist auf standardmäßig 300 Einträge begrenzt.

Diese Datenquelle bleibt für Schritt 16 unverändert.

## `ProjectOrchestrationAuditDisplayNames`

Datei: `src/Softwareschmiede/Application/Services/ProjectOrchestrationAuditDisplayNames.cs`

- zentrale deutsche Anzeigenamen für technische Werkzeug-Rohwerte, u. a. `list_project_events`, `start_issue_task`, `send_prompt`, `comment_add`, `orchestration_session`, `ingestion_sender_policy`, `ingestion_project_disabled`
- zentrale deutsche Anzeigenamen für Ergebniswerte, u. a. `Success`, `Error`, `rejected` und Session-Lebenszykluswerte
- inverse Filterabbildung, damit sichtbar übersetzte Begriffe gefunden werden
- unbekannte Werte werden ehrlich unverändert angezeigt

## `OrchestrationAuditDisplayItem`

Datei: `src/Softwareschmiede.App/ViewModels/OrchestrationDisplayItems.cs`, Zeilen 55–114.

Anzeigeattribute:

| Eigenschaft | Zweck |
|---|---|
| `TimeLabel` | lokale kompakte Uhrzeit |
| `ToolLabel` | übersetzter Werkzeugname |
| `OutcomeLabel` | übersetztes Ergebnis |
| `ErrorLabel` | optionaler Fehlercode |
| `RepositoryAddress` | kanonische Repository-Korrelation |
| `TechnicalLabel` | gekürzte Batch-/Korrelationskennung |
| `IsSuccess`/`IsFailure` | Farbsteuerung |

`FromDomain` verändert keine Fachdaten und ist direkt für eine Dialogfläche wiederverwendbar.

## `DisplayListSync`

Datei: `src/Softwareschmiede.App/ViewModels/OrchestrationDisplayItems.cs`, Zeilen 116–170.

Positionsweise Synchronisation vermeidet pauschale Listenresets und erhält Scrollposition/Selektion. Sie ist intern im selben Namespace und kann vom neuen Dialog-ViewModel genutzt werden.

## Fachliche Audit-Erzeugung (unverändert)

- `OrchestrationMcpToolService` schreibt für jeden Werkzeugaufruf einen Audit-Eintrag mit Werkzeugname, Ergebnis, Fehlercode, Batch, Session und redigierten Parametern.
- `SmartOrchestrationIngestionService.RejectDeterministicAsync` schreibt Absenderprüfungs-/Deaktivierungs-Ablehnungen mit `Outcome = "rejected"`, Toolname `ingestion_sender_policy` bzw. `ingestion_project_disabled` und geheimnisfreien Ereignisbezügen.
- `ProjectOrchestrationSessionHost` schreibt Session-Lebenszyklus-Ereignisse in dieselbe Audit-Tabelle.
- Schritt-12-Permission-Autoresponses werden dagegen als kuratierte hostgenerierte Transkriptupdates (`host_permission_decision`) nachgewiesen; daran wird in diesem Schritt nichts geändert.
