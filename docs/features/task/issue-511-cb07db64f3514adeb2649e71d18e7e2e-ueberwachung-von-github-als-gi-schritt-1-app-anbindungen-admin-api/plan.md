# Umsetzungsplan – Schritt 1: GitHub-App-Anbindungen, Admin-API, SecretStorage und App-Authentifizierung

Erstellt am: 2026-12-05. Da die Arbeit unterbrochen wurde, nachdem die Implementierung bereits weitgehend im Working Tree lag, enthält dieser Plan den verbindlichen Soll-Entwurf und zugleich den verifizierten Umsetzungsstand.

## Zielbild

Der StatusServer verwaltet mehrere GitHub-App-Anbindungen über eine maschinell authentifizierte JSON-Admin-API. Metadaten und Geheimnisse sind getrennt persistiert; Geheimnisse liegen verschlüsselt in einem eigenen SecretStorage und werden nicht wieder ausgegeben. Der Server kann serverintern App-JWTs erzeugen und Installations-Zugriffstoken beziehen.

## Scope-Klärung

### Scope-Ausschlüsse

| Ausschluss | Status | Begründung |
|------------|--------|------------|
| Keine Server-Admin-UI für GitHub-App-Anbindungen | bestätigt durch verbindlichen Projektplan/Nutzerentscheid | Der Wizard folgt später in der WPF-App; eine allgemeine Server-UI ist Nicht-Ziel. |
| Kein Anlegen/Verändern von GitHub-App-Objekten bei GitHub | bestätigt durch verbindlichen Projektplan | „Verwaltung“ bedeutet nur lokale Ablage der Anbindungsdaten. |
| Kein Wizard, Webhook, Installationsmapping oder Arbeitsauftragspuffer in diesem Schritt | bestätigt durch Projektstruktur in Entwicklungsschritte | Diese Funktionen sind eigene spätere Schritte 2–5. |

Zusätzliche konservative Umsetzungsannahme: Schritt 1 modelliert keine Installation-ID als eigenes Eingabefeld, weil die verbindlich geforderten Eingabedaten nur Name, App-ID, Private Key und Webhook Secret sind. Mehrfache Installationen werden auf dieser Ebene durch getrennte serverseitige Anbindungs-GUIDs unterscheidbar gehalten; die echte Installation↔Repository-Zuordnung folgt in Schritt 4. Diese Annahme ist in `open-user-questions.md` zur Bestätigung vorgelegt.

## Architekturentscheidungen

1. **Admin-API statt Server-UI** unter `/api/admin/github-apps`.
2. **Relay-Token-Verfahren wiederverwenden**; gültige, nicht widerrufene Relay-Tokens berechtigen als Bearer-Token. Query-Tokens werden bewusst nicht akzeptiert.
3. **Getrennte Persistenz:** reguläre EF-Tabelle nur für Metadaten; Private Key/Webhook Secret in separatem `ProtectedSecretStorage`.
4. **AES-256-GCM:** Master-Schlüssel optional aus `SecretStorage:MasterKey`, sonst lokale `master.key` mit besitzerexklusiven Rechten.
5. **Vollständiges PUT:** Ein Update ersetzt alle vier Anbindungsdaten einschließlich beider Geheimnisse.
6. **Integritätsbewusster Status:** `hasPrivateKey`/`hasWebhookSecret` nur true bei vorhandenem und authentisch entschlüsselbarem Eintrag.
7. **Keine eindeutige App-ID:** dieselbe GitHub-App-ID darf mehrfach vorkommen; die serverseitige GUID unterscheidet Anbindungen.
8. **GitHub-Auth serverintern:** RS256-JWTs und Installations-Zugriffstoken ohne Token-Persistenz.

## Umsetzungsstand nach Arbeitsschritten

