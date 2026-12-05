# Umsetzungsplan — Schritt 4: Installationserkennung und Speicherung der Repository-Zuordnung

Anforderung (unverändert): `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/project-plan.md`, Abschnitt „### Schritt 4". Eingaben: `requirement.md`, `inventory/` desselben Verzeichnisses.

## Akzeptanzkriterien (verbindlich, aus dem Projektplan)

- Für jede konfigurierte GitHub App kann die Statuswebanwendung ermitteln, auf welchen Repositories sie installiert ist.
- Die Installation↔Repository-Zuordnung ist persistent gespeichert und pro App-Installation getrennt abrufbar.
- Eingehende `installation`/`installation_repositories`-Webhooks aktualisieren die Zuordnung zeitnah.
- Ein periodischer Abgleich über die GitHub-App-API korrigiert verpasste oder veraltete Zuordnungen.
- Überlappende Repositories mehrerer Installationen (derselben oder verschiedener Apps) führen zu getrennten, eindeutigen Zuordnungen — keine Vermischung.
- Die gespeicherte Zuordnung ist für nachgelagerte Verarbeitungsschritte abrufbar.

## Architektur

Zweigleisiger Aktualisierungsweg (vom Anwender bestätigt):

1. **Reaktiver Primärweg:** `installation`/`installation_repositories`-Webhooks werden nach der durable Entgegennahme (Schritt 3) best-effort ausgewertet; Fehler beeinflussen die 202-Antwort nicht, der Rohbeleg bleibt.
2. **Periodischer Abgleich (Korrektiv):** Hintergrunddienst listet über die GitHub-App-API alle Installationen je Anbindung (`GET /app/installations` mit App-JWT) und deren Repositories (`GET /installation/repositories` mit Installations-Token, Schritt 1) und gleicht den Bestand vollständig ab. Der Abgleichskern (`GitHubAppInstallationSyncService`) ist bewusst als eigenständiger, scope-fähiger Dienst gebaut, damit Schritt 8 (Reconciliation) ihn wiederverwenden kann.

## Datenmodell (StatusServer, EF Core + Migration)

- `GitHubAppInstallation`: Id (Guid), ConnectionId (FK, Cascade), InstallationId (long, GitHub), AccountLogin, AccountType, CreatedUtc, UpdatedUtc. Unique-Index (ConnectionId, InstallationId).
- `GitHubAppInstallationRepository`: Id (Guid), InstallationRowId (FK, Cascade), RepositoryId (long, GitHub), FullName (`owner/repo`), CreatedUtc. Unique-Index (InstallationRowId, RepositoryId), Index auf RepositoryId und FullName für die spätere Ereignis-Zuordnung (Schritt 5).

Keine Vermischung: Die Zuordnung hängt ausschließlich an der Installations-Zeile, die wiederum eindeutig an (ConnectionId, InstallationId) hängt — überlappende Repositories unterschiedlicher Installationen/Apps sind damit getrennte Datensätze.

## Komponenten

- `GitHubAppInstallationStore` (scoped): Upsert/Entfernen von Installationen, Hinzufügen/Entfernen von Repositories, vollständiger Bestandsabgleich (`ReconcileAsync`), Abfragen für nachgelagerte Schritte (`GetInstallationsAsync`, `FindMappingsByRepositoryIdAsync`, `FindMappingsByFullNameAsync`).
- `GitHubInstallationWebhookProcessor` (scoped): Defensive Auswertung der Payloads von `installation` (created/deleted) und `installation_repositories` (added/removed); unbekannte/unvollständige Payloads werden ignoriert (kein Wurf), das Korrektiv gleicht aus.
- `GitHubAppInstallationApiClient` (transient, typed HttpClient): Listet Installationen (paginiert) und Repositories je Installation (paginiert) über die GitHub-API.
- `GitHubAppInstallationSyncService` (scoped): Orchestriert den API-Abgleich je Anbindung/insgesamt; wiederverwendbar für Schritt 8.
- `GitHubAppInstallationSyncBackgroundService` (BackgroundService): seltener periodischer Lauf, konfigurierbar über `GitHubInstallationSync` (`Enabled` default true, `IntervalMinutes` default 360, `InitialDelaySeconds` default 30); Fehler werden protokolliert und reißen den Host nicht. In Tests standardmäßig deaktiviert.
- Webhook-Endpunkt: Nach erfolgreicher, nicht-duplizierter Entgegennahme best-effort-Verarbeitung der beiden Installations-Ereignistypen.

## Tests

- Store-Tests (In-Memory-SQLite): Upsert/Entfernen, Reconcile (hinzugekommen/entfallen/verschwundene Installation), Überlappung mehrerer Installationen/Apps, Abfragen.
- Webhook-Processor-Tests: created/deleted/added/removed, defekte Payloads, unbekannte Aktionen.
- API-Client-Tests mit gefälschtem HttpMessageHandler: Paginierung, Token-Bezug, Fehlerfälle.
- Sync-Service-Test: End-to-end über gefälschten HTTP-Handler + In-Memory-DB (Korrektiv veralteter Bestände).
- Endpunkt-Integrationstest: signierter `installation`-Webhook aktualisiert die Zuordnung zeitnah (über HTTP).

## Offene Punkte

Keine.

## Scope-Klärung / Scope-Ausschlüsse

- `installation`-Aktionen `suspend`/`unsuspend`/`new_permissions_accepted` ändern die Zuordnung nicht (die Repositories bleiben installiert); sie werden nur protokolliert. — Status: bestätigt (konservative Annahme, fachlich unveränderte Zuordnung).
- Bei `installation`/`deleted` wird die Installations-Zeile samt Zuordnung physisch entfernt; der Rohbeleg der Zustellung bleibt zu Diagnosezwecken dauerhaft erhalten. — Status: bestätigt (konservative Annahme).
- Kein Abgleichs-Trigger bei Serverstart zusätzlich zum ersten Timer-Lauf — der Hintergrunddienst läuft einmal nach kurzer Initialverzögerung und danach periodisch. — Status: bestätigt.
- Sichtbare Admin-UI für die Zuordnung ist nicht Teil dieses Schritts (reine Server-/Persistenzfunktion; Abrufbarkeit wird über Service-API und Tests nachgewiesen). — Status: bestätigt.
