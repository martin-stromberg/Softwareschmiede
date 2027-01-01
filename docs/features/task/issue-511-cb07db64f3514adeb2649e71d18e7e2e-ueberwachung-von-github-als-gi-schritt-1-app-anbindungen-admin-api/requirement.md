# Anforderung – Schritt 1: Serverseitige Verwaltung der GitHub-App-Anbindungen

Quelle: `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/project-plan.md`, Abschnitt „Schritt 1“, inklusive der dort dokumentierten Nutzerentscheidungen. Diese Datei wurde bei der Fortsetzung der unterbrochenen Arbeit nachträglich rekonstruiert.

## Fachliche Zusammenfassung

Der StatusServer verwaltet mehrere extern in GitHub registrierte GitHub-App-Anbindungen zentral über eine schlanke, relay-token-authentifizierte JSON-Admin-API. Verwaltet werden ausschließlich Name, numerische App-ID, PEM-kodierter RSA-Private-Key und Webhook Secret — nicht die App-Objekte bei GitHub. Private Key und Webhook Secret werden verschlüsselt in einem geschützten SecretStorage außerhalb der regulären Datenbank abgelegt und niemals über die API zurückgegeben. Serverintern erzeugt der StatusServer App-JWTs und bezieht Installations-Zugriffstoken.

## Fachlicher Scope

- **Verarbeitungseinheit:** Eine serverseitig verwaltete GitHub-App-Anbindung, eindeutig über eine serververgebene GUID. Mehrere Anbindungen dürfen dieselbe GitHub-App-ID besitzen und bleiben unterscheidbar.
- **Auslösende Ereignisse:** Maschinelle API-Aufrufe für CRUD/Status sowie serverinterner Bedarf an App-JWT oder Installations-Zugriffstoken.
- **Erwartete Wirkung:** Anbindungsdaten sind persistent; Geheimnisse liegen im Ruhezustand verschlüsselt, nicht im Klartext in normaler DB/Backups; der Status-Endpunkt meldet Vollständigkeit ohne Secret-Inhalte; GitHub-App-Authentifizierung ist möglich.
- **Umgang mit fehlenden Objekten:** Neue Anbindungen werden per `POST` erzeugt; SecretStorage-Verzeichnis/Datenbank und lokale Schlüsseldatei werden bei Bedarf erzeugt; ungültige/widerrufene Tokens werden verworfen; unbekannte IDs ergeben 404; ungültige Eingaben werden vor Persistenz mit 400 abgelehnt. Installations-IDs werden dem Token-Bezug als externe positive GitHub-IDs übergeben.
- **Scope-Ausschlüsse:**
  - Keine Server-Admin-UI (bestätigter Nicht-Ziel-Nutzerentscheid).
  - Kein Anlegen/Verändern von GitHub-App-Objekten bei GitHub.
  - Kein WPF-Wizard (Schritt 2), kein Webhook-Endpunkt (Schritt 3), keine Installation↔Repository-Zuordnung (Schritt 4), keine SCM-Arbeitsaufträge (spätere Schritte).

## Betroffene Klassen und Komponenten

- `server/Softwareschmiede.StatusServer/Data/GitHubAppConnection.cs`
- `server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs` und Migration `20261205075817_GitHubAppConnections`
- `server/Softwareschmiede.StatusServer/Security/ProtectedSecretStorage.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubAppConnectionService.cs`
- `server/Softwareschmiede.StatusServer/GitHub/GitHubAppAuthService.cs`
- `server/Softwareschmiede.StatusServer/Endpoints/GitHubAppAdminEndpoints.cs`
- `server/Softwareschmiede.StatusServer/Program.cs`
- Tests unter `server/Softwareschmiede.StatusServer.Tests/GitHub/` und `Security/`
- Dokumentation unter `docs/help/status-webseite/`, `server/README.md`, `README.md`, `docs/RELEASE_NOTES.md`

## Implementierungsansatz

- Wiederverwendung von `RelayTokenValidator` und den SHA-256-gehashten Relay-Tokens.
- Bearer-Token für die JSON-Admin-API; Query-Tokens werden bewusst nicht akzeptiert.
- Nicht geheime Metadaten in `GitHubAppConnections`; Private Key/Webhook Secret AES-256-GCM-verschlüsselt in separater `secrets.db`.
- Optionaler Master-Schlüssel aus `SecretStorage:MasterKey`, sonst besitzerexklusiv geschützte lokale `master.key`.
- Vollständige PUT-Updates ersetzen beide Geheimnisse; kein API-Auslesen zum Vorbefüllen.
- Integritätsbewusster Status: Ein Secret gilt nur dann als vorhanden, wenn es mit dem aktuellen Schlüssel authentisch entschlüsselbar ist.
- RS256-JWT-Erzeugung mit .NET-Kryptographie; Installations-Token-Bezug per `POST /app/installations/{installationId}/access_tokens`.

## Konfiguration

- `Data:SecretsDirectory` — optional, Standard `<Verzeichnis der StatusServer-Datenbank>/secrets`
- `SecretStorage:MasterKey` — optionaler Base64-kodierter 32-Byte-AES-256-Schlüssel

## Akzeptanzkriterien

1. Anbindungen können über die Admin-API angelegt, aktualisiert und entfernt werden; die Ablage ist persistent.
2. Die Admin-API nutzt das Relay-Token-Verfahren; unauthentifizierte Zugriffe werden abgelehnt.
3. Private Key und Webhook Secret liegen geschützt im SecretStorage, nicht im Klartext in normaler DB/Backups und werden über keinen Endpunkt ausgelesen.
4. Der Status-Endpunkt meldet Vollständigkeit ohne Geheimnispreisgabe.
5. Der Server kann ein gültiges App-JWT erzeugen und damit gegen die GitHub-API authentifizieren (Test mit abgesichertem Gegenstück genügt).
6. Der Server kann für eine Installation ein Installations-Zugriffstoken beziehen.
7. Mehrere Anbindungen — auch mehrere Installationen derselben App mit überlappenden Repositories — sind gleichzeitig verwaltbar und eindeutig unterscheidbar.
8. Es werden keine Server-UI gebaut und keine GitHub-App-Objekte bei GitHub angelegt oder verändert.

## Offene Fragen

Keine technischen offenen Fragen. Nutzervorbehaltene Bestätigungen der konservativen Scope-/Abnahme-Annahmen stehen in `open-user-questions.md`.
