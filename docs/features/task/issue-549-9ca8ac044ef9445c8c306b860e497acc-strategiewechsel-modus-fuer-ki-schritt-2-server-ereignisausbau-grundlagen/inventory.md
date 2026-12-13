# Bestandsaufnahme – Schritt 2

## Ausgangsstand

- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs` unterstützt nur `issues.opened`, `issue_comment.created`, `pull_request.opened` (Switch Zeilen 59–65); Transformation nutzt ausschließlich Payload + Installation↔Repository-Mapping.
- `GitHubWebhookIngestionService` nimmt signierte Deliveries durable an, dedupliziert über `DeliveryId` und erzeugt bei unterstützten Ereignissen `ScmWorkOrder`. `GitHubWebhookDelivery` besitzt `RawPayload` + `PayloadSha256`, aber keine Größenbegrenzung/Trunkierungsflag.
- Pull-Transport: `server/.../Endpoints/ScmWorkOrderEndpoints.cs` unter `/api/scm/work-orders/v1`; `ScmWorkOrderPullProtocolVersion.Current = 1` in `src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs`. `ScmWorkOrderDto` transportiert eine `ScmEventObservation`.
- Generisches Modell: `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs`; `ScmReferenceKind` nur `Issue`/`PullRequest`, `ScmContentKind` nur textbezogene Arten. `ScmEventObservation` liefert `ContentKey`/`EventKey` pull-kompatibel.
- App: `ScmWorkOrderPullClient` ruft `pending?maxCount=` ab; `ScmWorkOrderEventIngestionService` ordnet Aufträge lokalen Repositories zu und übergibt Beobachtungen an den klassischen Ereigniskern. Unbekannte Referenzarten müssen ohne Providerzugriff/Fehler als nicht zuständig freigegeben werden.
- Einstellungen: Abschnitt „Remote-Übersicht“ in `src/Softwareschmiede.App/Views/SettingsView.xaml` ab ca. Zeile 773; GitHub-App-Status bereits über `GitHubAppSetupStatus`/`IsGitHubAppSetupIncomplete`; ViewModel lädt den Status über `IGitHubAppAdminService.GetStatusAsync` in `SettingsViewModel.RefreshGitHubAppSetupStatusAsync` (ca. Zeile 817). Natürlicher Ort der Migrationsdiagnose.
- Serveradministration: `GitHubAppAdminEndpoints`, `GitHubAppConnectionService`, `GitHubAppInstallationApiClient` liefern bisher Einrichtung/Installationen, aber keine Berechtigungs-/Webhook-Migrationsdiagnose.
- Hilfe vorhanden: `docs/help/einstellungen/github-app-einrichten.md`, `docs/help/plugins/github-ereignisse/*`.
- FlaUI-Infrastruktur: `src/Softwareschmiede.Tests/E2E/E2E_RemoteStatusSettings.cs` deckt bereits Remote-Übersicht und Beobachtungsmodus in einer konsolidierten Methode ab; Screenshots über `CaptureEvidence` bei gesetztem `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR`.

## Baseline vor Änderungen

- Solution-Build: erfolgreich, 0 Fehler (nur bereits vorhandene NU1902/NU1903-Warnungen).
- `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`: 3235 erfolgreich, 3 übersprungen, 0 Fehler.
- `dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj`: 256 erfolgreich, 0 Fehler.
- `dotnet test src/Softwareschmiede.IntegrationTests/Softwareschmiede.IntegrationTests.csproj`: 464 erfolgreich, 0 Fehler.

## Zentrale Risiken/Entscheidungen

- Pull-Protokollversion 1 muss für Altclients kompatibel bleiben. Die Erweiterung erfolgt additiv im Ereignismodell (`eventContractVersion` im normalisierten Ereignis) und über eine deklarative Client-Fähigkeit `eventContractVersion=2` am Pending-Abruf; Altclients ohne Fähigkeit erhalten weiterhin nur die drei bisherigen Kombinationen. Damit bleibt das HTTP-Protokoll v1 kompatibel, während der Ereignisdatenvertrag versioniert ist.
- `serverseitige Sequenz` ist explizit Schritt 3. Schritt 2 legt lediglich das additive, nullable Vertragsfeld an; es bleibt bis Schritt 3 unbelegt.
- Die verbindliche Absenderprüfung gehört nach Projektplan zu Schritt 6; Schritt 2 transportiert die Senderdaten nur vollständig.
