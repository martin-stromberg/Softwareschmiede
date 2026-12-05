# Abnahmeprüfung – Entwicklungsschritt 4

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

Keine Abweichungen gefunden.

## Hinweise

### Prüfnachweise

- Diff-Basis `task/issue-511-...-ueberwachung-von-github-als-gi...HEAD`: 19 Dateien, +2989/−1 Zeilen, ausschließlich StatusServer-Installationserkennung, Tests, Migration, Dokumentation. Kein Scope-Verstoß: keine SCM-Ereignis-Transformation (Schritt 5), keine Reconciliation-Implementierung (Schritt 8 — lediglich Wiederverwendbarkeit des Abgleichskerns vorbereitet, keine Reconciliation-Logik), keine Admin-UI.
- Build: `dotnet build Softwareschmiede.slnx` — erfolgreich, 0 Warnungen, 0 Fehler.
- Tests: `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` — **224/224 bestanden, 0 Fehler, 0 übersprungen** (synchron ausgeführt).

### Akzeptanzkriterien im Einzelnen

1. **Ermittlung der installierten Repositories je App** — erfüllt: `GitHubAppInstallationApiClient` listet Installationen (`GET /app/installations`, App-JWT) und Repositories je Installation (`GET /installation/repositories`, Installations-Token), beides vollständig paginiert.
2. **Persistente, pro Installation getrennte Zuordnung** — erfüllt: Tabellen `GitHubAppInstallations`/`GitHubAppInstallationRepositories` mit Unique-Indizes `(ConnectionId, InstallationId)` bzw. `(InstallationRowId, RepositoryId)` (Migration `20261205105730`); Neustart-Persistenz durch End-to-End-Test `MappingIsQueryableForDownstreamProcessingAndSurvivesRestart` mit zwei sequentiellen App-Instanzen auf derselben Datenbank nachgewiesen.
3. **Reaktive Webhook-Aktualisierung zeitnah** — erfüllt: `GitHubInstallationWebhookProcessor` wird in `GitHubWebhookEndpoints.cs:120-147` erst NACH durabler Entgegennahme und strikt best-effort aufgerufen; Verarbeitungsfehler werden geloggt und beeinflussen die 202-Quittierung nachweislich nicht (Test `MalformedInstallationWebhookStillAcceptedButWithoutEffect`). Aktionen `created`/`deleted` bzw. `added`/`removed` korrekt behandelt; `suspend`/`unsuspend`/`new_permissions_accepted` korrekterweise ohne Zuordnungswirkung.
4. **Periodischer Abgleich als Korrektiv** — erfüllt: `GitHubAppInstallationSyncBackgroundService` (erster Lauf nach 30 s, dann alle 6 h, konfigurierbar) über `GitHubAppInstallationSyncService` mit vollständigem Snapshot-Abgleich (`ReconcileAsync`: Ergänzen, Entfernen, Bestätigen). Test `SyncConnectionCorrectsStaleMappingViaApi` und `SyncApiFailureLeavesMappingUntouched` belegen Korrektur wie Fehlerkonservativismus.
5. **Überlappende Repositories getrennt** — erfüllt und durch `OverlappingRepositoriesStaySeparatePerInstallationAndApp` (installationen- und appübergreifend) nachgewiesen.
6. **Abrufbarkeit für nachgelagerte Schritte** — erfüllt: `GetInstallationsAsync`/`GetAllInstallationsAsync` sowie repositorybezogene `FindMappingsByRepositoryIdAsync`/`FindMappingsByFullNameAsync`.

### Weitere geprüfte Punkte

- **Authentifizierung:** Der Abgleich nutzt ausschließlich den vorhandenen `GitHubAppAuthService` (`CreateAppJwtAsync`/`CreateInstallationAccessTokenAsync`) — keine zweite Auth-Implementierung.
- **Token-Handling:** Installations-Token werden weder geloggt noch persistiert — sie existieren nur flüchtig im Authorization-Header des API-Clients; die neuen Tabellen enthalten keine Geheimnisse (nur Ids, Kontonamen, Repository-Namen, Zeitstempel). Fehlermeldungen des API-Clients enthalten Statuscodes, aber keine Tokens.
- **Testhermetik:** `StatusWebApplicationFactory` deaktiviert den Hintergrunddienst (`GitHubInstallationSync:Enabled=false`) — keine echten GitHub-Aufrufe in Tests.

### Einschätzung der konservativen Annahmen

- **Physisches Entfernen bei `installation/deleted` und im Snapshot-Abgleich** ist fachlich vertretbar: Die Zuordnung ist ein abbildender Cache des GitHub-Zustands, der jederzeit über die App-API rekonstruierbar ist; die rohen Zustellbelege bleiben dauerhaft in `GitHubWebhookDeliveries` erhalten, sodass kein Beweismittel verloren geht. Kein Datenverlust-Risiko.
- **All-or-nothing-Reconcile:** Schlägt das Repository-Listing auch nur einer Installation fehl, wird der gesamte Abgleich der Anbindung verworfen statt mit einem Teilsnapshot zu löschen — konservativ richtig (verhindert irrtümliches Entfernen), mit dem bewusst in Kauf genommenen Nebeneffekt, dass eine einzelne defekte/gesperrte Installation Korrekturen der übrigen bis zum nächsten erfolgreichen Lauf verzögert. Da der Abgleich nur Korrektiv ist, ist das vertretbar.
- **Duplikate werden nicht erneut verarbeitet** (Processor läuft nur bei Erstzustellung): korrekt, da die Erstzustellung bereits verarbeitet wurde; der theoretische Restfall „Erstverarbeitung fehlgeschlagen, GitHub liefert Duplikat erneut" wird durch den periodischen Abgleich abgedeckt — konsistent mit der dokumentierten zweigleisigen Architektur.
