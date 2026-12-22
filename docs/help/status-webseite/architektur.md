← [Zurück zur Übersicht](index.md)

# Status-Webseite — Architektur

## Beteiligte Komponenten

| Komponente | Typ | Rolle |
|------------|-----|-------|
| `Program` | Composition Root | DI-Registrierung (EF Core, Identity, Cookie-Auth, Antiforgery, Forwarded Headers) und Middleware-Pipeline |
| `StatusServerDbContext` | EF-Core-Kontext (`IdentityDbContext`) | Persistenz von Benutzern/Rollen (Identity-Schema), `RelayTokens`, `ServerSettings`, nicht geheimen `GitHubAppConnections`-Metadaten, durable `GitHubWebhookDeliveries`, Installation↔Repository-Zuordnungen und SCM-neutrale `ScmWorkOrders` samt consumergetrennten `ScmWorkOrderEventStreams` in `data/statusserver.db` |
| `StatusServerDatabaseInitializer` | interner Initializer | Migrationen + Rollen-Seeding beim Start |
| `AuthEndpoints` / `AdminEndpoints` / `GitHubAppAdminEndpoints` / `GitHubWebhookEndpoints` / `ScmWorkOrderEndpoints` | Minimal-API-Endpunkte | Registrierung, Login/Logout, Profil; HTML-Admin-Verwaltung Benutzer/Tokens/Einstellungen; JSON-Admin-API für GitHub-App-Anbindungen; öffentlicher HMAC-validierter Webhook-Eingang; versionierte HTTP-Pull-Abholung, Lease-Steuerung und Statusrückmeldung von SCM-Arbeitsaufträgen |
| `EndpointSecurityExtensions` | interne Helfer | `RequireAntiforgery`-Filter (CSRF aller POST-Routen), `BuildUserContextAsync` |
| `StatusServerCookieEvents` | `CookieAuthenticationEvents` | Sitzungsdauer beim Ausstellen/Erneuern, Deaktivierungs-Prüfung und Rollen-Claim-Abgleich je Request, Setup-aware Umleitung |
| `UserAdminService` | Scoped-Service (Transaction Script) | Benutzeroperationen inkl. Letzter-Admin-Schutz und `SetupCompleted`-Guard |
| `RelayTokenService` / `RelayTokenValidator` | Scoped-Services | Token-Erzeugung (Hash-only), Widerruf; Prüfung eingehender `/relay`-Verbindungen, der GitHub-App-Admin-API und der SCM-Arbeitsauftrags-Pull-API |
| `RelayTokenPlaintextStore` | Singleton | Single-Use-Puffer für die Einmal-Anzeige des Token-Klartexts (2 min TTL) |
| `ServerSettingsService` | Scoped-Service | `SessionDurationMinutes` und die Update-Einstellungen (`UpdateChannel`, `UpdateAutomationMode`, `UpdateInstallTime`) aus `ServerSettings` |
| `ProtectedSecretStorage` | Singleton | AES-256-GCM-verschlüsselte Ablage geheimer Werte in separater `secrets.db` außerhalb der regulären Datenbank; Master-Schlüssel produktiv zwingend aus `SecretStorage:MasterKey` (fail-fast beim Start, wenn nicht konfiguriert), zugriffsgeschützte `master.key` nur im Entwicklungsmodus |
| `GitHubAppConnectionService` | Scoped-Service | CRUD und Vollständigkeitsstatus der GitHub-App-Anbindungen; trennt Metadaten (SQLite) und Geheimnisse (SecretStorage), serverinterne Secret-Bereitstellung |
| `GitHubAppAuthService` | Typed HttpClient-Service | Erzeugt RS256-App-JWTs und bezieht GitHub-Installations-Zugriffstoken über `POST /app/installations/{id}/access_tokens` |
| `GitHubWebhookSignatureValidator` | interner Security-Helfer | HMAC-SHA256 über den rohen Webhook-Body und zeitkonstanter Digest-Vergleich über `SecretComparer` |
| `GitHubWebhookIngestionService` | Scoped-Service | Orchestriert Transformation sowie durable, über `X-GitHub-Delivery` deduplizierte Entgegennahme validierter Webhooks; Rohbeleg (256-KiB-Grenze, Original-Hash, Trunkierungsflag) und unterstützter SCM-Auftrag entstehen in einer Transaktion |
| `GitHubAppMigrationDiagnosticsService` | Scoped-Service | Vergleicht live gelesene GitHub-App-Berechtigungen/Webhook-Abonnements mit beobachteten Zustellungen und erzeugt die nicht geheime Migrationsdiagnose für Admin-API und Einstellungen |
| `GitHubWebhookEventTransformer` | Scoped-Service | GitHub-spezifische Transformation der 13 logischen Ereignistypen in eine `ScmEventObservation` mit eingebettetem `ScmNormalizedEvent` (Version 2), ohne Nachladen von GitHub-Ressourcen |
| `ScmWorkOrderStore` | Scoped-Service im SCM-neutralen Namespace | Auftragsfabrik, installationsbezogene fachliche Deduplizierung, günstige Fälligkeitsabfrage, atomare Reservierung/Verlängerung/Freigabe, atomare Completion sowie Retry/Failure und Retention-Cleanup |
| `GitHubWebhookDeliveryRetentionService` | Scoped-Service | Leert Rohpayloads von Webhook-Eingangsbelegen nach 30 Tagen, ohne die inhaltsfreie Delivery-Zeile mit Delivery-ID/Metadaten/SHA-256 als Deduplizierungsschutz zu löschen |
| `GitHubWebhookDeliveryRetentionBackgroundService` | `BackgroundService` | Ruft die GitHub-spezifische Webhook-Rohpayload-Retention periodisch in ihrer providerbezogenen Komponente auf; Fehler werden geloggt und später erneut versucht |
| `ScmWorkOrderRetentionBackgroundService` | `BackgroundService` | Entfernt Endstatus-Aufträge nach 30 Tagen periodisch und bleibt SCM-neutral; Fehler werden geloggt und später erneut versucht |
| `AuthPagesComposer` / `AdminPagesComposer` / `PageShell` | statische Renderer | Serverseitig gerenderte, JS-freie HTML-Seiten (inkl. Update-Sektion und Neustart-Ergebnisseite) |
| `StatusRelayHub` | SignalR-Hub | Annahme der Snapshots; Token-Prüfung im `OnConnectedAsync` |
| `StatusServerUpdateService` | Scoped-Service (Adapter `Update/`) | Admin-Aktionen über `IAutoUpdateOrchestrator`: Status, Einstellungen anwenden, manueller Check/Download/Install (Enabled-Override), Lock-Reset |
| `StatusServerUpdateSourceFactory` | Singleton | Baut `AutoUpdateOptions.Source` token- und kanalbewusst (`AutoUpdateGithubSource` via `IHttpClientFactory`-Client `StatusServerUpdate`, oder `AutoUpdateLocalFolderSource`) |
| `StatusServerAutoUpdateOptionsMapper` / `UpdateStatusMapper` / `StatusServerUpdateSettingsCodec` | statisch / Singleton / statisch | Mapping persistierter Admin-Einstellungen auf `AutoUpdateOptions`; Snapshot→UI-DTO; String↔Enum-Konvertierung |
| `AutoUpdateCheckerService` / `AutoUpdateSchedulerService` | Bibliotheks-`IHostedService` (msTools.Updater) | Tägliche Quellprüfung/Download im Zeitfenster; tägliche Installation zur `ScheduledInstallTime` |
| `RepositoryStatisticsEndpoints` | Minimal-API-Endpunkte | HTML-Statistikseite `GET /repositories/{id}/statistics` und manueller Refresh `POST …/refresh` (PRG, Antiforgery), verständliche HTML-404 bei unbekannter Id |
| `RepositoryCatalogService` / `GitHubRepositoryIdentityResolver` / `GitHubRepositoryObservationParser` | Scoped-Services | Kumulativer Repository-Katalog: atomare Upserts je numerischer Id, einmalige `owner/repo`→Id-Auflösung, sicheres Extrahieren von GitHub-Bezügen aus URLs und Webhook-JSON |
| `RepositoryCatalogBackgroundService` | `BackgroundService` | Einmaliger Backfill historischer Webhook-Deliverys in Batches, danach 15-Minuten-Scan der kleinen indizierten Installations-/SCM-Bestände; per `RepositoryStatistics:CatalogHostedServiceEnabled` abschaltbar |
| `RepositoryStatisticsSyncRequestService` / `RepositoryStatisticsSyncQueue` | Scoped / Singleton | Fachliche Scan-Anforderung (Frischefenster, Scan-Artwahl, Backoff-Respekt) und Wake-up-Kanal; die SQLite-Sync-Tabelle bleibt die einzige maßgebliche Queue |
| `RepositoryStatisticsSyncBackgroundService` | `BackgroundService` | Sequenzieller Worker über die DB-Queue: polling-basierte Aufnahme wartender Läufe, atomare Lease-Vergabe, Recovery abgelaufener Leases; per `RepositoryStatistics:SyncWorkerEnabled` abschaltbar |
| `RepositoryStatisticsSyncRunner` | Scoped-Service | Fachlicher Scanablauf: Credential-Wahl, festes Scanfenster in der GitHub-Zeitdomäne, seitenweise Transaktionen mit PR-Filter und Fortschrittsmarken, Neuverankerung nach Unterbrechung, verifizierter Bestandsabgleich, Snapshot-Berechnung, Catch-up-Verkettung |
| `GitHubRepositoryStatisticsApiClient` / `GitHubStatisticsAccessService` / `GitHubInstallationTokenCache` | HttpClient-Service (`github-statistics`, kein statischer Authorization-Default) / Scoped / Singleton | GitHub-REST-Zugriff mit Pagination und Fallback-Pfaden; Credential-Matrix Installation → PAT → anonym inkl. Issues-Probe; Renewal-Cache der Installationstokens |
| `RepositoryStatisticsCalculator` (`Statistics/Calculation/`) | reine Berechnungslogik | Deterministische Kennzahlen-, Backlog-, Trend-, Monats- und Altersklassen-Berechnung mit injizierbarer Zeitquelle, getrennt von Beschaffung und Darstellung |
| `RepositoryStatisticsViewModelFactory` / `RepositoryStatisticsPageComposer` / `Statistics/Svg/*` | Scoped / statische Renderer / wiederverwendbare SVG-Komponenten | ViewModel-Aufbau, serverseitig gerenderte JS-freie Statistikseite (Fortschritt, Kennzahlen, inline SVG ohne externe Ressourcen, responsives Light/Dark-CSS) |

