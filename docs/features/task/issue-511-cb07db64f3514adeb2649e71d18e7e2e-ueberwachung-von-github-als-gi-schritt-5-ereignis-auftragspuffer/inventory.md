# Bestandsaufnahme – Schritt 5: SCM-Ereignis-Transformation und Auftrags-Puffer

Diese schrittbezogene Bestandsaufnahme nutzt die vollständige Projektinventarisierung. Die Detaildokumente wurden unverändert in dieses Lifecycle-Verzeichnis übernommen:

- [StatusServer](inventory/01-statusserver.md)
- [Bestehender Inbox-/Pull-Abruf](inventory/02-inbox-polling.md)
- [Generischer Ereigniskern und EventKey/ContentKey](inventory/03-generischer-ereigniskern.md)
- [SCM-Integration allgemein](inventory/04-scm-integration.md)
- [Kanal StatusServer↔Softwareschmiede](inventory/05-kanal-statusserver-softwareschmiede.md)
- [Persistenz und Arbeitsaufträge](inventory/06-persistenz-arbeitsauftraege.md)
- [Konventionen](inventory/07-konventionen.md)
- [Wiederverwendbare Bausteine](inventory/08-wiederverwendbare-bausteine.md)

## Schrittbezogene Kernfakten

1. Das generische SCM-Wertobjektmodell existiert bereits in `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs` und ist von der Desktop-App unabhängig referenzierbar. `ScmEventObservation.EventKey` ist `ContentKey/Revision/BodyHash`; `ContentKey` besteht aus ProviderPrefix, Host, Repository-Node-Id, Referenzart/-nummer, ContentKind und Remote-Node-Id.
2. Der Pull-Weg erzeugt GitHub-Beobachtungen in `plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.Events.cs`: Repository-Id ist die GitHub-`node_id`, `RemoteNodeId` die Node-Id der Beschreibung bzw. des Kommentars, `Revision` ist `LastEditedAt ?? CreatedAt`; bei `opened`/`created` ist `LastEditedAt` fachlich `null`. Der Body-Hash ist SHA-256 über den exakten UTF-8-Text.
3. Der StatusServer besitzt seit Schritt 3 durable Webhook-Rohablage (`GitHubWebhookDeliveries`) und seit Schritt 4 installationsbezogene Repository-Mappings (`FindMappingsByRepositoryIdAsync`/`FindMappingsByFullNameAsync`). Es gibt noch keinen serverseitigen SCM-Arbeitsauftrag, keine Transformation und keine Retry-/Retention-Verwaltung.
4. Der Webhook-Endpunkt ist anonym öffentlich, aber HMAC-authentifiziert. Er speichert derzeit den Rohbeleg und verarbeitet Installationsereignisse best-effort nach erfolgreicher Ablage.
5. EF Core + SQLite ist die Server-Persistenz; `DateTimeOffset` wird als Unix-ms persistiert. Migrationen liegen unter `server/Softwareschmiede.StatusServer/Migrations`.
6. Atomare Lease- und Retry-Muster existieren in der Desktop-App (`ScmEventStore`), aber nicht auf dem Server. Die Retry-Staffel 30 s/2 min/10 min/30 min + Jitter ist dort direkt ablesbar.
7. Die Abholschnittstelle ist explizit Schritt 6. Für sie müssen in diesem Schritt lediglich Lease-/Statusfelder und eine atomar verwendbare Reservierungsoperation im SCM-neutralen Speicher vorbereitet werden; kein HTTP-Endpunkt.
8. Es gibt keine UI-Änderung. Real ausführbar ist der Systemfluss über HTTP-POST gegen den StatusServer mit echter SQLite-Persistenz (WebApplicationFactory-Integrationstest).

## Querschnitt

Es liegt keine projektweite Konventionsänderung vor; eine Datei `inventory/querschnitt.md` ist nicht erforderlich.
