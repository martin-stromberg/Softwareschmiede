# Bestandsaufnahme

- `src/Softwareschmiede.App/Views/SettingsView.xaml`: bestehender Expander „Remote-Übersicht“ im Automatisierung-Tab; dort werden Server-URL, Instanzname und Relay-Token gepflegt.
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`: lädt/speichert die Remote-Status-Verbindung; Token liegt im `ICredentialStore`, nicht in AppSettings.
- `src/Softwareschmiede/Application/Services/RemoteStatusUrlParser.cs`: validiert/normalisiert die Status-Server-URL inklusive Reverse-Proxy-Unterpfad.
- `server/Softwareschmiede.StatusServer/Endpoints/GitHubAppAdminEndpoints.cs`: relay-token-authentifizierte JSON-Admin-API unter `/api/admin/github-apps` mit CRUD und aggregiertem `/status`; Geheimnisse werden nicht zurückgegeben.
- `server/Softwareschmiede.StatusServer/GitHub/GitHubAppConnectionService.cs`: speichert Metadaten in SQLite und Private Key/Webhook Secret verschlüsselt im `ProtectedSecretStorage`; validiert Name, App-ID und PEM-Private-Key.
- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubAppAdminApiTests.cs`: vorhandene HTTP- und Persistenznachweise der Admin-API aus Schritt 1.
- `src/Softwareschmiede.Tests/App/ViewModels/SettingsViewModelTests_RemoteStatus.cs` und `src/Softwareschmiede.Tests/E2E/E2E_RemoteStatusSettings.cs`: etablierte Testmuster für Einstellungs-VM und konsolidierten FlaUI-E2E-Test.

Details: `inventory/01-wpf-settings.md`, `inventory/02-admin-api.md`, `inventory/03-testlandschaft.md`.