## Abhängigkeiten

- **SQLite** (`Microsoft.EntityFrameworkCore.Sqlite`) — lokale Datei
  `data/statusserver.db`; synchroner Zugriff pro Request, keine externe DB.
- **ASP.NET Core Identity** (`Microsoft.AspNetCore.Identity.EntityFrameworkCore`)
  — Benutzer-/Rollenmodell, Passwort-Hashing, Lockout, Security Stamps.
- **Antiforgery** (`Microsoft.AspNetCore.Antiforgery`) — Framework-Middleware,
  CSRF-Schutz der POST-Formulare.
- **Reverse Proxy (optional)** — `ForwardedHeaders.All` übernimmt
  `X-Forwarded-Proto`/`X-Forwarded-For`; die Trusted-Proxy-Liste ist für
  Self-Hosting geleert.
- **GitHub-API** (unverändert) — `GitHubStatusService` für die
  Repository-Aggregation der Status-Seite.
- **msTools.Updater** (`0.11.0-rc.8`, lokale NuGet-Quelle
  `external/msTools.Updater/` + `NuGet.config`) — Self-Update:
  Release-Abfrage (GitHub oder `LocalFolder`), Download, SHA-256-Verifikation
  gegen `statusserver-update.json`, Dateiaustausch und Neustart über ein
  detached laufendes Skript (systemd-Transient-Unit /
  `app_offline.htm`-/Windows-Dienst-/Exe-Erkennung). Der Workspace
  `updates/` (`status.json`, `update.log`, `update.lock`, Pakete) liegt im
  ContentRoot; geschützte Dateien (`appsettings*.json`, `data/*`,
  `Data:DatabasePath` innerhalb des Anwendungsverzeichnisses) werden über
  `PreserveFile` gesichert und restauriert.

