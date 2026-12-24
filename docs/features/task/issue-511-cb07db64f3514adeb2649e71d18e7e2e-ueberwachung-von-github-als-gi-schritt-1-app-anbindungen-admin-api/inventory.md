# Bestandsaufnahme – Schritt 1 GitHub-App-Anbindungen

Erstellt am: 2026-12-05, nachträglich bei der Fortsetzung der unterbrochenen Arbeit. Die projektweite Bestandsaufnahme liegt unter `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/inventory.md`; dieses Dokument vertieft nur den Schritt-1-Ausschnitt.

## Ausgangslage vor der Implementierung

- Der StatusServer besaß bereits ASP.NET-Core-Identity, SQLite-EF-Core-Persistenz mit Migrationen und datenbankgestützte Relay-Tokens.
- Relay-Tokens wurden als SHA-256-Hash gespeichert und über `RelayTokenValidator` geprüft; der SignalR-Relay nutzte dieses Verfahren bereits.
- Es gab kein Modell für GitHub-App-Anbindungen, keine Admin-JSON-API, keinen SecretStorage und keine GitHub-App-JWT-/Installations-Token-Authentifizierung.
- Die bestehende `GitHubStatusService`-Anbindung nutzte optional ein PAT nur für read-only Statusaggregation und blieb unverändert.
- Die Server-Testinfrastruktur bot `WebApplicationFactory`-basierte HTTP-Tests mit isolierten SQLite-Dateien und Relay-Token-Seeder.

## Detaildokumente

- [01 – StatusServer: Persistenz, Security, Admin-API und Tests](inventory/01-statusserver-admin-api.md)

## Vorgefundener Ist-Zustand der unterbrochenen Arbeit

Der vorgefundene uncommitted Stand enthielt bereits die wesentliche Implementierung:

- EF-Entität `GitHubAppConnection` und Migration `20261205075817_GitHubAppConnections`
- `ProtectedSecretStorage` mit AES-256-GCM, separater `secrets.db` und geschützter `master.key`
- `GitHubAppConnectionService` für CRUD, Status und serverinterne Secret-Nutzung
- `GitHubAppAuthService` für App-JWT und Installations-Zugriffstoken
- `GitHubAppAdminEndpoints` unter `/api/admin/github-apps` mit Bearer-Relay-Token-Filter
- 15 neue gezielte Tests in vier neuen Testdateien plus Testhelpers
- Dokumentationsänderungen unter `docs/help/status-webseite/` und in `server/README.md`

Die Fortsetzung ergänzte Root-`README.md` und `docs/RELEASE_NOTES.md` sowie den realen HTTP-End-to-End-Lauf gegen einen tatsächlich gestarteten StatusServer-Prozess.

## Relevante Konventionen

- `DateTimeOffset` wird im StatusServer-DbContext als Unix-Millisekunden (`long`) persistiert.
- Klartext-Relay-Tokens werden nicht persistiert; nur Hashes liegen in der regulären Datenbank.
- Testfabriken verwenden isolierte temporäre Datenbankpfade und deaktivieren das Update-Subsystem.
- XML-Dokumentation ist wegen `WarningsAsErrors=CS1591` erforderlich.

## Verifikation des vorgefundenen Stands

- Vollständiger Build der Gesamtlösung: erfolgreich (0 Fehler, 0 Warnungen).
- Komplette StatusServer-Test-Suite: 199/199 erfolgreich, davon 15 neue Tests für diesen Schritt.
- `dotnet format Softwareschmiede.slnx --verify-no-changes`: erfolgreich ohne Abweichung.
