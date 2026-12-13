← [Zurück zur Übersicht](index.md)

# Status-Webseite — Datenmodell

## Entitäten

Alle Entitäten liegen in der SQLite-Datenbank `data/statusserver.db` unter dem
`StatusServerDbContext` (`IdentityDbContext<ApplicationUser, IdentityRole, string>`,
Migrationen `20261127095016_InitialCreate`, `20261128095408_UserTheme`,
`20261205075817_GitHubAppConnections`,
`20261205102027_GitHubWebhookDeliveries`,
`20261205105730_GitHubAppInstallations` sowie
`20261205120735_ScmWorkOrders`).
`DateTimeOffset`-Spalten werden als Unix-Millisekunden (`long`) persistiert,
damit SQLite-Sortierungen stimmen (Konvention des `SoftwareschmiedeDbContext`).

### `ApplicationUser` (Tabelle `AspNetUsers`)

`IdentityUser`-Ableger mit zusätzlichen Flags/Einstellungen.

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | string (PK) | Identity-Benutzer-Id |
| `UserName` / `NormalizedUserName` | string | Benutzername; Unique über `NormalizedUserName` |
| `PasswordHash` | string | Passwort-Hash (Identity) |
| `LockoutEnd` | DateTimeOffset? (Unix-ms) | Sperr-Ende; > now = gesperrt |
| `AccessFailedCount` | int | Fehlversuchszähler (Lockout ab 3) |
| `IsDeactivated` | bool | Deaktiviert: kein Login, bestehende Sessions sterben sofort |
| `Theme` | int (`ThemePreference`-Ordinal) | Anzeige-Einstellung der Web-UI: `0` = Automatisch (System), `1` = Light, `2` = Dark; Default `0` |

### `IdentityRole` (Tabellen `AspNetRoles`, `AspNetUserRoles`)

Die beiden Stufen `Administration` und `Ueberwacher` (geseedet beim Start);
Zuordnung über `AspNetUserRoles` (genau eine Rolle je Benutzer).

### `RelayToken` (Tabelle `RelayTokens`)

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | long (PK, autoincrement) | Primärschlüssel |
| `Label` | string (max 200) | Frei vergebene Bezeichnung |
| `TokenHash` | string (max 100, Unique-Index) | Base64-SHA-256 des Klartexts — der Klartext wird nie gespeichert |
| `ConsumerKind` | string (`Classic`/`SmartOrchestration`) | serverseitig authoritative Consumer-Art des Maschinentokens; Bestandstokens wurden als `Classic` migriert |
| `CreatedUtc` | DateTimeOffset (Unix-ms) | Erstellungszeitpunkt |
| `RevokedUtc` | DateTimeOffset? (Unix-ms) | Widerrufszeitpunkt; `null` = gültig |