## Datenfluss

1. **Lesen:** `GET /` → Cookie-Auth (`PageAccess`) → `InstanceSnapshotCache` +
   `GitHubStatusService` → `StatusPageComposer.Render` → HTML.
2. **Schreiben (Verwaltung):** HTML-Formular → POST-Handler
   (Antiforgery-Filter) → `UserAdminService`/`RelayTokenService`/
   `ServerSettingsService` → `StatusServerDbContext` → SQLite; Antwort via
   Post/Redirect/Get.
3. **Snapshots:** App-Instanz → `wss://…/relay?access_token=…` →
   `RelayTokenValidator` (DB-Hash-Lookup) → `StatusRelayHub` →
   `InstanceSnapshotCache` (im Arbeitsspeicher).
4. **GitHub-App-Anbindungen:** Bearer-authentifizierter JSON-Aufruf →
   Endpoint-Filter mit `RelayTokenValidator` → `GitHubAppConnectionService` →
   Metadaten in `GitHubAppConnections` plus AES-256-GCM-verschlüsselte
   Private Keys/Webhook Secrets in `data/secrets/secrets.db`. Statusabfragen
   prüfen die integritätsgesicherte Lesbarkeit, ohne Geheimnisinhalte
   zurückzugeben. Für GitHub-Zugriffe entschlüsselt `GitHubAppAuthService`
   den Private Key ausschließlich serverintern, erzeugt ein RS256-App-JWT und
   bezieht damit ein flüchtiges Installations-Zugriffstoken.
