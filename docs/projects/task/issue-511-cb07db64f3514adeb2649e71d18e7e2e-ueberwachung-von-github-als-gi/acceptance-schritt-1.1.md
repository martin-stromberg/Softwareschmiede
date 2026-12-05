# Abnahmeprüfung – Entwicklungsschritt 1

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

## Hinweise

Prüfung gegen `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/project-plan.md`, Schritt 1, Zeilen 33–51, und gegen den Diff `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi...HEAD`.

- CRUD und Persistenz sind implementiert: `server/Softwareschmiede.StatusServer/Endpoints/GitHubAppAdminEndpoints.cs` bildet `GET`/`POST`/`PUT`/`DELETE` unter `/api/admin/github-apps` ab (Zeilen 31–104); `server/Softwareschmiede.StatusServer/GitHub/GitHubAppConnectionService.cs` persistiert Metadaten in EF/SQLite und Geheimnisse getrennt im SecretStorage (Zeilen 74–182). Die EF-Migration `server/Softwareschmiede.StatusServer/Migrations/20261205075817_GitHubAppConnections.cs` legt nur nicht geheime Metadaten an (Zeilen 14–32).
- Die Admin-API ist maschinell über das vorhandene Relay-Token-Verfahren abgesichert. `ExtractToken` akzeptiert ausschließlich `Authorization: Bearer`, bewusst keinen Query-Token (`Endpoints/GitHubAppAdminEndpoints.cs`, Zeilen 18–29 und 107–117); `RelayTokenValidator` prüft Hash und Widerruf (`Security/RelayTokenValidator.cs`, Zeilen 25–37).
- Private Key und Webhook Secret sind nicht Teil der regulären Entität (`Data/GitHubAppConnection.cs`, Zeilen 3–23). `ProtectedSecretStorage` verschlüsselt Werte mit AES-256-GCM in einer separaten `secrets.db` (Nonce, Ciphertext, Tag; `Security/ProtectedSecretStorage.cs`, Zeilen 10–21, 45–83 und 185–194); Verzeichnis und Master-Schlüsseldatei werden besitzerexklusiv abgesichert (Zeilen 231–362). Die Schutzform ist in `server/README.md`, Zeilen 144–164, dokumentiert.
- Kein Endpunkt gibt Geheimnisse zurück: API-Antworten verwenden `GitHubAppConnectionSummary` ohne Secret-Felder (`GitHub/GitHubAppConnectionService.cs`, Zeilen 359–376). Interne Secret-Lesemethoden sind für Authentifizierung/Signaturprüfung vorgesehen, aber nicht als HTTP-Endpunkt gemappt (Zeilen 200–230).
- Der Status-Endpunkt meldet Einzel- und Gesamtvollständigkeit ohne Secret-Inhalte. `hasPrivateKey`/`hasWebhookSecret` werden nur bei integritätsgesichert entschlüsselbaren Einträgen gesetzt (`GitHub/GitHubAppConnectionService.cs`, Zeilen 184–198 und 237–260; `Endpoints/GitHubAppAdminEndpoints.cs`, Zeilen 36–63).
- App-JWT und Installations-Token-Bezug sind implementiert: RS256-JWT mit `iat`/`exp`/`iss` in `GitHub/GitHubAppAuthService.cs`, Zeilen 101–135; `POST app/installations/{installationId}/access_tokens` mit Bearer-JWT in Zeilen 62–99. Die vorhandene PAT-Statusaggregation bleibt separat (`Program.cs`, Zeilen 30–40 versus 85–91).
- Mehrere Anbindungen sind über serverseitige GUIDs eindeutig unterscheidbar; die App-ID ist bewusst nicht eindeutig (`Data/GitHubAppConnection.cs`, Zeilen 8–16; `GitHub/GitHubAppConnectionService.cs`, Zeilen 8–12). Dadurch können auch mehrere Installationen derselben App als getrennte Anbindungen verwaltet werden; eine Repository- oder Installations-zusätzliche Mehrdeutigkeit entsteht in diesem Schritt nicht, weil keine solchen Zuordnungen modelliert sind.
- Keine Server-Admin-UI und keine GitHub-App-Objektverwaltung wurden gebaut: Der Diff enthält keine Änderungen unter `server/Softwareschmiede.StatusServer/Pages` oder `server/Softwareschmiede.StatusServer/wwwroot` und keine Änderungen unter `src/`; gefundene GitHub-Aufrufe beschränken sich auf den Installations-Token-Bezug. Es wurden keine Schritt-2/3/4/5-Funktionen wie Wizard, Webhook-Empfang, Installationsmapping oder Arbeitsauftragspuffer implementiert.

Test- und Nachweisprüfung:

- Die dokumentierten Testnachweise in `docs/features/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-1-app-anbindungen-admin-api/test-results.md` decken alle Akzeptanzkriterien ab, einschließlich Query-Token-Ablehnung, CRUD, Mehrfachanbindungen mit gleicher App-ID, Klartextfreiheit, Neustartpersistenz, JWT-Verifizierung und Installations-Token-Bezug gegen ein abgesichertes Gegenstück (Zeilen 13–42).
- Die zugehörigen Testimplementierungen wurden stichprobenartig/inhaltlich geprüft: `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubAppAdminApiTests.cs` prüft Auth, CRUD, Status, Secret-Nichtrückgabe, Klartextfreiheit in regulärer DB und Secret-DB sowie Neustartpersistenz; `GitHubAppAuthServiceTests.cs` prüft JWT-Struktur/Signatur und Token-Bezug; `ProtectedSecretStorageTests.cs` prüft Verschlüsselung, Schlüsseldatei-Rechte und falsche Master-Schlüssel.
- Unabhängig erneut ausgeführt in dieser Abnahme: `dotnet build Softwareschmiede.slnx --configuration Debug` — erfolgreich, 0 Warnungen, 0 Fehler.
- Unabhängig erneut synchron ausgeführt: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj --configuration Debug --logger "console;verbosity=normal"` — erfolgreich, 199 von 199 Tests bestanden, 0 fehlgeschlagen.
