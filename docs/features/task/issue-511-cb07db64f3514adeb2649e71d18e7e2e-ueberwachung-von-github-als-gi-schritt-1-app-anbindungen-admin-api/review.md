# Plan-Review

## Ergebnis

**Status:** Vollständig umgesetzt

## Umgesetzte Planelemente

- [x] `GitHubAppConnection` (Datenmodell) — angelegt in `server/Softwareschmiede.StatusServer/Data/GitHubAppConnection.cs`
- [x] `GitHubAppConnections` in `StatusServerDbContext` — DbSet und Mapping vorhanden
- [x] Migration `20261205075817_GitHubAppConnections` — vorhanden und im ModelSnapshot konsistent
- [x] `ProtectedSecretStorage` — AES-256-GCM-verschlüsselte separate SQLite-Ablage, Master-Schlüssel-Handling und Dateirechte vorhanden
- [x] `GitHubAppConnectionService` — CRUD, Status, serverinterner Secret-Zugriff und Validierung vorhanden
- [x] `GitHubAppAuthService` — App-JWT und Installations-Zugriffstoken-Bezug vorhanden
- [x] `GitHubAppAdminEndpoints` — alle geplanten CRUD-/Status-Endpunkte vorhanden
- [x] Relay-Token-Schutz der Admin-API — Endpoint-Filter auf der gesamten Route-Gruppe vorhanden; Query-Token wird nicht akzeptiert
- [x] Nicht-eindeutige `AppId` mit serverseitiger GUID — in Modell und Tests vorhanden
- [x] Keine Secret-Rückgabe in API-DTOs — Response-Records enthalten nur Flags und Metadaten
- [x] Integritätsbewusster Vollständigkeitsstatus — `CanDecryptSecretAsync` wird für `hasPrivateKey`/`hasWebhookSecret` verwendet
- [x] Testfabrik-Erweiterung `SecretsDirectoryOverride` — vorhanden
- [x] Automatisierte Tests für AuthZ, CRUD, Status, Persistenz, SecretStorage und GitHub-Auth — vorhanden und bestanden
- [x] Reale HTTP-End-to-End-Abnahme mit gestartetem Server und Dateisystemprüfung — durchgeführt und bestanden
- [x] Hilfedokumentation, Server-README, Root-README und Release Notes — aktualisiert

## Offene Aufgaben

Keine.

## Hinweise

- Die fachlich echte Installation↔Repository-Zuordnung ist bewusst nicht Teil dieses Plans; sie ist Schritt 4 des Projektplans.
- Die Multiple-Installationen-Anforderung wird in Schritt 1 auf Verwaltungsebene durch nicht-eindeutige App-IDs und unterscheidbare serverseitige Anbindungs-GUIDs abgedeckt. Diese konservative Interpretation ist zur Nutzerbestätigung in `open-user-questions.md` vermerkt, stellt aber nach dem Wortlaut der Eingabedaten (keine Installations-ID als Eingabe) keine Implementierungslücke dar.