5. **GitHub-Webhooks:** öffentlicher `POST` auf die anbindungsspezifische URL →
   Secret dieser Anbindung aus dem `ProtectedSecretStorage` → HMAC-Prüfung des
   rohen Bodys → bei Erfolg `GitHubWebhookIngestionService` →
   `GitHubWebhookEventTransformer`/`ScmWorkOrderStore` → atomar
   `GitHubWebhookDeliveries` plus, bei jeder unterstützten Kombination des
   erweiterten Vertrags, `ScmWorkOrders`. Delivery-Duplikate werden über den eindeutigen
   `DeliveryId`-Index quittiert; fachlich identische Inhaltsversionen über den
   installationsbezogenen `DeduplicationKey` nicht erneut als Auftrag angelegt.
   Fehler vor dauerhafter Speicherung bleiben 5xx, damit GitHub erneut zustellt.
6. **SCM-Arbeitsaufträge:** Softwareschmiede-Instanz → HTTP-Pull auf
   `/api/scm/work-orders/v1` → `RelayTokenValidator` →
   `ScmWorkOrderEndpoints` → `ScmWorkOrderStore`. `GET /pending` liest fällige
   Aufträge ohne Schreibzugriff; `POST …/claims` reserviert/verlängert/übernimmt
   atomar, `POST …/claims/release` gibt die eigene Lease als Nichtzuständigkeitsmeldung
   wieder frei — die Freigabe zählt als Zustellversuch und begrenzt die Zustellung
   endlich; der freigebende Besitzer wird dabei gestaffelt gedämpft, ohne andere
   Instanzen zu verzögern — und `POST …/completion` meldet `Completed`/`Failed`
   owner-gebunden zurück.
   Übertragen wird das geteilte, versionierte DTO mit typisierter generischer
   `ScmEventObservation`; Vertragsversion 2 enthält zusätzlich die gekappte
   Rohpayload als Transportbeleg, aber keine GitHub-spezifischen Serverentitäten
   oder Geheimnisse. Clientseitig gewinnt
   der `ScmWorkOrderPullService` der Softwareschmiede genau eine Instanz je
   Auftrag, reicht nur die generische Beobachtung in den bestehenden
   SCM-Ereigniskern und meldet erst den terminalen Kernausgang zurück;
   Kommunikationsfehler und Abstürze bleiben durch die befristete Server-Lease
   ohne dauerhaften lokalen Schattenzustand.
7. **Update:** Admin-POST → `StatusServerUpdateService` →
   `IAutoUpdateOrchestrator` → `IAutoUpdateSource` (GitHub Releases bzw.
   LocalFolder) → Download+Verifikation in `updates/` → detached
   Installationsskript (Stopp → Austausch mit `PreserveFile`-Backup/Restore →
   Start). Einstellungen fließen über `ServerSettingsService` ↔
   `ServerSettings` und `StatusServerAutoUpdateOptionsMapper` →
   `AutoUpdateOptions` (Singleton).
8. **Repository-Statistiken:** `GET /` pflegt die erkannten Repositories
   (Konfiguration, Discovery, Installationen, SCM, App-Snapshots) über den
   `RepositoryCatalogService` in den kumulativen Katalog und übergibt die
   deduplizierte Liste mit Statistik-Links an den `StatusPageComposer`.
   `GET /repositories/{id}/statistics` → `RepositoryStatisticsViewModelFactory`
   → bei fehlendem/veraltetem Stand `RepositoryStatisticsSyncRequestService`
   (einreisen in die SQLite-Queue + Wake-up) → sofortige HTML-Antwort mit
   persistentem Fortschritt. Im Hintergrund nimmt der
   `RepositoryStatisticsSyncBackgroundService` den Lauf per Lease auf →
   `RepositoryStatisticsSyncRunner` → `GitHubRepositoryStatisticsApiClient`
   (Credential-Matrix, paginierte Issue-Scans) → seitenweise Transaktionen in
   `GitHubRepositoryIssues`/`…IssueEvents` → Abschluss mit verifiziertem
   Bestandsabgleich und `RepositoryStatisticsCalculator` → Snapshot,
   Monats- und Backlog-Punkte. `POST …/statistics/refresh` (Antiforgery, PRG)
   nutzt denselben Anforderungsdienst mit manueller Auslösung.

