# 4. SCM-Integration allgemein – Ist-Stand

## Plugin-Architektur

- Vertragsassembly: `src/Softwareschmiede.Plugin.Contracts/` — Interfaces unter
  `Domain/Interfaces/` (`IPlugin`, `IGitPlugin`, `IAiPlugin`, `IScmEventSource`,
  `IScmNotificationSource`, `IScmEventResponder`, `IScmAssignmentSource`,
  `IScmAlertProvider`, `IIssueCreateProvider`, `ICredentialStore` u. a.),
  Basisklassen `Domain/Abstractions/GitPluginBase.cs` und `CliAiPluginBase.cs`.
- Plugins liegen als eigene Projekte unter `plugins/` und werden vom Host geladen;
  Auflistung/Verwaltung über `IPluginManager` (Implementierung in
  `src/Softwareschmiede/Infrastructure/Plugins/`), Auswahl über
  `src/Softwareschmiede/Application/Services/PluginSelectionService.cs` /
  `PluginActivationService.cs`. SCM-Plugins werden im Monitoring über
  `GetSourceCodeManagementPlugins()` geholt und auf die optionalen Fähigkeiten
  (`IScmEventSource` etc.) geprüft — neue Anbieter implementieren nur die Verträge.
- SCM-Plugins heute: `Softwareschmiede.Plugin.GitHub` und
  `Softwareschmiede.Plugin.BitBucket` (beide implementieren denselben generischen
  Ereignisweg — Beleg für die Provider-Neutralität).
- Plugin-Einstellungen: deklarativ über `GetSettingGroups()` /
  `PluginSettingGroup`/`PluginSettingField` (`Domain/Options` bzw. `Domain/ValueObjects`),
  persistiert in der DB-Tabelle `PluginConfigurations`.

## GitHub-API-Anbindung

- **Kein Octokit** — weder als Paketreferenz noch im Code. Gesucht im gesamten Repo:
  keine Treffer außerhalb von `obj/`.
- Eigener Transport: `plugins/Softwareschmiede.Plugin.GitHub/GitHubHttpApiClient.cs`
  (135 Zeilen) implementiert `IGitHubEventApiClient`
  (`plugins/Softwareschmiede.Plugin.GitHub/IGitHubEventApiClient.cs`):
  credentialfreie Request/Response-Records (`Host`, `Method`, `Endpoint`, `JsonBody`;
  Antwort mit Statuscode, Body, Headern für Pagination/Backoff).
  - REST: `https://api.github.com/{endpoint}` bzw. GHES `https://{host}/api/v3/…`
  - GraphQL: `https://api.github.com/graphql` bzw. `https://{host}/api/graphql`
  - Header: `X-GitHub-Api-Version: 2022-11-28`, `Accept: application/vnd.github+json`,
    Bearer-Token **pro Anfrage** frisch aus dem Credential-Store.
  - `ValidateHost` (ca. Z. 110–135): strenger DNS-Hostcheck ohne UserInfo/Port/Pfad —
    „Token-Grenze", damit Bearer-Tokens nie an fremde Origins gehen.
  - Attachment-Upload zu `uploads.github.com` (10-MiB-Limit).
- Das Plugin (`GitHubPlugin.cs`, 1996 Zeilen, partial mit `GitHubPlugin.Events.cs`/
  `GitHubPlugin.EventResponses.cs`) implementiert zusätzlich zur Ereignisquelle:
  Issues lesen/anlegen, PRs lesen/erstellen/mergen/ready stellen, Workflow-Runs,
  Clone/Push/Pull, Alerts, Repository-Enumeration, Branch-Checkout u. v. m.

## Token-/Credential-Verwaltung

- `ICredentialStore`-Vertrag (`src/Softwareschmiede.Plugin.Contracts/Domain/Interfaces/
  ICredentialStore.cs`): `GetCredential`/`SetCredential`/`DeleteCredential` mit
  Target-String.
- Produktivimplementierung: `src/Softwareschmiede/Infrastructure/Services/
  WindowsCredentialStore.cs` — **Windows Credential Manager** per P/Invoke
  (`CredReadW`/`CredWriteW`/`CredDeleteW`, generic credentials). Kein plattform-
  übergreifender oder verschlüsselter Datei-Store im Repo sichtbar.
- Bekannte Targets: GitHub-PATs des Plugins, das Relay-Token
  (`AppSettingService.RemoteStatusRelayTokenCredentialTarget` =
  `"Softwareschmiede:RemoteStatus:RelayToken"`, Z. 160).
- Das Plugin kennt zwei Konten dimensioniert über `ScmAccountMode`:
  Benutzerkonto und separates (Bot-)Konto, dafür zwei `IGitHubEventApiClient`-Instanzen
  (`GitHubPlugin.Events.cs` Z. 14–15).

## App- vs. PAT-Authentifizierung

- **Ausschließlich PAT** (Bearer-Token) — auf beiden Seiten (App-Plugin und
  StatusServer-`GitHubStatusService`).
- Keinerlei GitHub-App-Mechanik im Repo: keine JWT-Erzeugung (kein RSA/PEM-Handling,
  keine `System.IdentityModel.Tokens.Jwt`-Referenz), keine Installations-Tokens,
  keine App-Endpoints (`/app/installations` o. ä.). Standalone-Recherche bestätigt:
  Der Begriff „Installation" kommt nur im Kontext von Software-Updates vor.
