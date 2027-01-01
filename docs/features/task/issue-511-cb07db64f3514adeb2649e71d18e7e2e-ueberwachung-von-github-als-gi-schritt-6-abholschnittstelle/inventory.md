# Bestandsaufnahme – HTTP-Pull-Abholschnittstelle

Die Projektbestandsaufnahme liegt unter `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/inventory.md` und wurde vollständig berücksichtigt. Für diesen Schritt zentrale Befunde:

- `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs` enthält seit Schritt 5 persistente SCM-neutrale Aufträge mit Status `Pending`, `Running`, `Completed`, `Failed`, Retry-Staffel, Retention und atomarem owner-gebundenem Lease-Update (`TryReserveAsync`).
- `server/Softwareschmiede.StatusServer/Security/RelayTokenValidator.cs` validiert Relay-Tokens anhand des vorhandenen SHA-256-Hash-Verfahrens.
- `server/Softwareschmiede.StatusServer/Relay/StatusRelayHub.cs` zeigt das bestehende Maschinen-Auth-Muster: Bearer-Header oder `access_token`.
- `src/Softwareschmiede.StatusContracts/` ist die bestehende geteilte Vertrags-Assembly ohne Serverabhängigkeit; `RelayProtocolVersion` etabliert das Versionierungsmuster.
- Das generische SCM-Ereignismodell liegt in `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs` und wird bereits serverseitig serialisiert in `ScmWorkOrder.EventJson` abgelegt.
- Maschinenlesbare JSON-Endpunkte existieren bisher nur begrenzt; Webhook-Endpunkte liegen in `server/Softwareschmiede.StatusServer/Endpoints/`.
- Es gibt keine UI-Änderung in diesem Schritt; der App-Client ist ausdrücklich Schritt 7.

Details: siehe Projekt-`inventory/05-kanal-statusserver-softwareschmiede.md`, `inventory/06-persistenz-arbeitsauftraege.md`, `inventory/08-wiederverwendbare-bausteine.md`.