| Aufgabe | Stand | Nachweis |
|---------|-------|----------|
| Metadaten-Entität und EF-Mapping anlegen | [x] umgesetzt | `Data/GitHubAppConnection.cs`, `StatusServerDbContext.cs` |
| EF-Migration erstellen | [x] umgesetzt | `Migrations/20261205075817_GitHubAppConnections*` |
| Geschützten SecretStorage implementieren | [x] umgesetzt | `Security/ProtectedSecretStorage.cs` |
| Verwaltungsservice implementieren | [x] umgesetzt | `GitHub/GitHubAppConnectionService.cs` |
| App-JWT-/Installations-Token-Service implementieren | [x] umgesetzt | `GitHub/GitHubAppAuthService.cs` |
| Relay-token-geschützte Admin-API registrieren | [x] umgesetzt | `Endpoints/GitHubAppAdminEndpoints.cs`, `Program.cs` |
| Testfactory für isolierten SecretStorage erweitern | [x] umgesetzt | `StatusWebApplicationFactory.cs` |
| Unit-, Service- und HTTP-API-Tests ergänzen | [x] umgesetzt | 15 neue Tests unter `server/Softwareschmiede.StatusServer.Tests/` |
| Klartextfreiheit nachweisen | [x] umgesetzt | API-/SecretStorage-Tests plus reale Dateiinspektion |
| Persistenz über Server-Neustart nachweisen | [x] umgesetzt | automatisierter Test und realer Neustarttest |
| Betriebsdoku, Hilfedoku, README und Release Notes aktualisieren | [x] umgesetzt | `server/README.md`, `docs/help/status-webseite/*`, `README.md`, `docs/RELEASE_NOTES.md` |

## API-Entwurf

- `GET /api/admin/github-apps` — Liste ohne Geheimnisse
- `POST /api/admin/github-apps` — Anlage mit `name`, `appId`, `privateKey`, `webhookSecret`
- `GET /api/admin/github-apps/{id}` — einzelne Anbindung ohne Geheimnisse
- `PUT /api/admin/github-apps/{id}` — vollständiger Ersatz inklusive beider Geheimnisse
- `DELETE /api/admin/github-apps/{id}` — Entfernung von Metadaten und Secrets
- `GET /api/admin/github-apps/status` — aggregierter und individueller Vollständigkeitsstatus
- `GET /api/admin/github-apps/{id}/status` — individueller Status

## Testplan und Abdeckung

### Automatisierte Tests

- AuthZ: fehlende, falsche, widerrufene und Query-Tokens werden abgelehnt; Bearer-Relay-Token wird akzeptiert.
- CRUD, Mehrfachanbindungen mit gleicher App-ID, Status und Persistenz über Neustart.
- API-Responses enthalten keine Geheimnisse; reguläre DB und Secret-DB enthalten die übergebenen Klartexte nicht.
- Ungültiger PEM-Private-Key wird mit 400 verworfen.
- SecretStorage-Roundtrip, Schlüsselwiederverwendung nach Neustart, falscher Master-Schlüssel und ACL-/Unix-Rechte.
- JWT ist RS256-signiert, enthält korrekte Claims und ist verifizierbar.
- Installations-Token-Bezug nutzt das JWT gegen ein abgesichertes HTTP-Gegenstück und behandelt GitHub-Fehler mit Status.

### E2E-Tests

| Szenario | Art | Status |
|----------|-----|--------|
| Vollständiger Admin-API-Auth-Flow | automatisierter HTTP-Test `AdminApi_RequiresValidRelayToken` | Pflicht, bestanden |
| CRUD + Status + mehrere gleiche App-IDs + keine Geheimnispreisgabe | automatisierter HTTP-Test `AdminApi_CrudStatusAndSecretSeparation` | Pflicht, bestanden |
| Persistenz über Server-Neustart | automatisierter HTTP-Test `AdminApi_ConnectionsSurviveServerRestart` | Pflicht, bestanden |
| Realer gestarteter StatusServer mit echten HTTP-Aufrufen, Dateisystempersistenz und Neustart | manuell orchestrierte reale End-to-End-Abnahme in dieser Sandbox | Pflicht, bestanden |

## Nicht-Ziele in diesem Schritt

- Keine Server-UI
- Kein WPF-Wizard
- Kein Webhook-Empfang oder HMAC-Validierung von GitHub-Webhooks
- Keine Installation↔Repository-Persistenz
- Keine SCM-Arbeitsaufträge
- Keine Verwaltung von GitHub-App-Objekten bei GitHub

## Offene Punkte

Keine technischen offenen Punkte. Nutzervorbehaltene Bestätigungen siehe `open-user-questions.md`.