### `ServerSetting` (Tabelle `ServerSettings`)

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Key` | string (PK, max 100) | Einstellungs-Schlüssel |
| `Value` | string (max 500) | Einstellungs-Wert |

Bekannte Schlüssel: `SessionDurationMinutes` (Sitzungsdauer, Default 480 wenn
Zeile fehlt), `SetupCompleted` (atomare Setup-Markierung der
Erst-Registrierung) sowie die Update-Einstellungen `UpdateChannel`
(`stable`/`prerelease`, Default `stable`), `UpdateAutomationMode`
(`off`/`check`/`install`, Default `off`) und `UpdateInstallTime` (`HH:mm`,
Default `03:00`) — fehlende oder korrupte Werte fallen beim Lesen auf die
jeweiligen Defaults zurück.

### `GitHubAppConnection` (Tabelle `GitHubAppConnections`)

Nicht geheime Metadaten einer verwalteten GitHub-App-Anbindung. Private Key und
Webhook Secret sind bewusst **nicht** Teil dieser Tabelle.

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | Guid (PK) | serverseitig vergebene eindeutige Anbindungs-Id; auch bei mehrfach verwendeter `AppId` unterscheidbar |
| `Name` | string (max 200) | Anzeigename der Anbindung |
| `AppId` | long, Index nicht eindeutig | numerische GitHub-App-ID |
| `CreatedUtc` | DateTimeOffset (Unix-ms) | Anlagezeitpunkt |
| `UpdatedUtc` | DateTimeOffset (Unix-ms) | letzter Aktualisierungszeitpunkt |

### `GitHubWebhookDelivery` (Tabelle `GitHubWebhookDeliveries`)

Authentisch validierter und dauerhaft entgegengenommener GitHub-Webhook-
Eingangsbeleg. Bei den unterstützten Ereignissen des erweiterten Vertrags entsteht
atomar derselben Transaktion zusätzlich ein SCM-Arbeitsauftrag; bei allen übrigen
Ereignissen bleibt die Tabelle der durable Rohbeleg für Diagnose und spätere
Erweiterungen.

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | Guid (PK) | serverseitige Beleg-ID |
| `ConnectionId` | Guid (FK → `GitHubAppConnections.Id`, Cascade) | Anbindung, deren Webhook Secret erfolgreich geprüft wurde |
| `DeliveryId` | string (max 100, Unique-Index) | normalisierte Kennung aus `X-GitHub-Delivery`; verhindert doppelte Entgegennahme inkl. paralleler Zustellungen |
| `EventType` | string (max 100) | Ereignistyp aus `X-GitHub-Event` |
| `RawPayload` | byte[] (BLOB) | roher Request-Body der validierten Zustellung, bei Bedarf auf 256 KiB trunkiert |
| `PayloadSha256` | string (max 64) | kleingeschriebener SHA-256-Hexdigest der vollständigen Originalpayload vor einer etwaigen Trunkierung |
| `RawPayloadTruncated` | boolean | kennzeichnet eine wegen der 256-KiB-Grenze gekürzte Raw-Payload |
| `ReceivedUtc` | DateTimeOffset (Unix-ms) | Zeitpunkt der ersten dauerhaften Entgegennahme |

### `GitHubAppInstallation` und `GitHubAppInstallationRepository`

Installation↔Repository-Zuordnung verwalteter GitHub Apps. Die Installation trägt
`ConnectionId`, numerische `InstallationId`, Kontoinformationen und Zeitstempel;
das Paar `(ConnectionId, InstallationId)` ist eindeutig. Die Repositoryzeile trägt
die numerische GitHub-`RepositoryId` und den vollständigen Namen `owner/name` und
hängt cascade-löschbar an genau einer Installationszeile. Überlappende Repositories
mehrerer Installationen bleiben dadurch getrennte Datensätze.

### `ScmWorkOrder` (Tabelle `ScmWorkOrders`)

SCM-neutraler, persistenter Transport-Arbeitsauftrag. Die Tabelle hängt bewusst
nicht per Fremdschlüssel an GitHub-Tabellen; provider- und instanzenbezogene
Identität steht als opaque Zeichenfolge in `ProviderInstallationKey`
(z. B. `github-app/{connectionId:N}/installation/{installationId}`). Neben der
vollständig serialisierten generischen `ScmEventObservation` (`EventJson`) werden
schlüssel- und abfragebezogene Felder separat gespeichert.

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `Id` | Guid (PK) | serverseitige Auftrags-ID |
| `ScmType` / `Host` | string | SCM-Präfix und normalisierter Host |
| `ProviderInstallationKey` | string, Index | opaque Installationsidentität; Teil der fachlichen Auftragsidentität |
| `RepositoryId` / `NumericRepositoryId` / `RepositoryOwner` / `RepositoryName` | string | stabile Repository-Identität des generischen Modells |
| `EventType` | string | roher logischer Typ im Format `ereignis.aktion`, z. B. `issues.opened`, `pull_request.review_requested`, `dependabot_alert.fixed` oder `workflow_run.completed` |
| `ReferenceKind` / `ReferenceNumber` / `ReferenceNodeId` / `ReferenceUrl` | string/int | Issue-, Pull-Request-, SecurityAlert- oder WorkflowRun-Ursprung der Beobachtung |
| `EventTimestampUtc` | DateTimeOffset (Unix-ms) | fachlicher Zeitpunkt des beobachteten Textes |
| `Status` | string (`Pending`/`Running`/`Completed`/`Failed`) | grober Transportstatus, Index mit `NextAttemptUtc` |
| `EventKey` | string | inhalts- und versionsbewusster Schlüssel der generischen Beobachtung |
| `ConsumerKind` | string (`Classic`/`SmartOrchestration`) | disjunkte Transport-Consumer-Art des Auftrags |
| `EventStreamKey` | string | logischer Transportstream `(ConsumerKind, ProviderInstallationKey, Host, RepositoryId)` |
| `ServerSequence` | long | durable monotone Transportsequenz innerhalb von `EventStreamKey`; zusammen Unique-Index |
| `DeduplicationKey` | string, Unique-Index | `ProviderInstallationKey + "/" + EventKey`; verhindert doppelte Aufträge desselben fachlichen Ereignisses; smarte Schlüssel sind zusätzlich consumer-namespacet |
| `SourceDeliveryKey` | string? | opaque Kennung des Eingangsbelegs zu Diagnosezwecken |
| `AttemptCount` / `NextAttemptUtc` | int / DateTimeOffset? | begrenzte Retry-Verarbeitung mit gestufter Wiederholzeit |
| `LeaseOwner` / `LeaseUntilUtc` | string? / DateTimeOffset? | owner- und zeitgebundene atomare Reservierung der HTTP-Pull-Abholschnittstelle |
| `LastError` | string? | gekürzte Diagnose des letzten Fehlschlags |
| `CreatedUtc` / `UpdatedUtc` / `CompletedUtc` / `FailedUtc` | DateTimeOffset (Unix-ms) | Lebenszyklus- und Retention-Zeitpunkte |


### `ScmWorkOrderEventStream` (Tabelle `ScmWorkOrderEventStreams`)

Persistenter Sequenzfortschritt je logischem SCM-Transportstream.

| Eigenschaft | Typ | Beschreibung |
|-------------|-----|--------------|
| `StreamKey` | string (PK) | `(ConsumerKind, ProviderInstallationKey, Host, RepositoryId)` mit escaping |
| `LastSequence` | long | zuletzt atomar vergebene `ServerSequence`; Lücken durch deduplizierte oder abgebrochene Anlagen sind zulässig |

Die Sequenzvergabe nutzt ein SQLite-`INSERT ... ON CONFLICT ... DO UPDATE ... RETURNING`
innerhalb der Auftragstransaktion. Sie ist damit neustartfest, strikt monoton und je
Stream eindeutig, ohne von `CreatedUtc` abzuhängen.

### SecretStorage (separate Datei `data/secrets/secrets.db`)

Geheimnisse der GitHub-App-Anbindungen liegen nicht in `statusserver.db`,
sondern in einer separaten SQLite-Datei im zugriffsgeschützten
SecretStorage-Verzeichnis. Jeder Eintrag wird mit AES-256-GCM verschlüsselt;
persistiert werden nur logischer Schlüssel, Nonce, Ciphertext,
Authentication-Tag und Aktualisierungszeitpunkt (`SecretEntries`). Die logischen
Schlüssel folgen dem Muster `github-app/{anbindungs-id}/private-key` bzw.
`…/webhook-secret`. Der 256-Bit-Master-Schlüssel stammt aus
produktiv zwingend aus `SecretStorage:MasterKey` (außerhalb der Datenablage);
die separate Datei `master.key` ist nur noch im Entwicklungsmodus zulässig.
Beide Wege verwenden denselben Base64-kodierten 256-Bit-Wert und sind
formatgleich. Klartext-
Geheimnisse werden nirgendwo persistiert und nicht über die Admin-API
zurückgegeben.

Übrige Tabellen (`AspNetUserClaims`, `AspNetUserLogins`, `AspNetUserTokens`,
`AspNetRoleClaims`) gehören zum Identity-Schema und tragen keine
feature-eigenen Felder.

## Beziehungen

- `ApplicationUser` ↔ `IdentityRole` über `AspNetUserRoles` (m:n, faktisch
  genau eine Rolle je Benutzer).
- `GitHubWebhookDelivery.ConnectionId` verweist auf `GitHubAppConnection.Id`
  mit Cascade-Delete.
- `GitHubAppInstallation.ConnectionId` verweist auf `GitHubAppConnection.Id`;
  `GitHubAppInstallationRepository.InstallationRowId` verweist cascade-löschbar
  auf die Installation.
- `ScmWorkOrder` ist bewusst fremdschlüsselfrei und SCM-neutral; die Zugehörigkeit
  zu einer Provider-Installation ist eine opaque Zeichenfolge.
- `RelayToken` und `ServerSetting` sind unabhängige Tabellen ohne Fremdschlüssel.

## Diagramm

```mermaid
erDiagram
    AspNetUsers ||--o{ AspNetUserRoles : "hat"
    AspNetRoles ||--o{ AspNetUserRoles : "in"
    AspNetUsers {
        string Id PK
        string UserName
        string NormalizedUserName
        string PasswordHash
        long LockoutEnd_unix_ms
        int AccessFailedCount
        bool IsDeactivated
        int Theme
    }
    AspNetRoles {
        string Id PK
        string Name
    }
    RelayTokens {
        long Id PK
        string Label
        string TokenHash UK
        string ConsumerKind
        long CreatedUtc_unix_ms
        long RevokedUtc_unix_ms
    }
    ServerSettings {
        string Key PK
        string Value
    }
    GitHubAppConnections ||--o{ GitHubWebhookDeliveries : "empfängt"
    GitHubAppConnections {
        guid Id PK
        string Name
        long AppId
        long CreatedUtc_unix_ms
        long UpdatedUtc_unix_ms
    }
    GitHubWebhookDeliveries {
        guid Id PK
        guid ConnectionId FK
        string DeliveryId UK
        string EventType
        blob RawPayload
        string PayloadSha256
        boolean RawPayloadTruncated
        long ReceivedUtc_unix_ms
    }
    GitHubAppConnections ||--o{ GitHubAppInstallations : "hat"
    GitHubAppInstallations ||--o{ GitHubAppInstallationRepositories : "ordnet zu"
    GitHubAppInstallations {
        guid Id PK
        guid ConnectionId FK
        long InstallationId
        string AccountLogin
    }
    GitHubAppInstallationRepositories {
        guid Id PK
        guid InstallationRowId FK
        long RepositoryId
        string FullName
    }
    ScmWorkOrders {
        guid Id PK
        string ProviderInstallationKey
        string EventType
        string Status
        string EventKey
        string ConsumerKind
        string EventStreamKey
        long ServerSequence
        string DeduplicationKey UK
        int AttemptCount
        long NextAttemptUtc_unix_ms
        string LeaseOwner
        long LeaseUntilUtc_unix_ms
    }
    ScmWorkOrderEventStreams {
        string StreamKey PK
        long LastSequence
    }
```
