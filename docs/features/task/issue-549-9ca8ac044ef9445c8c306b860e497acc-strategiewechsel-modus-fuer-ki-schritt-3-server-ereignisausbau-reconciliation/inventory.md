# Bestandsaufnahme – Schritt 3

## Ausgangslage

Schritt 2 hat bereits geliefert:

- erweiterte Webhook-Transformation aller dreizehn logischen Ereignistypen in `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs`,
- generisches Ereignismodell v2 einschließlich optionalem `ServerSequence`-Feld in `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs` (wird bislang mit `null` erzeugt),
- durable Webhook-Eingänge und Work-Orders in `GitHubWebhookIngestionService` bzw. `ScmWorkOrderStore`,
- eine reine Erstellungsereignis-Reconciliation in `GitHubReconciliationApiClient`/`GitHubWorkOrderReconciliationService` für `issues.opened`, `pull_request.opened` und `issue_comment.created`,
- Pull-Endpunkte ohne Consumer-Begriff in `Endpoints/ScmWorkOrderEndpoints.cs`,
- Relay-Tokens ohne Consumer-Zuordnung (`Data/RelayToken.cs`, Admin-HTML-Verwaltung).

## Festgestellte Lücken

1. `GitHubReconciliationApiClient.ListCreatedActivityAsync` filtert Erstellungszeitpunkte. Zustandsübergänge älterer Objekte werden nicht erzeugt; Review-Kommentare/Reviews, Dependabot-Alerts und Workflow-Runs fehlen vollständig.
2. Derzeit gibt es genau einen Repository-Checkpoint. Fehler einer Ressourcenart blockieren den Gesamtscan; API-Kandidaten enthalten keine Ressourcenart.
3. `ScmWorkOrder` besitzt keine serverseitige Sequenz und keinen Ereignisstrom. Sortierung erfolgt nach `CreatedUtc` und ist damit keine verlässliche Fortschrittsmarke.
4. Work-Orders haben keine Consumer-Art. Tokens sind reine Relay-Berechtigungen. `/pending` liefert jedem gültigen Token dieselbe Menge; Claim/Release/Completion sind nicht nach Consumer-Art getrennt.
5. Die App deklariert beim Pull bislang nur die Ereignisvertragsversion, keine Consumer-Art.

## Detaildokumente

- `inventory/reconciliation-api-design.md`: Ressourcenarten, Scanfenster, Pagination, Rate-Limits, Checkpoints und webhook-äquivalente Rekonstruktion.
- `inventory/consumer-sequence-design.md`: Consumer-/Tokenmodell, Mischstand, Streamdefinition und Sequenzvergabe.

## Querschnittsliste

Betroffene repoweite Verwendungen: geteilte Pull-Verträge (`src/Softwareschmiede.StatusContracts`), App-Pull-Client/-Service (`src/Softwareschmiede/Application/Services/ScmWorkOrderPull*`), StatusServer-Store/-Endpunkte/-Tokenverwaltung/-Admin-HTML, StatusServer-Tests, Integrationstests unter `src/Softwareschmiede.IntegrationTests` sowie Dokumentation zu GitHub-App/StatusServer.
