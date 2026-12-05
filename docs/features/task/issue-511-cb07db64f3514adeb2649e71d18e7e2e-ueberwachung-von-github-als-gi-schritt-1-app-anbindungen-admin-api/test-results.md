# Test-Ergebnisse

## Ergebnis

**Status:** Keine Fehler

## Fehlgeschlagene Tests

Keine.

## E2E-Abdeckung

| Szenario | Test / Testklasse | Ergebnis |
|----------|-------------------|----------|
| Admin-API lehnt fehlende, falsche, widerrufene und Query-Tokens ab und akzeptiert gültige Bearer-Relay-Tokens | `GitHubAppAdminApiTests.AdminApi_RequiresValidRelayToken` | Bestanden |
| CRUD, Mehrfachanbindungen mit gleicher App-ID, Status und keine Secret-Preisgabe/-ablage im Klartext | `GitHubAppAdminApiTests.AdminApi_CrudStatusAndSecretSeparation` | Bestanden |
| Anbindungen und geschützte Secrets überstehen einen Server-Neustart | `GitHubAppAdminApiTests.AdminApi_ConnectionsSurviveServerRestart` | Bestanden |
| RS256-App-JWT ist strukturell korrekt und kryptographisch verifizierbar | `GitHubAppAuthServiceTests.CreateAppJwt_ProducesVerifiableRs256GitHubJwt` | Bestanden |
| Installations-Token-Bezug authentifiziert mit App-JWT gegen ein abgesichertes HTTP-Gegenstück | `GitHubAppAuthServiceTests.CreateInstallationAccessToken_UsesAppJwtAgainstGitHubApi` | Bestanden |
| GitHub-Fehler beim Installations-Token-Bezug wird mit HTTP-Status als Authentifizierungsfehler gemeldet | `GitHubAppAuthServiceTests.CreateInstallationAccessToken_GitHubFailure_ThrowsWithStatus` | Bestanden |

## Reale End-to-End-Abnahme

| Szenario | Durchgeführt über | Ergebnis |
|----------|-------------------|----------|
| Happy Path: realen StatusServer starten, unauthentifizierte und authentifizierte Admin-API aufrufen, zwei Anbindungen mit gleicher App-ID anlegen, Status lesen, eine Anbindung aktualisieren, eine löschen und Dateien auf Klartext prüfen | `dotnet run` des StatusServers auf `http://127.0.0.1:52631`, echte HTTP-Aufrufe per `curl`, echte SQLite-/Secret-Dateien im temporären Dateisystem | Bestanden |
| Wiederaufnahme nach Neustart: Server beenden, mit derselben regulären DB und demselben SecretStorage erneut starten, verbliebene Anbindung und Vollständigkeitsstatus lesen | zweiter realer `dotnet run`-Prozess mit denselben Datenpfaden | Bestanden |

Protokoll der realen Abnahme (2026-12-05, Sandbox):

- `GET /api/admin/github-apps` ohne Token → HTTP 401
- `GET /api/admin/github-apps` mit falschem Bearer-Token → HTTP 401
- `POST` zweier Anbindungen mit gleicher `appId=812345` → jeweils HTTP 201, unterschiedliche GUIDs, `isComplete=true`
- `GET /status` → HTTP 200, `totalCount=2`, `completeCount=2`, `isComplete=true`
- Listen-/Statusantworten enthielten weder `privateKey`/`webhookSecret` noch deren Inhalte
- `PUT` der ersten Anbindung → HTTP 200, aktualisierte App-ID/Name, `isComplete=true`
- `DELETE` der zweiten Anbindung → HTTP 204; anschließender Einzelabruf → HTTP 404
- Binärinspektion von `statusserver.db`, `statusserver.db-wal`, `statusserver.db-shm`, `secrets.db` und `master.key` fand weder Webhook-Secrets noch den PEM-Marker `BEGIN PRIVATE KEY` im Klartext
- nach Prozessneustart: `GET /{id}/status` → `hasPrivateKey=true`, `hasWebhookSecret=true`, `isComplete=true`; Gesamtstatus `totalCount=1`, `completeCount=1`
- temporäre Testschlüssel/Token und das temporäre Datenverzeichnis wurden nach der Abnahme gelöscht

Hinweis: Für den GitHub-Installations-Token-Bezug wurde — wie im Akzeptanzkriterium ausdrücklich zulässig — ein abgesichertes HTTP-Gegenstück verwendet. Es waren keine echten GitHub-App-Credentials in der Sandbox vorhanden. Die formale produktive Abnahme durch den Anwender ist zusätzlich in `open-user-questions.md` vermerkt.

## Sichtprüfung der Abnahme-Screenshots

**Status:** Nicht erforderlich

Begründung: Der Schritt enthält keine UI-Änderungen und keine UI-Szenarien; es wurden keine Screenshots erzeugt.

## Zusammenfassung

- Gesamtlösung Build (`dotnet build Softwareschmiede.slnx --configuration Debug`): 0 Fehler, 0 Warnungen
- StatusServer-Test-Suite: Gesamt 199
- Bestanden: 199
- Fehlgeschlagen: 0
- Übersprungen: 0
- Davon neue Tests für diesen Schritt: 15
- Ausführung: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj --configuration Debug --collect:"XPlat Code Coverage" --logger "console;verbosity=normal"`
- Formatprüfung: `dotnet format Softwareschmiede.slnx --verify-no-changes` — bestanden ohne Ausgabe/Abweichung

## Testabdeckung

**Abdeckung:** 94,8 % Zeilenabdeckung gesamt im StatusServer-Testlauf (Cobertura), 77,77 % Branch-Abdeckung gesamt.

| Datei | Abdeckung |
|-------|-----------|
| `server/Softwareschmiede.StatusServer/GitHub/GitHubAppConnectionService.cs` | 68,62 % Zeilen auf Klassenebene; nicht ausgeführte Bereiche sind überwiegend best-effort-Kompensation bei Datenbankfehlern und Validierungsvarianten |
| `server/Softwareschmiede.StatusServer/GitHub/GitHubAppAuthService.cs` | 97,36 % Zeilen |
| `server/Softwareschmiede.StatusServer/Security/ProtectedSecretStorage.cs` | 85,45 % Zeilen |
| `server/Softwareschmiede.StatusServer/Endpoints/GitHubAppAdminEndpoints.cs` | 96,77 % Zeilen |
| `server/Softwareschmiede.StatusServer/Data/GitHubAppConnection.cs` | 100 % Zeilen |

## Fehlende Tests

Keine Datei des Schritts mit 0 % Zeilenabdeckung und keine neue Quelldatei ohne korrespondierende Testdatei gefunden. Quelle: Coverage-Daten.
