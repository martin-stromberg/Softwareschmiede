# 5. Kommunikation StatusServer ↔ Softwareschmiede – Ist-Stand

## Es existiert bereits ein Kanal: die SignalR-Relay-Verbindung

**Richtung: App → Server** (die App baut die Verbindung auf; der Server initiiert nie).

### Gemeinsame Verträge

`src/Softwareschmiede.StatusContracts/` (geteilte Assembly, referenziert von beiden Seiten):
- `RegisterInstanceRequest.cs` / `RegisterInstanceResult` — Handshake mit `InstanceId`,
  optionalem `InstanceName` und `ProtocolVersion`.
- `RelayProtocolVersion.cs` — `Current = 1`; Version wird im Handshake geprüft.
- `StatusSnapshot.cs` — read-only Projektion: Instanzdaten, App-Version,
  `RunningAutomationsCount`, `WorkItems` (`StatusSnapshotWorkItem` inkl. PR-Infos),
  `ScmEvents` (`StatusSnapshotScmEvent`: Status, Reason, ReceivedUtc, ReferenceDisplay,
  Url). Ausdrücklich „keine Geheimnisse oder Tokens".
- `StatusSnapshotScmEvent.cs`, `StatusSnapshotWorkItem.cs`.

### Serverseite

`server/Softwareschmiede.StatusServer/Relay/StatusRelayHub.cs`:
- Hub gemappt auf `/relay` (`Program.cs`: `app.MapHub<StatusRelayHub>("/relay")`).
- `OnConnectedAsync` (ca. Z. 40–60): Token aus `access_token`-Query (WebSocket) oder
  `Authorization: Bearer`-Header; Validierung über `RelayTokenValidator` gegen die DB;
  ungültige Tokens → `Context.Abort()`.
- Hub-Methoden: `RegisterInstance(RegisterInstanceRequest)` und
  `PushSnapshot(StatusSnapshot)` — **nur diese zwei, keine Rückrichtung und keine
  weiteren Methoden**.
- Snapshots landen im Speicher-Cache `Status/InstanceSnapshotCache.cs`
  (Connect/Disconnect-Tracking, Stale-Markierung).
- **Authentifizierung**: Relay-Token — Klartext einmalig in der Admin-UI erzeugt
  (`/admin/tokens`), SHA-256-Hash in DB-Tabelle `RelayTokens`
  (`Security/RelayTokenService.cs`, `Data/RelayToken.cs`), Widerruf möglich.
  Ohne Tokens lehnt der Hub alle Verbindungen ab. Keine Bindung Token↔Instanz
  (jedes gültige Token berechtigt jede Instanz).

### App-Seite

`src/Softwareschmiede/Application/Services/RemoteStatusRelayService.cs` (425 Zeilen,
`BackgroundService`):
- Orchestriert Connect/Backoff/Register/Push; Zustandsautomat
  `RemoteStatusConnectionInfo`; Client-Abstraktion `IRemoteStatusRelayClient`
  (Implementierung `RemoteStatusRelayClient.cs`, SignalR-Client).
- Gedrosselte Push-Trigger: `MinPushInterval` 10 s, ausgelöst über
  `WorkItemRunDataChangedNotifier` und `ScmEventChangeNotifier`; Backoff 5 s → max 5 min;
  Settings-Poll 60 s im deaktivierten/fehlerhaften Zustand.
- Konfiguration über `AppSettingService`-Keys: `status.remote.enabled`,
  `status.remote.url`, `status.remote.instanceid`, `status.remote.instancename`,
  `status.remote.snapshotinterval.seconds` (Z. 136–148); Token aus dem
  Windows-Credential-Manager (`Softwareschmiede:RemoteStatus:RelayToken`).
- `StatusSnapshotProjector.cs` baut die Projektion aus DB/Live-Zustand.

### Was der Kanal heute NICHT kann

- Keine Server→App-Kommunikation (keine Hub-Client-Methoden, kein Callback-Vertrag).
- Keine Übertragung von Arbeitsaufträgen/Ereignisdaten in irgendeine Richtung.
- Kein HTTP-API-Pull-Endpunkt auf dem Server, den die App abrufen könnte
  (alle Server-Endpunkte außer `/relay` verlangen Identity-Cookies und sind für Menschen).
- Der Relay-Token-Mechanismus ist aber prinzipiell ein vorhandenes,
  maschinen-taugliches Auth-Verfahren auf diesem Pfad.
