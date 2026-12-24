# Anforderung – Schritt 3: Serverseitiger Ereignisausbau II

Quelle: `docs/projects/task/issue-549-9ca8ac044ef9445c8c306b860e497acc-strategiewechsel-modus-fuer-ki/project-plan.md`, Abschnitt „Schritt 3“.

## Verbindliche Ergebnisse

1. **Reconciliation-Design:** Das API-Korrektiv erkennt neben Erstellungsereignissen auch Zustandsübergänge von Issues, Pull Requests, Kommentaren, Dependabot-Alerts und Workflow-Runs. Spät fehlgeschlagene Workflow-Runs, spät geschlossene Security-Alerts sowie assigned/closed/reopened werden webhook-äquivalent durch denselben Transformer abgebildet und gegen den Webhook-Weg dedupliziert. Scanfenster, Pagination, Rate-Limits und Checkpoints werden je Ressourcenart dokumentiert.
2. **Monotone serverseitige Sequenz:** Jede Work-Order erhält eine persistente, strikt monotone und eindeutige serverseitige Sequenz je logischem Ereignisstrom. Sie ist unabhängig von `CreatedUtc`, getrennt vom Dedup-Schlüssel, wird im Pull-Vertrag und im normalisierten Ereignis ausgeliefert und dient ausschließlich als Transport-/Moduswechsel-Marke — nicht als app-lokale MCP-Zustellsequenz.
3. **Consumer-/Token-Trennung:** Pull-Vertrag und Relay-Token-Verwaltung unterscheiden `Classic` und `SmartOrchestration`. Instanzen deklarieren ihre Consumer-Art; Token sind serverseitig einer Consumer-Art zugeordnet. Klassische und smarte Instanzen erhalten disjunkte Auftragsmengen und können fremde Aufträge weder sehen noch freigeben/endmelden. Fehlende Deklaration bedeutet aus Mischstandsgründen klassisch; dadurch ist der smarte Strom fail-closed. Explizit unbekannte/veraltete Deklarationen werden abgelehnt. Alte Apps ohne Deklaration erhalten weiterhin den klassischen Strom.

## Akzeptanzszenarien

- Für jede Ressourcenart erzeugt die Reconciliation Zustandsübergänge im Scanfenster als Mindestdatenvertrag-konforme, webhook-äquivalente Aufträge; Webhook-/API-Duplikate erzeugen keine zweite Work-Order. Pagination und Rate-Limit-Verhalten sind testbelegt.
- Mehrere Aufträge desselben logischen Stroms erhalten strikt aufsteigende, eindeutige Sequenzen; ein neuer Server-Datenbankkontext (Server-Neustart-Analogon) setzt die Sequenz korrekt fort.
- Zwei Instanzen mit klassischem und smartem Token sehen disjunkte Aufträge; Cross-Claims/Releases/Completions werden abgelehnt; fehlende Deklaration erhält nur klassisch, unbekannte Deklaration wird abgelehnt.
- Der klassische Modus und alle Bestandstests bleiben funktional unverändert.

## Scope-Klärung

Keine Scope-Ausschlüsse. Keine Desktop-UI-Änderung geplant; die serverseitige HTML-Tokenverwaltung wird minimal um die Consumer-Art erweitert.
