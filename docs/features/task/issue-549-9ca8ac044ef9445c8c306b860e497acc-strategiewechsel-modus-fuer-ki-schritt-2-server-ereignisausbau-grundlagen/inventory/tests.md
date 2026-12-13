# Testinfrastruktur und Baseline

Die Zahlen sind in `inventory.md` konsolidiert. Relevante Testorte:

- Transformer/Endpoint: `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubWebhookEventTransformerTests.cs`, `GitHubWebhookWorkOrderEndpointTests.cs`.
- Pull-API: `server/Softwareschmiede.StatusServer.Tests/ScmWorkOrderPullEndpointTests_*.cs`.
- App-Pullclient/Ingestion: `src/Softwareschmiede.Tests/Application/Services/ScmWorkOrderPullClientTests.cs`, `ScmWorkOrderEventIngestionServiceTests.cs`.
- E2E Remote-Einstellungen: `src/Softwareschmiede.Tests/E2E/E2E_RemoteStatusSettings.cs` und `E2E/Views/SettingsView.cs`.
