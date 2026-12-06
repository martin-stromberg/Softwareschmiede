# 8. Wiederverwendbare Bausteine – Ist-Stand

## HMAC-Validierung / Webhook-Empfang

**Nichts vorhanden.** Repositories-weite Suche nach `HMACSHA256`, `X-Hub-Signature` und
`webhook` (C#-Quellen, case-insensitiv): **keine Treffer**. Weder die App noch der
StatusServer enthalten Signaturprüfung, Webhook-Endpunkte oder Delivery-Idempotenz.
Naheliegende vorhandene Verwandte:

- `server/Softwareschmiede.StatusServer/Security/SecretComparer.cs` —
  zeitkonstanter Vergleich von Geheimnissen (für Token-Hash-Vergleiche gebaut).
- SHA-256-Hashing-Muster: `RelayTokenService.HashToken`
  (`server/Softwareschmiede.StatusServer/Security/RelayTokenService.cs`) sowie
  `ScmEventStore.ActionId`/`ScmEventObservation.BodyHash` (deterministische IDs per
  SHA-256, UTF-8, hex/base64url-Kodierung).
- Antiforgery-/Security-Helfer für Minimal-APIs:
  `server/Softwareschmiede.StatusServer/Endpoints/EndpointSecurityExtensions.cs`.

## Hintergrunddienste

- `src/Softwareschmiede/Application/Services/PeriodicBackgroundService.cs` —
  Intervall-Basisklasse (App).
- `ScmEventStartupGate` (`ScmEventOptions.cs` ca. Z. 26–34) — Dienste warten auf
  DB-Migration.
- `RemoteStatusRelayService` als Referenzimplementierung eines zustandsbehafteten
  Verbindungs-`BackgroundService` mit Backoff, Wake-Signal (`SemaphoreSlim`),
  Change-Drossel und Settings-Poll (App).
- StatusServer: Hintergrunddienste nur aus `msTools.Updater` (periodische Prüfung,
  tägliche Installation) — eigenes Server-HostedService-Muster existiert im Projekt
  noch nicht außerhalb dieser Bibliothek.

## Retry / Polling / Backoff

- `ScmEventStore.RetryAt` — gestufte Verzögerung 30 s/2 min/10 min/30 min + Jitter,
  optional serverseitiges `RetryAfter` honorierend.
- `ScmProviderException`/`ScmProviderFailureKind` — typisierte Fehlerklassifikation inkl.
  `OutcomeUncertain` für write-after-failure-Semantik.
- `ScmObservationCheckpoint.Failures`/`NextAttemptUtc` — persistenter Backoff-Zustand
  je Quelle.
- Rate-Limit-Gates und TTL-Auflösungscache im GitHub-Plugin
  (`GitHubPlugin.Events.cs` Z. 14–40).
- Reconnect-Backoff 5 s → 5 min in `RemoteStatusRelayService`.
- ETag/TTL-Caching im serverseitigen `GitHubStatusService`.

## Atomare Reservierung / Lease

- SQLite-UPSERT-Claim `ScmEventStore.ClaimTaskAsync` (siehe Detaildatei 06) — direktes
  Muster für eine atomare Auftragsreservierung; `Renew`/`Release` owner-gebunden,
  Verlusterkennung im Orchestrator.

## HTTP-/API-Infrastruktur

- `GitHubHttpApiClient` inkl. `ValidateHost`-Token-Grenze und typisiertem
  Fehlermapping — credentialfreie Transportabstraktion, pro Anfrage frischer Token.
- StatusServer-Minimal-API-Endpunkte mit Policies als Muster (`Program.cs`,
  `Endpoints/AdminEndpoints.cs` — Form-Posts mit Antiforgery; keine JSON-API-Muster
  für Maschinen außerhalb von `/relay` und `/status.json` vorhanden).
- `Softwareschmiede.StatusContracts` als geteilte DTO-Assembly zwischen den
  Anwendungen — vorhandenes Muster für versionierte Verträge
  (`RelayProtocolVersion.Current = 1` mit Handshake-Prüfung).

## Dedup-/Idempotenz-Muster

- `EventKey`/`ContentKey`-Schema (versionsbewusste Deduplizierung).
- Deterministische Aktions-IDs + Remote-Reconcile (`ScmEventOutbox`,
  `IScmEventResponder.ReconcileResponseAsync`, Marker-Kommentare
  `<!-- softwareschmiede:action:{id} -->`) — ein fertiges Muster für „mindestens
  einmal zustellen, aber nicht doppelt ausführen".
- Inbox-Discard-Diagnosen (`InboxDiscardDiagnosticPrefix`) als nicht blockierende
  Verwerfungsdokumentation.
