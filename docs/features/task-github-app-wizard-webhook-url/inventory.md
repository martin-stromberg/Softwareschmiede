# Bestandsaufnahme

## Ausgangslage
- `src/Softwareschmiede.App/ViewModels/GitHubAppSetupWizardViewModel.cs`: Wizard besitzt Schritte 0/1; nach erfolgreichem `SaveConnectionAsync` werden Secrets verworfen und sofort `CloseRequested(true)` ausgelöst.
- `src/Softwareschmiede.App/Views/GitHubAppSetupWizardDialog.xaml`: zweistufige Oberfläche, unten Abbrechen/Zurück/Weiter/Speichern. Kein Ergebniszustand.
- `src/Softwareschmiede/Application/Services/GitHubAppAdminClient.cs`: POST und PUT deserialisieren `GitHubAppAdminConnectionSummary`; das Modell enthält zwingend `Id`. Ein GET-Fallback ist daher im normalen Vertrag nicht nötig.
- `src/Softwareschmiede/Application/Services/RemoteStatusUrlParser.cs`: zentrale Normalisierung der Server-URL inklusive Reverse-Proxy-Unterpfad; bereits für Admin- und Work-Order-API genutzt.
- `server/Softwareschmiede.StatusServer/Endpoints/GitHubAppAdminEndpoints.cs`: POST liefert `201 Created` mit Anbindung, PUT liefert `200 OK` mit Anbindung; beide enthalten die serverseitige GUID.
- `server/Softwareschmiede.StatusServer/Endpoints/GitHubWebhookEndpoints.cs`/`server/README.md`: öffentlicher Endpunkt ist `/api/github-apps/{anbindungs-id}/webhook`, bei PathBase/Reverse-Proxy mit Unterpfad.
- `server/Softwareschmiede.StatusServer/GitHub/GitHubWebhookEventTransformer.cs`: verarbeitet `issues`/`opened`, `issue_comment`/`created`, `pull_request`/`opened`.
- `GitHubInstallationWebhookProcessor.cs` und Sync-/Reconciliation-Clients nutzen `installation`/`installation_repositories`, `GET /app/installations`, `GET /installation/repositories`, Repository-, Issues-, Pulls- und Issue-Comment-Lesepfade.
- Unit-Tests existieren für Parser, Admin-Service und Wizard-ViewModel; E2E öffnet den Wizard bislang nur im Fehler-/Führungsfall ohne Server.
- Dokumentation: `docs/help/einstellungen/remote-uebersicht.md` beschreibt den Wizard knapp, aber keine GitHub-seitige Registrierung; `server/README.md` beschreibt technische Endpunkte; `README.md` und `docs/RELEASE_NOTES.md` enthalten Feature-Hinweise.

## Verifizierte GitHub-Rechte/Recherche
GitHub-Dokumentation (Web-Recherche, Dezember 2026-Repo-Kontext):
- `installation` und `installation_repositories` erhalten alle GitHub Apps automatisch; sie können nicht manuell abonniert werden.
- Auswählbare Events hängen von Berechtigungen ab. Für `issues` und `issue_comment` ist Repository-Berechtigung **Issues: Read-only** erforderlich; für `pull_request` **Pull requests: Read-only**.
- **Metadata: Read-only** ist implizit/obligatorisch und für Repository-Metadaten (`GET /repos/{owner}/{repo}`) erforderlich.
- Dieselben Read-only-Rechte decken die Reconciliation-GET-Endpunkte für Issues, Issue-Kommentare und Pull Requests ab; Schreibrechte sind nicht erforderlich.

## Konventionen
- UI-Texte deutsch, Sie-Form, laienverständlich.
- Kopierbare Werte können als readonly/selektierbares Textfeld dargestellt werden; zusätzliche Kopieren-Schaltfläche ist sinnvoll.
- FlaUI-E2E-Tests werden konsolidiert; vorhandener Wizard-Fehlerpfad liegt in `E2E_RemoteStatusSettings`.
