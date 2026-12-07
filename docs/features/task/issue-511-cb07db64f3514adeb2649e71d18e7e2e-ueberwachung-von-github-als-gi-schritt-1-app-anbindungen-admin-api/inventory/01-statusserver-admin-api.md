# Detail-Bestandsaufnahme – StatusServer Admin-API, SecretStorage und Authentifizierung

## Persistenz

- `StatusServerDbContext` erbt von `IdentityDbContext<ApplicationUser, IdentityRole, string>` und enthielt bereits `RelayTokens` und `ServerSettings`.
- Die neue Tabelle `GitHubAppConnections` enthält bewusst nur `Id`, `Name`, `AppId`, `CreatedUtc`, `UpdatedUtc`; keine Geheimnisfelder.
- `AppId` ist indiziert, aber nicht eindeutig. Dadurch sind mehrere Anbindungen derselben GitHub-App-ID zulässig; die serverseitige GUID ist die führende Unterscheidung.
- Migration `20261205075817_GitHubAppConnections` ist konsistent zum ModelSnapshot.

## Security

- `RelayTokenValidator.IsValidAsync` akzeptiert nur bekannte, nicht widerrufene Token-Hashes.
- Die neue Admin-API verwendet denselben Validator über einen Endpoint-Filter auf der gesamten Gruppe `/api/admin/github-apps`.
- Bearer-Token im `Authorization`-Header werden akzeptiert; `access_token` als Query-Parameter wird für diese JSON-API bewusst abgelehnt.
- `ProtectedSecretStorage` nutzt AES-256-GCM mit 32-Byte-Master-Schlüssel, 12-Byte-Nonce und 16-Byte-Authentication-Tag. Gespeichert werden Nonce, Ciphertext und Tag in einer separaten SQLite-Datenbank.
- Das SecretStorage-Verzeichnis wird beim Start auf das aktuelle Serverkonto eingeschränkt (Windows-ACL bzw. Unix-`0700`); `master.key` erhält besitzerexklusive Dateirechte (Unix-`0600`).
- `CanDecryptSecretAsync` erlaubt integritätsbewusste Statusprüfung ohne Preisgabe des Klartexts.

## HTTP-Endpunkte

- `GET /api/admin/github-apps`
- `POST /api/admin/github-apps`
- `GET /api/admin/github-apps/{id}`
- `PUT /api/admin/github-apps/{id}`
- `DELETE /api/admin/github-apps/{id}`
- `GET /api/admin/github-apps/status`
- `GET /api/admin/github-apps/{id}/status`

Antworten enthalten `id`, `name`, `appId`, Zeitstempel und boolesche Vollständigkeitsflags, aber keine `privateKey`- oder `webhookSecret`-Felder.

## GitHub-Authentifizierung

- `GitHubAppAuthService.CreateAppJwt` erzeugt ein RS256-signiertes JWT mit `iat` 60 Sekunden in der Vergangenheit, `exp` 9 Minuten in der Zukunft und `iss` als App-ID.
- `CreateInstallationAccessTokenAsync` sendet `POST app/installations/{installationId}/access_tokens` gegen `https://api.github.com/` mit diesem JWT und parst `token` sowie `expires_at`.
- Installations-Zugriffstoken werden nicht persistiert.

## Tests

- `StatusWebApplicationFactory` wurde um `SecretsDirectoryOverride` erweitert.
- Neue Testhelpers: `BinaryTestHelpers`, `TestRsaKey`.
- API-Tests: unauthentifizierte/falsche/widerrufene Tokens, Query-Token-Ablehnung, CRUD, Mehrfachanbindungen gleicher App-ID, Status, Secret-Nichtpreisgabe, Secret-Trennung, Neustartpersistenz.
- Service-Tests: Validierung, Duplikat-App-IDs, Update/Delete, serverinterne Secret-Zusammenführung.
- SecretStorage-Tests: Roundtrip, Klartextfreiheit, falscher Master-Schlüssel, Neustart, Dateirechte.
- Auth-Tests: JWT-Struktur/Signatur, Installations-Token-Bezug und GitHub-Fehlerfall gegen ein abgesichertes HTTP-Gegenstück.