## Diagramm

```mermaid
graph TD
    Browser -->|Cookie-Auth| EP[Auth/Admin-Endpunkte]
    EP --> UAS[UserAdminService]
    EP --> RTS[RelayTokenService]
    EP --> SSS[ServerSettingsService]
    UAS --> DB[(SQLite data/statusserver.db)]
    RTS --> DB
    SSS --> DB
    AppInstanz -->|wss + access_token| Hub[StatusRelayHub]
    Hub --> RTV[RelayTokenValidator]
    RTV --> DB
    Hub --> Cache[InstanceSnapshotCache]
    CE[StatusServerCookieEvents] --> DB
    EP --> SUS[StatusServerUpdateService]
    SUS --> ORCH[IAutoUpdateOrchestrator]
    ORCH --> SRC[IAutoUpdateSource]
    SRC --> GH[(GitHub Releases)]
    ORCH --> WS[(Workspace updates/)]
    ORCH --> SK[Detached Install-Skript]
    SUS --> OPT[AutoUpdateOptions]
    SSS --> OPT
    Wizard[Spaeterer WPF-Wizard] -->|Bearer Relay-Token| GAE[GitHubAppAdminEndpoints]
    GAE --> RTV
    GAE --> GACS[GitHubAppConnectionService]
    GACS --> DB
    GACS --> SEC[( verschluesselte SQLite data/secrets/secrets.db )]
    GAA[GitHubAppAuthService] --> GACS
    GAA --> GHAPI[(GitHub API)]
    GHAPI -->|signierte Webhooks| GWE[GitHubWebhookEndpoints]
    GWE --> GWIS[GitHubWebhookIngestionService]
    GWIS --> GWT[GitHubWebhookEventTransformer]
    GWT --> SWOS[ScmWorkOrderStore]
    GWIS --> DB
    SWOS --> DB
    GWRET[GitHubWebhookDeliveryRetentionBackgroundService] --> GWDR[GitHubWebhookDeliveryRetentionService]
    GWDR --> DB
    RET[ScmWorkOrderRetentionBackgroundService] --> SWOS
    SWPS[ScmWorkOrderPullService] -->|HTTP-Pull + Bearer Relay-Token| SWOE[ScmWorkOrderEndpoints]
    SWOE --> RTV
    SWOE --> SWOS
    SWPS --> SWIS[ScmWorkOrderEventIngestionService]
    SWIS --> CORE[(lokaler SCM-Ereigniskern)]
    CORE -->|terminaler Ausgang| SWPS
    SWPS -->|Completed/Failed/Release| SWOE
```

## Skalierung und Zuverlässigkeit

- Der Server läuft **single-instanzig** — der Letzter-Admin-Schutz nutzt daher
  ein prozessweites `SemaphoreSlim` (Check-then-act), und der
  `RelayTokenPlaintextStore` ist ein In-Memory-Puffer.
- `OnValidatePrincipal` liest je authentifiziertem Request den Benutzer aus
  SQLite (Rollen-Abgleich + Deaktivierung) — bei den erwarteten Zugriffszahlen
  unkritisch, bewusst ohne Cache.
- Snapshot-Daten sind flüchtig (`InstanceSnapshotCache` im RAM); Benutzer-,
  Token- und Einstellungsdaten überstehen Neustarts in der SQLite-Datei.

## Reconciliation-Erweiterung

Zusätzlich zu den zuvor beschriebenen Komponenten persistiert der
`StatusServerDbContext` `GitHubReconciliationCheckpoints`. Der Typed-HttpClient
`GitHubReconciliationApiClient` liest Erstellungs- und Zustandsaktivität über die
GitHub-App-API (Issues/PR-Timelines, Kommentare/Reviews, Dependabot-Alerts und
vollständig paginierte Workflow-Runs); der scoped
`GitHubWorkOrderReconciliationService` bildet webhook-äquivalente
Payloads, nutzt denselben `GitHubWebhookEventTransformer` und stellt fehlende
Aufträge über `ScmWorkOrderStore.TryAddPendingIfAbsentAsync` idempotent ein. Der
`GitHubReconciliationCheckpointStore` schreibt den Repository-Checkpoint erst nach
einem vollständig erfolgreichen Scan fort. Der clientseitige Pull-Dienst bleibt
ohne persistente Schattenwarteschlange und leert den sichtbaren Puffer je Lauf
batchweise.
