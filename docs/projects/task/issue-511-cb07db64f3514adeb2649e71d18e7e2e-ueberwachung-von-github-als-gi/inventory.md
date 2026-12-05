# Bestandsaufnahme – Ist-Stand des Repositories für Issue #511

Reine Bestandsaufnahme ohne Bewertung und ohne Planung. Erstellt auf Branch
`task/issue-511-…-ueberwachung-von-github-als-gi`. Detailausführungen liegen in den
verlinkten Unterdateien unter `inventory/`.

## Themenübersicht

| # | Thema | Kernfakt | Detaildatei |
|---|-------|----------|-------------|
| 1 | StatusServer | ASP.NET-Core-App (Minimal-APIs + SignalR, .NET 11, SQLite/EF Core, ASP.NET Identity) unter `server/Softwareschmiede.StatusServer`; **keine** Webhook-Endpunkte, **keine** GitHub-App-Authentifizierung, nur read-only REST-Aggregation öffentlicher Repo-Daten mit optionalem PAT | [inventory/01-statusserver.md](inventory/01-statusserver.md) |
| 2 | Bestehender Inbox-Abruf / Polling | `ScmEventMonitoringService` (60s-Poll) + Plugin-Fähigkeiten `IScmNotificationSource`/`IScmEventSource`; Dedup über `ScmContentSnapshot`/`EventKey`, Watermarks in `ScmObservationCheckpoint` | [inventory/02-inbox-polling.md](inventory/02-inbox-polling.md) |
| 3 | Generischer Ereigniskern | **Vorhanden und ausgebaut**: persistente `ScmIncomingEvent`-Pipeline mit 10 Statuswerten, `ScmTaskLease`, `ScmOutgoingAction`-Outbox, Orchestrierung/Validierung | [inventory/03-generischer-ereigniskern.md](inventory/03-generischer-ereigniskern.md) |
| 4 | SCM-Integration allgemein | Plugin-Architektur; GitHub-Plugin nutzt **kein Octokit**, sondern eigenen REST/GraphQL-`HttpClient`-Transport mit PAT aus Windows Credential Manager; **keine** App-JWT-/Installations-Token-Logik irgendwo | [inventory/04-scm-integration.md](inventory/04-scm-integration.md) |
| 5 | Kanal StatusServer↔Softwareschmiede | **Vorhanden**: SignalR-Relay `/relay`, Richtung App→Server (Push von Snapshots); authentifiziert über Relay-Token (SHA-256-Hash in Server-DB, Klartext im Windows Credential Manager der App); **kein** Server→App-Kanal, keine Auftragsübertragung | [inventory/05-kanal-statusserver-softwareschmiede.md](inventory/05-kanal-statusserver-softwareschmiede.md) |
| 6 | Persistenz / Arbeitsaufträge | EF Core + SQLite auf beiden Seiten; `ScmTaskLease` mit atomarem `INSERT … ON CONFLICT … WHERE expired`-Claim (instanzübergreifende Multi-Instanz-Leases existieren bereits in der App); WorkItem ≠ Ereignis-Pipeline; **kein** serverseitiges Auftragsmodell | [inventory/06-persistenz-arbeitsauftraege.md](inventory/06-persistenz-arbeitsauftraege.md) |
| 7 | Konventionen | xUnit v3, Trait-Kategorien (`OsInterface`, `E2E`), FlaUI-E2E; WPF-MVVM in `Softwareschmiede.App`; Settings als DB-Key-Value (`AppSettingService`) bzw. Server-DB + `appsettings.json`; Plugins als geladene Assemblies unter `plugins/` | [inventory/07-konventionen.md](inventory/07-konventionen.md) |
| 8 | Wiederverwendbare Bausteine | HMAC: **nichts** vorhanden (kein `HMACSHA256`/Webhook-Code im ganzen Repo); Token-Hashing (SHA-256, `SecretComparer`), `PeriodicBackgroundService`, Retry/Backoff-Muster, atomare Lease-SQL, `ValidateHost`-Token-Grenze, Rate-Limit-Gates | [inventory/08-wiederverwendbare-bausteine.md](inventory/08-wiederverwendbare-bausteine.md) |

## Zentrale Feststellungen

1. **Generischer Ereigniskern existiert** – das Requirement spricht von „Wiederverwendung des
   vorhandenen generischen Ereigniskerns": gemeint ist die Pipeline um
   `src/Softwareschmiede/Domain/Entities/ScmIncomingEvent.cs` mit den Services
   `ScmEventStore`, `ScmEventOrchestrator`, `ScmEventMonitoringService`,
   `ScmEventValidationService`, `ScmEventOutbox` sowie dem generischen, SCM-neutralen
   Wertobjektmodell in `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs`
   (`ScmEventObservation`, `ScmEventReference`, `ScmEventRepository` u. a.). Dieses Modell ist
   bereits provider-neutral (`ProviderPrefix`, `Host`) und wird vom GitHub- und vom
   BitBucket-Plugin gemeinsam genutzt.
2. **Kanal StatusServer↔Softwareschmiede existiert** – als SignalR-Relayverbindung, die die
   App zum Server aufbaut (`RemoteStatusRelayService` → `StatusRelayHub` an `/relay`).
   Aktuell fließen ausschließlich Status-Snapshots (App→Server, push). Es gibt weder
   Server→App-Nachrichten noch einen HTTP-Pull-Endpunkt für Arbeitsaufträge.
   Authentifizierung: Relay-Token, Server prüft SHA-256-Hash gegen DB-Tabelle `RelayTokens`.
3. **Webhook-/GitHub-App-Infrastruktur existiert nicht** – keine HMAC-Validierung, kein
   Webhook-Endpunkt, keine App-JWT-/Installations-Token-Erzeugung, kein Octokit; der Begriff
   „webhook" kommt im gesamten C#-Code nicht vor.
4. **Multi-Instanz-Lease-Mechanik existiert bereits** – `ScmEventStore.ClaimTaskAsync`
   (src/Softwareschmiede/Application/Services/ScmEventStore.cs, ca. Z. 200–207) implementiert
   atomare, ablaufende, instanzübergreifende Leases per SQLite-UPSERT.

## Projektkarte (verkürzt)

```
Softwareschmiede.slnx
├── src/
│   ├── Softwareschmiede/                  # Kernbibliothek der Desktop-App (Domain/Application/Infrastructure)
│   ├── Softwareschmiede.App/              # WPF-Oberfläche (MVVM)
│   ├── Softwareschmiede.Plugin.Contracts/ # Plugin-Verträge inkl. SCM-Wertobjekte (ScmEvents.cs)
│   ├── Softwareschmiede.StatusContracts/  # Geteilte Relay-DTOs App↔Server
│   ├── Softwareschmiede.Tests/            # xUnit-v3-Tests der App
│   └── Softwareschmiede.IntegrationTests/
├── server/
│   ├── Softwareschmiede.StatusServer/         # ASP.NET-Core-Statusserver
│   └── Softwareschmiede.StatusServer.Tests/   # xUnit v3 + WebApplicationFactory
└── plugins/
    ├── Softwareschmiede.Plugin.GitHub/    # SCM-Plugin GitHub (REST+GraphQL, PAT)
    └── Softwareschmiede.Plugin.BitBucket/ # SCM-Plugin BitBucket (gleiche Verträge)
```
