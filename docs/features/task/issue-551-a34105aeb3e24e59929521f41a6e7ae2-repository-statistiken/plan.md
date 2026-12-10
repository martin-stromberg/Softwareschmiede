# Umsetzungsplan – Repositorybezogene Issue-Statistiken in der Statuswebanwendung

Issue #551 · Branch `task/issue-551-a34105aeb3e24e59929521f41a6e7ae2-repository-statistiken` · Basis `staging`

Dieser Plan wurde nach dem Plan-Check vollständig überarbeitet. Die zentralen Festlegungen gegenüber der vorherigen Fassung sind:

- Die persistente Datenbank ist die authoritative Sync-Queue; der In-Memory-Channel ist nur ein optionaler Wake-up-Hinweis.
- Scans besitzen eine feste, sekundengenau normalisierte Obergrenze und deterministische Termination auch bei aktiven Repositories.
- Offset-Seitenzahlen sind keine verlässlichen Wiederaufnahmemarken. Nach jeder Aktivierungsgrenze wird über den persistierten Sortierungs-Anker konservativ neu verankert.
- Es gibt keine ungeprüfte destruktive Löschung aufgrund einer einzelnen Scan-Traversierung. Lokale Issues werden nur nach direkter 404/410-Einzelverifikation entfernt.
- Manuelle Aktualisierung erzwingt keinen Full-Scan, sondern überbrückt nur die Stundenfrische; Scanart, Rate-Limit-Backoff und Serialisierung bleiben unverändert.

## 1. Scope-Klärung

- **Verarbeitungseinheit:** Genau ein GitHub-Repository, eindeutig über seine numerische GitHub-Repository-ID (`long`). Synchronisation, Fortschrittsmarken, vorberechnete Statistikdaten und HTML-Seite gehören dieser einen ID. Owner/Name sind veränderliche Anzeige- und API-Metadaten.
- **Auslösende Ereignisse:**
  1. `GET /repositories/{id:long}/statistics` stößt eine Aktualisierung an, wenn kein erfolgreicher Datenstand vorliegt oder der fachlich abgedeckte Datenstand (`DataThroughUtc` des Snapshots, hilfsweise `WatermarkUtc`) älter als eine Stunde ist.
  2. `POST /repositories/{id:long}/statistics/refresh` stößt unabhängig von der Stundenfrische eine Aktualisierung an, jedoch nicht vor einem persistierten Rate-Limit-/Backoff-Zeitpunkt und nicht als zusätzlichen parallelen Lauf.
  3. Der Hintergrund-Worker nimmt persistent queued bzw. fällige Retry-Läufe und verwaiste `Running`-Leases ohne Benutzeraktion wieder auf.
  4. Repository-Katalogereignisse ergänzen/aktualisieren nur den Katalog; sie lösen selbst keine Issue-Synchronisation aus.
- **Datenstand vs. Scanzeitpunkt:** `LastSuccessUtc` ist der Abschlusszeitpunkt des letzten erfolgreichen Laufs. `DataThroughUtc` ist die konservative fachliche Obergrenze, bis zu der der Scan vollständig abgedeckt sein soll. Die Frischeentscheidung benutzt `DataThroughUtc`, damit ein lange unterbrochener und erst später abgeschlossener Scan nicht fälschlich als aktueller Datenstand gilt.
- **Erwartete Wirkung:** Nach einem erfolgreichen Hintergrundlauf liegen Issue-Stammdaten, Sync-Zustand/Fortschritt, Kennzahlen, Altersstruktur, Monatsaggregation und Backlog-Stützstellen lokal in SQLite vor. Die HTML-Seite rendert nur lokale Daten und wartet niemals synchron auf einen vollständigen GitHub-Scan.
- **Umgang mit noch nicht vorhandenen Objekten:**
  - Unbekannte numerische IDs erzeugen eine serverseitig gerenderte, verständliche 404-Seite im bestehenden Shell-Design.
  - `owner/repo`-Angaben ohne erfolgreich aufgelöste numerische ID erhalten keinen geratenen Link, sondern den Hinweis „Statistik noch nicht verfügbar“.
  - Bekannte, aber bei GitHub nicht erreichbare Repositories bleiben aufrufbar; die Seite zeigt kontrolliert Fehler/Retry-Zustand und – wenn vorhanden – den älteren Datenstand.
  - Repositories ohne Issues, ohne geschlossene Issues oder ohne berechenbare Bearbeitungszeiten sind erfolgreiche Datenstände mit erklärenden Leerzuständen.
- **Nichtziele:** PR-Statistiken, GitHub-Actions-Auswertungen, Entwickler-/Label-Auswertungen, Forecasts, repositoryübergreifende Statistiken, Exporte und neue öffentliche APIs. Pull Requests werden aus den Issue-Stammdaten nachweislich ausgeschlossen.
- **App-Snapshot-Auslegung:** App-Snapshots liefern nur dann eine global eindeutige GitHub-Erkennung, wenn ein identitäts tragendes Feld vorhanden ist (`IssueUrl`, PR-URL, SCM-Ereignis-URL oder `RepositoryId` im Format `owner/repo`). Ein lokaler reiner Anzeigename wird nicht geraten.

## 2. Konkrete Zielarchitektur des StatusServers

### 2.1 Komponentenübersicht

Neuer fachlicher Strang unter `server/Softwareschmiede.StatusServer/Statistics/` plus Daten-Entities unter `Data/`:

```text
Konfiguration/Auto-Discovery/App-Snapshots/Webhooks/SCM-Orders/App-Installationen
        ↓
RepositoryCatalogService  →  GitHubRepositoryCatalogEntries (dedupliziert nach numerischer ID)
        ↓
RepositoryStatisticsSyncRequestService
        ↓ persistenter Status Queued/WaitingForRetry in SQLite
RepositoryStatisticsSyncBackgroundService (ein Worker, DB-Polling + optionaler Channel-Wake-up)
        ↓ atomare Lease
RepositoryStatisticsSyncRunner
        ↓
GitHubRepositoryStatisticsApiClient + GitHubStatisticsAccessService
        ↓ seitenweise, transaktional, festes Scanfenster
GitHubRepositoryIssues + SyncState/Fortschrittsmarken
        ↓ nach erfolgreichem Scan und geprüftem Bestandsabgleich
RepositoryStatisticsCalculator (reine, deterministische Berechnung)
        ↓
Snapshot + MonthlyPoints + BacklogPoints
        ↓
RepositoryStatisticsViewModelFactory → RepositoryStatisticsPageComposer/SVG → HTML
```

API-Zugriff, Persistenz/Sync, Berechnung und Darstellung bleiben getrennt testbar. Die Berechnung erhält eine injizierte Zeitquelle bzw. expliziten `now`-Wert und kennt weder EF noch HTTP. Da `CS1591` als Fehler gilt, erhalten neue öffentliche Typen/Member vollständige deutsche XML-Dokumentation; Hilfswerkzeuge werden intern gehalten, soweit sie nicht direkt testbar sein müssen.

### 2.2 Datenmodell und EF-Migration

Neue Entities in `server/Softwareschmiede.StatusServer/Data/`; Tabellen werden in `StatusServerDbContext` einzeln konfiguriert. Alle `DateTimeOffset`-Felder nutzen die vorhandenen Unix-ms-Konverter. Enums werden als kurze Strings persistiert.

1. **`GitHubRepositoryCatalogEntry`** (`GitHubRepositoryCatalogEntries`)
   - `RepositoryId` (`long`, PK)
   - `Owner`, `Name` (je max. 200), `FullName`, `FullNameNormalized` (je max. 300), `HtmlUrl` (max. 1000, nullable)
   - `RepositoryCreatedUtc` nullable
   - `Sources` (`int`, Flags)
   - `FirstSeenUtc`, `LastSeenUtc`, `UpdatedUtc`
   - nicht-eindeutige Indizes auf `FullNameNormalized` und `Sources`
   - `[Flags]-enum RepositoryDiscoverySource`: `Configured=1`, `AutoDiscovered=2`, `AppInstallation=4`, `Webhook=8`, `ScmEvent=16`, `AppSnapshot=32`.

2. **`GitHubRepositoryIssue`** (`GitHubRepositoryIssues`)
   - zusammengesetzter PK `(RepositoryId, Number)`; FK zum Katalog mit Cascade
   - `IssueId` (`long`), Unique-Index `(RepositoryId, IssueId)`
   - `State` (max. 16), `CreatedUtc`, `UpdatedUtc`, `ClosedUtc` nullable, `FirstSeenUtc`, `LastSeenUtc`
   - Indizes `(RepositoryId, CreatedUtc)`, `(RepositoryId, ClosedUtc)`, `(RepositoryId, LastSeenUtc)`
   - Bewusst keine Titel/Bodies/Kommentare: Die Statistik benötigt sie nicht und vermeidet unnötig persistierte Fremdinhalte.

3. **`GitHubRepositoryIssueEvent`** (`GitHubRepositoryIssueEvents`)
   - `Id` (`Guid`, PK), FK `(RepositoryId, IssueNumber)` mit Cascade
   - `EventType` (`opened`/`closed`/`reopened`, max. 30), `OccurredUtc`, `Source` (`rest-sync`/`webhook`, max. 30), `IsReconstructed` (`bool`)
   - Unique-Index `(RepositoryId, IssueNumber, EventType, OccurredUtc)`
   - Version 1 schreibt idempotent nur aus Stammdaten ableitbare `opened`- und bestenfalls `closed`-Beobachtungen mit `IsReconstructed=true`. Die Berechnung nutzt weiterhin den vorgegebenen Näherungsansatz; die Tabelle erlaubt später echte `reopened`-Ereignisse ohne Neuentwurf.

4. **`GitHubRepositoryStatisticsSyncState`** (`GitHubRepositoryStatisticsSyncStates`)
   - `RepositoryId` (PK/FK)
   - `Status` (`Queued`/`Running`/`WaitingForRetry`/`Succeeded`/`Failed`, max. 24), `Stage` nullable (max. 64)
   - `ScanKind` (`Full`/`Incremental`, max. 20)
   - `ScanStartedUtc` nullable (erst beim fachlichen Runner-Start gesetzt), `ScanSinceUtc` nullable, `ScanThroughUtc` nullable
   - `NextPage` (nur Hinweis/Diagnose, keine verlässliche Fortsetzungsmarke), `ResumeAnchorUtc` nullable
   - `ProcessedPages`, `ProcessedIssueCount`, `SkippedPullRequestCount`
   - `DeletionCandidateCount`, `DeletionVerifiedCount`
   - `WatermarkUtc` nullable, `LastFullScanUtc` nullable, `LastSuccessUtc` nullable, `LastAttemptUtc` nullable, `LastErrorUtc` nullable
   - `NextRetryUtc` nullable
   - `LastError` nullable (max. 1000; nur kategorisierte, tokenfreie deutsche Texte)
   - `LeaseOwner` nullable (max. 200), `LeaseUntilUtc` nullable
   - `AttemptCount`, `NoProgressFailureCount`, `QueuedAtUtc`
   - `CredentialKind` nullable (`Installation`/`Pat`/`Anonymous`, max. 24), `CredentialConnectionId` nullable, `CredentialInstallationId` nullable; niemals Tokenmaterial
   - `CreatedUtc`, `UpdatedUtc`
   - Index `(Status, NextRetryUtc, LeaseUntilUtc)` für Worker-Polling und Recovery.

   `ResumeAnchorUtc` ist bei `Full` der `created_at`-Schlüssel des letzten Rohdatensatzes der zuletzt committed Seite und bei `Incremental` der entsprechende `updated_at`-Schlüssel. „Rohdatensatz“ bedeutet vor dem PR-Filter, damit die Marke die tatsächliche API-Seitenposition beschreibt.

5. **`GitHubRepositoryStatisticsSnapshot`** (`GitHubRepositoryStatisticsSnapshots`)
   - `RepositoryId` (PK/FK)
   - `OpenIssuesCount`, `ClosedIssuesCount`
   - `AverageResolutionTicks` nullable, `MedianResolutionTicks` nullable (`long`)
   - `Age0To7Count`, `Age8To30Count`, `Age31To90Count`, `AgeOver90Count`
   - `TrendState` (`Growing`/`Shrinking`/`Stable`/`InsufficientHistory`, max. 32), `TrendDelta` nullable, `TrendThreshold` nullable, `TrendUsesShortHistory`, `HistoryDays`
   - `ComputedUtc`, `DataThroughUtc`

6. **`GitHubRepositoryStatisticsMonthlyPoint`** (`GitHubRepositoryStatisticsMonthlyPoints`)
   - zusammengesetzter PK `(RepositoryId, MonthKey)`; FK Cascade
   - `MonthKey` (`yyyy-MM`, max. 7), `MonthStartUtc`, `MonthEndUtc`
   - `NewIssuesCount`, `ClosedIssuesCount`, `BacklogEnd`

7. **`GitHubRepositoryStatisticsBacklogPoint`** (`GitHubRepositoryStatisticsBacklogPoints`)
   - zusammengesetzter PK `(RepositoryId, DateKey)`; FK Cascade
   - `DateKey` (`yyyy-MM-dd`, max. 10), `BacklogEnd`

**Migration:** `dotnet ef migrations add RepositoryIssueStatistics --project server/Softwareschmiede.StatusServer`. Sie erzeugt die neuen Tabellen/Indizes sowie einen nicht-eindeutigen Index auf `ScmWorkOrders.NumericRepositoryId`. Sie verändert keine bestehenden Zeilen. Der produktive Startpfad bleibt `MigrateAsync()`. Der Upgrade-Nachweis mit Bestandsdaten ist in Abschnitt 6.2 explizit vorgeschrieben.

### 2.3 Repository-Katalog, Erkennungsquellen und Lebenszyklus

Neue scoped Services:

- `RepositoryCatalogService` – zentrale Upsert-/Abfragestelle.
- `GitHubRepositoryIdentityResolver` – löst `owner/repo` einmalig numerisch auf und schreibt positive Ergebnisse in den Katalog.
- `GitHubRepositoryObservationParser` – reine Hilfslogik zum sicheren Extrahieren von `owner/repo` aus GitHub-URLs und Webhook-JSON.
- Singleton `GitHubRepositoryIdentityResolutionCache` – positive und negative Ergebnisse jeweils 15 Minuten. Positive Ergebnisse werden bewusst nicht prozesslebenslang gehalten, weil ein frei gewordener `owner/repo`-Name später von einem anderen Repository mit neuer numerischer ID übernommen werden kann; negative Ergebnisse verhindern dennoch API-Druck bei jedem Seitenaufruf.

Erkennungsquellen:

1. **Konfiguration:** `GitHub:Repositories` mit vorhandenem `GitHubRepositoryOptions.TryParse`; jede gültige `owner/repo`-Angabe wird numerisch aufgelöst und als `Configured` eingetragen.
2. **Automatische Erkennung:** `GitHubDiscoveredRepositoryResponse` erhält das von GitHub gelieferte `id`-Feld. Die gemergte effektive Menge wird als `AutoDiscovered` markiert. Konfigurierte Duplikate gewinnen weiterhin in der bestehenden Statusaggregation; der Katalog OR-verknüpft die Quellenflags.
3. **GitHub-App-Installationen:** `GitHubAppInstallationStore.GetAllInstallationsAsync()` liefert numerische IDs und `full_name`; Einträge werden als `AppInstallation` übernommen.
4. **Webhook-Ereignisse:** Nach erfolgreicher Signaturverarbeitung extrahiert `GitHubWebhookIngestionService.StoreAsync` vor dem Transaktionscommit `repository.id` und `repository.full_name` aus `RawPayload` und upsertet sie als `Webhook`. Ein einmaliger Start-Backfill historischer `GitHubWebhookDeliveries` erfolgt in Batches von maximal 200 Zeilen. Payloads werden nicht geloggt und nicht dargestellt.
5. **SCM-Ereignisse/Arbeitsaufträge:** `ScmWorkOrders` mit `Host=github.com` und numerisch parsebarer `NumericRepositoryId` werden als `ScmEvent` übernommen; `RepositoryOwner`/`RepositoryName` liefern Anzeigemetadaten.
6. **App-Ereignisse/Snapshots:** Beim Rendern von `GET /` werden vorhandene `InstanceSnapshotCache`-Snapshots analysiert. Aus eindeutigen GitHub-URLs und PR-`RepositoryId` im Format `owner/repo` entstehende Kandidaten werden numerisch aufgelöst und als `AppSnapshot` eingetragen. Nur `Host=github.com` wird berücksichtigt.

`GitHubStatusService` wird nur behutsam erweitert:

- Discovery-Response erhält `id`.
- `GitHubRepositoryStatus` erhält interne `[JsonIgnore]` init-only-Properties `RepositoryId` und `IsAutoDiscovered`; `/status.json` bleibt unverändert.
- Für konfigurierte Repositories kann die Repository-Metadatenabfrage als eigener gecachter Endpunkt `repos/{owner}/{repo}` genutzt werden. Ihr Fehlschlag verschlechtert nicht die bisherige Statusanzeige, sondern führt nur zu fehlender ID/keinem Statistik-Link. Bestehende Fake-Responder in Discovery-Tests werden entsprechend ergänzt.
- `GitHubOptions` erhält ergänzend `ApiBaseUrl` mit Default `https://api.github.com/`; nur der read-only named Client `github-status` verwendet diesen Wert. Zweck ist ausschließlich hermetische Test-/Abnahmeinfrastruktur, keine zugesicherte GitHub-Enterprise-Unterstützung. Update-, App-Auth-, Installations- und Reconciliation-Clients bleiben unverändert auf `api.github.com` fixiert.

**Festgelegter Lebenszyklus: „einmal bekannt, immer bekannt“.** Der Katalog ist kumulativ-historisch. `Sources` bedeutet daher „über mindestens eine dieser Quellen jemals eindeutig erkannt“, nicht „aktuell weiterhin von dieser Quelle getragen“. `LastSeenUtc` zeigt die letzte Sichtung über irgendeine Quelle. Konfiguration, Discovery-Filter, Installationen oder SCM-Retention entfernen Katalogeinträge nicht automatisch; Statistikdaten bleiben erhalten und die numerische Route stabil. Diese Entscheidung wird gewählt, weil die Anforderung Deduplizierung und stabile Statistik verlangt, aber keine Verfallssemantik festlegt; außerdem würde sofortiges Entfernen historische Statistiken und Fortschrittsdaten gefährden.

Konsequenzen und akzeptierte Betriebsauswirkungen:

- Ein entferntes oder nicht mehr erkanntes Repository kann weiterhin mit Namen, letztem Datenstand und kontrolliertem Sync-Fehler sichtbar sein.
- Die UI zeigt `Zuletzt erkannt` bzw. die Quellen als historische Erkennungsquellen, damit die Semantik nicht falsch wirkt.
- Es gibt in Version 1 keine repositoryindividuelle ACL und keine automatische Katalog-Löschung. Das verbleibende Sichtbarkeitsrisiko ist auf authentifizierte StatusServer-Benutzer begrenzt und wird in Abschnitt 9 als akzeptiertes Restrisiko dokumentiert.

Der Katalog upsertet atomar je `RepositoryId`: Erste Sichtung erzeugt den Eintrag, weitere Quellen setzen `Sources |= source`, aktualisieren `LastSeenUtc` und übernehmen kanonische Metadaten (`full_name`, `html_url`, `created_at`) nur von vertrauenswürdigen API-/installationsbasierten Quellen. Bei Umbenennung entscheidet ausschließlich die numerische ID.

`GET /` arbeitet nach der bestehenden Statusaggregation in dieser Reihenfolge: konfigurierte/discovered Repositories upserten, indizierte Systemquellen ergänzen, aktuelle App-Snapshots analysieren, deduplizierte Katalogliste an `StatusPageComposer` übergeben. Ein `RepositoryCatalogBackgroundService` startet verzögert, führt den historischen Webhook-Backfill batchweise aus und scannt danach alle 15 Minuten die kleinen indizierten Installations-/SCM-Bestände. Der feste `ServerSettings`-Schlüssel `repository-catalog-webhook-backfill-completed` verhindert Wiederholung nach erfolgreichem Backfill. Der Dienst ruft keine Issue-Statistikdaten ab und ist per `RepositoryStatistics:CatalogHostedServiceEnabled=false` abschaltbar.

### 2.4 GitHub-Zugriff, Credentials und Token-Lebenszyklus

Neue Optionsklasse `Options/RepositoryStatisticsOptions.cs`, Section `RepositoryStatistics`, sichtbar in `appsettings.json`:

| Schlüssel | Default | Zweck |
|---|---:|---|
| `FreshnessMinutes` | 60 | Stundenfrische für On-Demand-Auslösung |
| `ScanOverlapMinutes` | 5 | Überlappung gegen Uhren-/Leserennen |
| `ClockSkewSafetySeconds` | 60 | konservative Scan-Obergrenze vor Server-`now` |
| `FullReconciliationIntervalHours` | 24 | Rhythmus vollständiger Bestandsabgleiche |
| `PageSize` | 100 | GitHub-Issues-Page-Größe |
| `LeaseMinutes` | 2 | Dauer der persistierten Worker-Lease |
| `WorkerPollSeconds` | 15 | authoritative DB-Queue-Abfrage, in Tests verkürzbar |
| `MaxPagesPerActivation` | 100 | hartes Seitenbudget je Lease-Aktivierung |
| `MaxActivationSeconds` | 90 | hartes Zeitbudget je Lease-Aktivierung |
| `MaxDeletionVerificationsPerFullScan` | 50 | API-Budget für direkte Löschprüfung je Full-Scan |
| `RetryBaseSeconds` | 60 | Basis exponentiellen Backoffs |
| `RetryMaxSeconds` | 3600 | maximales Backoff |
| `MaxNoProgressFailures` | 8 | danach `Failed` statt automatischem Retry |
| `CatalogHostedServiceEnabled` | true | Katalog-Backfill/Scan in Tests abschaltbar |
| `ApiBaseUrl` | `https://api.github.com/` | interner Test-/Diagnose-Override für hermetische Abnahme; keine dokumentierte GHES-Unterstützung |

Der named HttpClient `github-statistics` wird über `IHttpClientFactory` registriert (Timeout 30 s, User-Agent und Accept nach bestehendem Muster), trägt aber **kein statisches `DefaultRequestHeaders.Authorization`**. Jede Anfrage erzeugt ein eigenes `HttpRequestMessage` und setzt Authorization explizit pro Credential oder lässt den Header beim anonymen Kandidaten nachweislich leer. Dadurch können Testfactories den Handler wie beim `"github-status"`-Client ersetzen und zugleich die Credential-Matrix prüfen.

`GitHubRepositoryStatisticsApiClient` besitzt:

- `GetRepositoryByIdAsync(long id, credential, ...)`: primär `GET /repositories/{id}` für kanonische Metadaten; bei kontrolliertem 404-Fall Fallback auf den letzten bekannten `owner/name`.
- `GetRepositoryByNameAsync(owner, name, credential, ...)`: einmalige ID-Auflösung.
- `GetIssuePageAsync(repositoryId, fullName, scanKind, sinceUtc, page, credential, ...)`: primär `GET /repositories/{id}/issues?...`; bei nachweislichem 404 des undokumentierten ID-Pfads Fallback auf `GET /repos/{owner}/{repo}/issues?...` mit aktuellem kanonischem Namen.
- `GetIssueByNumberAsync(fullName, number, credential, ...)`: direkte Einzelverifikation für den Bestandsabgleich.

**Credential-Matrix je Operation:**

| Operation | 1. Kandidaten | 2. Kandidat | 3. Kandidat |
|---|---|---|---|
| `owner/repo` → numerische ID auflösen | Installationen aus `GitHubAppInstallationStore.FindMappingsByFullNameAsync`, sortiert nach `(ConnectionId, InstallationId)` | normalisiertes `GitHub:Token` (PAT) | anonymer öffentlicher Zugriff |
| Metadaten per numerischer ID vor Scanbeginn | Installationen aus `FindMappingsByRepositoryIdAsync`, sortiert nach `(ConnectionId, InstallationId)` | PAT | anonym |
| Issue-Seiten während eines Scans | ausschließlich die beim Scanstart erfolgreich gewählte Credential-Identität | kein Wechsel | kein Wechsel |
| Direkte Lösch-/Existenzverifikation | dieselbe Credential-Identität wie der Scan | kein Wechsel | kein Wechsel |

`GitHubStatisticsAccessService` probiert Kandidaten lazy in dieser Reihenfolge. Ein Kandidat gilt erst dann als verwendbar, wenn zwei Prüfungen erfolgreich sind: Repository-Metadaten sind lesbar **und** eine leichte Issues-Endpunkt-Probe (`state=all`, Scan-spezifische Sortierung, `per_page=1&page=1`, bei Incremental inklusive `since`) antwortet mit einem validen 200-JSON. Das ist notwendig, weil GitHub-App-Installationen Repository-Metadaten über die implizite `Metadata:read`-Berechtigung lesen können, ohne zugleich `Issues:read` zu besitzen. Ein 401/403/404 auf Metadaten oder Probe führt zum nächsten Kandidaten, weil GitHub fehlende Berechtigung auf private Repositories häufig bewusst als 404 tarnt; erst beim letzten Kandidaten entsteht der kontrollierte `authentication`-/`not-found`-Fehler. Rate-Limits, 5xx, Netzwerkfehler und fachlich ungültige JSON-Antworten werden dagegen sofort als Fehler des Scanstarts behandelt, damit kein unnötiger Credential-Enumeration-Druck entsteht. Der erste so verwendbare Kandidat wird als Credential-Identität im Sync-State persistiert (ohne Token). Tokenmaterial bleibt nur im Prozessspeicher.

- Installationstokens besitzen eine GitHub-Ablaufzeit. Für eine gewählte Installation darf der Token während eines Scans erneuert werden, sobald die Restlaufzeit unter 5 Minuten fällt oder ein 401 als abgelaufen klassifiziert wird. Connection/Installation bleiben dabei identisch. Ein thread-sicherer prozessinterner Cache je `(ConnectionId, InstallationId)` vermeidet unnötige Token-Neuerzeugung bis `expires_at − 5min`; er ist nur ein Optimierungsdetail und enthält keine Persistenz.
- Schlägt Refresh/Authentifizierung der gewählten Installation fehl, wird der Scan kontrolliert als Authentifizierungsfehler beendet bzw. zurückgestellt. Es erfolgt kein stilles Downgrade auf PAT oder anonym mitten im Scan. Erst ein späterer neuer Scan darf die Credential-Auswahl erneut durchführen.
- Ein ungültiges PAT wird bei der initialen Credential-Auswahl wie ein nicht passender Kandidat übersprungen, sodass ein öffentliches Repository anonym weiter funktionieren kann. Wird ein bereits für einen Scan gewähltes PAT später ungültig oder ist es der letzte verbleibende Kandidat für ein privates Repository, wird der Lauf als 401/403-Authentifizierungsfehler kategorisiert; das PAT wird nicht im Fehlertext oder Log ausgegeben.
- Der anonyme Kandidat sendet nachweislich keinen Authorization-Header. Er erlaubt öffentliche Repositories auch ohne PAT/App und erzeugt bei privaten/nicht erreichbaren Repositories einen kontrollierten Fehler.
- Response-Bodies, Authorization-Header und Token werden niemals in Exceptions, Logs oder HTML übernommen.

Fehler werden als typisierte `GitHubRepositoryStatisticsApiException` mit HTTP-Status, Fehlerkategorie (`rate-limit`, `secondary-rate-limit`, `authentication`, `not-found`, `server`, `network`, `timeout`, `invalid-response`) und optionalem `RetryAtUtc` modelliert. `RetryAtUtc` wird aus den vorhandenen Headersignalen bestimmt: `Retry-After` wird sowohl als Sekundenzahl als auch als HTTP-Datum nach RFC ausgewertet, `X-RateLimit-Reset` als Unix-Sekunden. Sind sowohl `Retry-After` als auch `X-RateLimit-Reset` vorhanden, gewinnt der spätere der beiden Zeitpunkte; zusätzlich werden 5 Sekunden Sicherheitsabstand addiert. Sind nur eines oder keines vorhanden, gilt das eine Header-Signal plus 5 Sekunden bzw. keine headerbasierte Zeit.

### 2.5 Synchronisation: authoritative Queue, deterministische Scans, Fortsetzung und Löschprüfung

Neue Dienste:

- `RepositoryStatisticsStore`: alle EF-Zugriffe, Transaktionen und atomaren Status-/Lease-Updates nach dem `ScmWorkOrderStore`-Muster.
- `RepositoryStatisticsSyncRequestService`: fachliche Anforderung aus Route, Catch-up oder Recovery.
- `RepositoryStatisticsSyncRunner`: führt genau einen Repository-Lauf in einem DI-Scope aus.
- Singleton `RepositoryStatisticsSyncQueue`: bounded `Channel<long>` mit Kapazität 1024, ausschließlich Wake-up-Hinweis.
- Hosted `RepositoryStatisticsSyncBackgroundService`: genau ein Worker, `IServiceScopeFactory`, DB-Polling plus Channel-Wake-up.

#### 2.5.1 Persistente Queue ist authoritative

Die SQLite-Sync-Tabelle ist die einzige fachlich maßgebliche Queue. Der Worker verwendet diesen Zyklus:

1. Beim Start, nach jedem abgeschlossenen Lauf und spätestens alle `WorkerPollSeconds` sucht er in SQLite deterministisch nach genau einem Kandidaten:
   - `Status=Queued`, oder
   - `Status=WaitingForRetry` und `NextRetryUtc <= now`, oder
   - `Status=Running` und `LeaseUntilUtc <= now` (verwaist).
   Sortierung: `QueuedAtUtc`, dann `RepositoryId`.
2. Er versucht atomar, den Kandidaten auf `Running` zu setzen: eindeutige `LeaseOwner`-ID, `LeaseUntilUtc=now+LeaseMinutes`, WHERE-Bedingung auf erwartetem Status/Lease. Gewinnt das UPDATE nicht, wurde der Lauf bereits anderweitig übernommen und wird übersprungen.
3. Der Channel wird nach `RequestAsync` nur best-effort per `TryWrite` geweckt. Ein voller Channel ist kein Fehler und verhindert keine Ausführung, weil das periodische DB-Polling spätestens nach `WorkerPollSeconds` denselben persistenten Zustand findet. Doppelte Wake-ups sind harmlos, weil das atomare Lease-UPDATE nur einmal gewinnt.
4. Es gibt keine `ConcurrentDictionary<long, byte>` als fachliche Dedup-Tabelle und damit keine verwaisten In-Memory-Einträge. Dedup entsteht durch den persistenten Status und die atomare Lease.

Dieses Modell verhindert dauerhaftes Verhungern auch dann, wenn kein Wake-up geschrieben werden konnte oder der Prozess nach dem persistenten Queue-Eintrag, aber vor dem Channel-Schreibzugriff beendet wurde.

#### 2.5.2 Anfordern und Scanart

`RequestAsync(repositoryId, force, reason)`:

1. Prüft den Katalog und verwirft unbekannte/ungültige IDs kontrolliert.
2. Ist `NextRetryUtc` unabhängig vom Status noch zukünftig, wird kein neuer Lauf eingereiht und kein GitHub-Request ausgelöst; die Antwort ist „frühestens erneut versuchbar ab …“. Ist zusätzlich ein Scan bereits `Queued`, `Running` mit gültiger Lease oder `WaitingForRetry`, wird ebenfalls nichts weiter eingereiht und als „bereits aktiv“ gemeldet.
3. Ein unterbrochener Scan ist weiterhin resumable, wenn `ScanStartedUtc` gesetzt ist und `LastSuccessUtc` leer oder älter als `ScanStartedUtc` ist. Er behält `ScanKind`, `ScanSinceUtc`, `ScanThroughUtc`, Fortschrittszähler und Credential-Identität. Wird ein zuvor terminal `Failed` gemeldeter Scan durch einen erneuten Seitenaufruf oder manuellen Refresh wieder angefordert, wird `NoProgressFailureCount` auf 0 zurückgesetzt, ohne die Fortschrittsmarken zu verwerfen; das ist bewusst kein automatisches Wiederanlaufen im Hintergrund, sondern eine Reaktion auf eine neue benutzer-/seitenausgelöste Anforderung.
4. Ein neuer Scan ist `Full`, wenn keine verwertbare `WatermarkUtc` existiert, noch nie ein Full-Scan erfolgreich war oder `LastFullScanUtc` älter als `FullReconciliationIntervalHours` ist. Sonst ist er `Incremental`. Es gibt bewusst keinen eigenständigen Timer, der alle bekannten Repositories täglich von sich aus durchsucht; die Full-Reconciliation wird bei der nächsten ohnehin anfallenden On-Demand-/manuellen Aktualisierung nach Ablauf des Intervalls gewählt. Dadurch bleibt die geforderte On-Demand-Kostensemantik erhalten.
5. Manueller Refresh ändert nur die Frischeprüfung (`force=true`). Er macht aus den in Abschnitt 5 des Plan-Checks genannten Kostengründen **nicht** automatisch einen Full-Scan: Mit verwertbarer Watermark ist auch ein manueller Refresh ein erzwungener Incremental-Scan, es sei denn, die Reconciliation ist ohnehin fällig. Full bleibt Erstscan bzw. fällige Reconciliation bei einer anfallenden Aktualisierung. Diese Entscheidung erfüllt „manuelle Aktualisierung“ vollständig, vermeidet aber hunderte/tausende zusätzliche Requests pro Benutzerklick.
6. Der Statuswechsel auf `Queued` erfolgt atomar in SQLite; danach wird der Wake-up best-effort geschrieben.

#### 2.5.3 Festes Scanfenster und deterministische Termination

Beim ersten fachlichen Start eines neuen Scans durch den Runner wird einmalig festgeschrieben (nicht bereits beim bloßen Queue-Eintrag, damit Wartezeit in der Repository-Warteschlange nicht als Scan-Dauer zählt):

- `ScanStartedUtc = nowUtc` der StatusServer-Zeit (nur für Lease, Fortschritt und Dauer); dieser Wert bleibt über alle Fortsetzungen desselben Scans unverändert.
- `ScanThroughUtc` wird erst beim fachlichen Scanstart nach erfolgreicher Repository-Metadatenabfrage festgelegt und dann unverändert persistiert. Primär gilt der HTTP-`Date`-Header derjenigen GitHub-Metadatenantwort als GitHub-Zeit, mit der die schließlich gewählte Credential-Identität geprüft wurde: `ScanThroughUtc = floorToSeconds(githubDateUtc − 10s)`. Der Abstand von 10 Sekunden stellt sicher, dass die Obergrenze vor dem tatsächlichen Beginn der Issue-Traversierung in GitHub-Zeit liegt. Fehlt der Header oder ist er ungültig, gilt konservativ `floorToSeconds(nowUtc − ClockSkewSafetySeconds)` der Serverzeit. Die Sekunden-Normalisierung vermeidet Vergleichsrauschen mit GitHubs sekundengenauen Zeitstempeln.
- bei `Incremental`: `ScanSinceUtc = WatermarkUtc − ScanOverlapMinutes`
- bei `Full`: kein `since`, weil `since` nach `updated_at` filtert und alte, seither unveränderte Issues sonst nie inventarisiert würden.

Da Issues/PRs ihre GitHub-Zeitstempel von GitHub erhalten, sind Scanfenster und Sortierschlüssel durch die Verwendung des GitHub-`Date`-Headers in derselben Zeitdomäne. Eine falsche Serveruhr kann das Fenster dann nicht in die Zukunft verschieben; ohne verwertbaren Header bleibt der lokale 60-Sekunden-Sicherheitsabstand. Die 5-minütige Überlappung des nächsten Incremental-Scans gleicht verbleibende Ränder und den Fallback aus. Bei jeder Fortsetzung werden Repository-Metadaten zwar erneut gelesen, ein bereits persistiertes `ScanThroughUtc` aber niemals ersetzt oder nachträglich erhöht; der neue `Date`-Header ist dann nur diagnostisch. Aktualisierungen nach der festen Obergrenze werden durch Catch-up-Scans abgedeckt.

Scan-Endpunkte und Sortierung:

- **Full:** `state=all&sort=created&direction=asc&per_page=100&page=N`, kein `since`. `created_at` ist normalerweise unveränderlich; neue Issues erscheinen am Ende und besitzen ein `created_at` oberhalb der festen Obergrenze.
- **Incremental:** `state=all&sort=updated&direction=asc&since=ScanSinceUtc&per_page=100&page=N`.

Deterministisches Ende je Scan:

1. Die Rohseite wird vor dem PR-Filter ausgewertet.
2. Die Sortierschlüssel (`created_at` bei Full, `updated_at` bei Incremental) müssen innerhalb aller gelesenen Rohdatensätze monoton nichtfallend sein. Bei Verletzung wird der Scan nicht destruktiv mit `invalid-response` abgebrochen.
3. Sobald der erste Rohdatensatz einen Sortierschlüssel **größer** als `ScanThroughUtc` besitzt, endet die Pagination nach dieser Seite. Nur Datensätze bis einschließlich der Obergrenze werden verarbeitet; Datensätze oberhalb werden weder persistiert noch als PR-Skip gezählt.
4. Zusätzlich endet die Pagination, wenn die **rohe** Elementzahl `< PageSize` ist. Bei exakt 100 Rohdatensätzen wird eine weitere Seite angefragt; eine leere Folgeseite ist zulässig. Eine volle Rohseite mit PR-Anteil gilt daher niemals nur wegen der geringeren Zahl gefilterter Issues als letzte Seite.
5. Pro Aktivierung gilt zusätzlich ein hartes Budget: maximal `MaxPagesPerActivation` Issues-Listenseiten oder `MaxActivationSeconds` Laufzeit. Reanchor-Sondierungen zählen als Issues-Listenseiten auf dieses Seitenbudget, aber nicht als verarbeitete Scanseiten in `ProcessedPages`. Das Zeitbudget wird vor jeder Issues-Seite, jeder Reanchor-Sondierung und jeder Einzelverifikation geprüft. Bei Erreichen wird – nach einer bereits laufenden, durch das 30-s-HttpClient-Timeout begrenzten Einzelanfrage bzw. nach der zuletzt committed Seite/Einzelprüfung – der Status kontrolliert wieder `Queued` mit unverändertem Scanfenster und `QueuedAtUtc=now` gesetzt, die Lease freigegeben und der Lauf später fortgesetzt. Das erneuerte `QueuedAtUtc` verhindert, dass ein einzelnes großes Repository andere bereits wartende Repositories dauerhaft überholt. Das ist kein Fehler.

Da die Obergrenze fixiert ist, können während des Laufs aktualisierte oder neue Issues das Scanfenster nicht endlos verlängern: Bei `Full` bleibt der `created_at`-Sortierschlüssel bestehender Issues unverändert, neue Issues erhalten einen Schlüssel oberhalb von `ScanThroughUtc` und terminieren die Traversierung. Bei `Incremental` erhalten während des Laufs aktualisierte Issues einen `updated_at`-Schlüssel oberhalb der Obergrenze und werden aus dem festen Fenster ausgeschlossen bzw. als Terminator gesehen. Solche späteren Änderungen deckt der nächste Catch-up ab.

#### 2.5.4 Seitentransaktion und Fortschrittsmarken

Jede API-Seite wird in einer eigenen SQLite-Transaktion verarbeitet:

1. JSON streng validieren (`id`, `number`, `state`, `created_at`, `updated_at` erforderlich; `closed_at` optional).
2. PR-Einträge mit `pull_request`-Objekt innerhalb des Scanfensters zählen und überspringen.
3. echte Issues per `(RepositoryId, Number)` upserten (`IssueId`, State, Created/Updated/Closed, First/LastSeen).
4. rekonstruierte Eventzeilen idempotent pflegen: `opened` aus `created_at`; vor einem rekonstruierten `closed` alte rekonstruierte `closed`-Zeilen desselben Issues entfernen. Echte künftige Webhook-Ereignisse (`IsReconstructed=false`) bleiben unangetastet.
5. erst danach `NextPage`, `ResumeAnchorUtc` (letzter Roh-Sortierschlüssel), Zähler, Stage `Issues`, `NoProgressFailureCount=0` und verlängerte Lease speichern.

Ein Abbruch verliert höchstens die aktuell unvollständige Seite. Nach einem Seitenfehler wird der EF-ChangeTracker verworfen bzw. der Fehlerstatus über einen frischen Scope geschrieben, damit zurückgerollte Entities nicht versehentlich erneut gespeichert werden.

Die Stage ist Teil der persistenten Fortsetzungssemantik und wird bei jedem Übergang zusammen mit der Lease committed:

- `Metadaten`: Credential-Identität bestimmen, Metadaten lesen, Issues-Probe ausführen und bei neuem Scan `ScanThroughUtc` persistieren.
- `Issues`: Reanchor/Listenpaginierung. Erreicht die Traversierung das feste Ende, wird bei `Full` als Nächstes `Loeschpruefung` und bei `Incremental` direkt `Berechnung` persistiert.
- `Loeschpruefung`: nur für `Full`; direkte Einzelverifikation der Kandidaten. Nach Erreichen des Verifikationsbudgets oder wenn keine Kandidaten mehr vorhanden sind, wird `Berechnung` persistiert.
- `Berechnung`: lokale Stammdaten laden, Calculator ausführen und Abschlusstransaktion schreiben.

Bei jeder Wiederaktivierung springt der Runner anhand dieser persistierten Stage in den passenden Schritt. Ein Budget-Yield vor `Loeschpruefung` oder `Berechnung` führt daher nicht erneut zur Listenpaginierung; ein Budget-Yield innerhalb von `Issues` verwendet den Reanchor. Das harte Aktivierungsbudget begrenzt die GitHub-Erfassungs- und Verifikationsschleifen. Die lokale `Berechnung` ist davon bewusst ausgenommen: Sie führt keine externen Requests aus, ist linear in der endlichen Zahl bereits persistierter Issues und endet mit einer einzigen Abschlusstransaktion. Das Laden der Stammdaten erfolgt batchweise mit Lease-Erneuerung je Batch; die anschließende reine Berechnung läuft als CPU-Arbeit in einem Task. Während der Runner auf diesen Task wartet, erneuert er die Lease im halben Lease-Intervall über eine davon unabhängige kleine Store-Operation, sodass kein `DbContext` gleichzeitig auf zwei Threads verwendet wird. Dadurch kann auch eine ungewöhnlich große lokale Berechnung nicht versehentlich als verwaiste Lease übernommen werden. Ein Crash währenddessen verwirkt nichts Gespeichertes, weil die Transaktion dann nicht committed; die nächste Aktivierung beginnt `Berechnung` einfach erneut. Die Lease wird zusätzlich unmittelbar vor Beginn und nach Abschluss der Berechnung erneuert.

#### 2.5.5 Wiederaufnahme über mutable Offset-Paginierung

`NextPage` ist nur ein Hinweis, keine verlässliche Fortschrittsmarke. Nach jeder Wiederaktivierung eines bereits begonnenen Scans wird daher folgende Neuverankerung ausgeführt:

1. Sortierschlüssel wählen: `created_at` für `Full`, `updated_at` für `Incremental`.
2. Persistierten `ResumeAnchorUtc` lesen. Ohne Anker beginnt die Suche bei Seite 1.
3. Der zuletzt committed Seitenbereich `high=max(1, NextPage−1)` ist die obere Suchgrenze. Da neu erzeugte Issues bei Full nur hinten angehängt werden und Aktualisierungen bei Incremental nach der festen Obergrenze liegen, kann die gesuchte Ankerposition durch Löschungen nur nach vorn wandern.
4. Die binäre Suche ist konkret: `low=1`, `candidate=null`. Für `mid=(low+high)/2` wird die Rohseite `mid` gelesen und ihre Monotonie geprüft. Eine leere Seite bedeutet, dass die aktuelle Treffermenge durch Löschungen kürzer ist als `mid`; dann wird `high=mid−1` gesetzt. Ist die letzte Rohposition kleiner als `ResumeAnchorUtc`, liegt die Ankerposition rechts (`low=mid+1`). Andernfalls ist `mid` ein möglicher Treffer (`candidate=mid`) und links weitergesucht (`high=mid−1`), bis `low>high` ist.
5. Bei gefundenem `candidate` wird der Scan konservativ bei `max(1, candidate−1)` fortgesetzt. Dadurch werden höchstens etwa eine bis zwei Seiten erneut gelesen; Upserts und Event-Dedup sind idempotent. Weil `candidate` die erste Seite mit Endschlüssel größer/gleich dem Anker ist, wird bei Zeitstempelgleichheit automatisch der Beginn der gesamten Gleichstandsgruppe erreicht; ein zusätzlicher Tie-Breaker ist daher nicht erforderlich. Sondierungsseiten werden nicht allein wegen ihrer Inhalte upsertet; persistiert werden Datensätze erst im normalen seitenweisen Scan ab der ermittelten Fortsetzungsposition und innerhalb der Scan-Obergrenze. Die Lease wird nach jeder Sondierungsseite erneuert.
6. Ist die Ordnung verletzt, schlägt eine Sondierung fehl oder bleibt `candidate` leer, beginnt der Scan sicherheitshalber wieder bei Seite 1 mit unverändertem `ScanSinceUtc`/`ScanThroughUtc`. Bereits persistierte Daten bleiben erhalten; es wird nichts gelöscht. Dieser Fallback ist selten, aber bewusst korrektiv statt destruktiv.

Dieses Wiederaufnahmemodell macht keine unbewiesene Annahme, dass eine alte Seitenzahl nach Restart noch dieselbe Position bedeutet. Es nutzt die monotone Sortierung, eine gespeicherte fachliche Marke und konservatives Rewind. Restliche Verschiebungen während einer einzelnen ununterbrochenen Traversierung können einzelne Zeilen übersehen; spätere Full-Reconciliationen lesen sie erneut ein, sofern sie nicht erneut von einer Verschiebung betroffen sind. Eine streng zeitliche Korrekturgarantie gibt es bei mutierender Offset-Paginierung nicht. Incremental-Überlappungen korrigieren nur Ränder erneut aktualisierter Einträge und sind bewusst kein Ersatz für diesen Full-Abgleich.

#### 2.5.6 Konsistenzmodell und verifizierter Bestandsabgleich

Das lokale Issue-Lager ist ein eventually-consistent Cache mit zwei getrennten Sicherheitsregeln:

- **Upserts sind additiv/korrigierend und dürfen unvollständig sein.** Ein Scan darf durch mutable Paginierung einzelne vorhandene Issues verpassen, aber niemals allein deshalb Daten vernichten.
- **Löschen ist nur nach direkter Einzelverifikation erlaubt.** Kein Scan, keine leere Seite und keine Offset-Verschiebung ist für sich allein ein Löschbeweis.

Konkret am Ende eines erfolgreich traversierten `Full`-Scans:

1. Der Runner ermittelt Kandidaten mit `LastSeenUtc < ScanStartedUtc`, sortiert nach ältestem `LastSeenUtc`.
2. Vor der ersten Einzelprüfung werden die Repository-Metadaten mit derselben Scan-Credential erneut gelesen. Schlägt das fehl, wird die Stage ohne jede Löschung in den passenden Fehler-/Retry-Pfad überführt. Dadurch stützt sich eine 404/410-Interpretation nicht auf eine möglicherweise Stunden oder Tage alte Berechtigungsprüfung vom Scanbeginn.
3. `DeletionCandidateCount` wird persistiert. Bis zu `MaxDeletionVerificationsPerFullScan` Kandidaten werden einzeln über `GET /repos/{owner}/{repo}/issues/{number}` mit derselben Scan-Credential geprüft. Jede Einzelprüfung wird in einer eigenen kleinen Transaktion committed; danach werden `DeletionVerifiedCount` und die Lease erneuert.
4. Ergebnis:
   - HTTP 200 mit gültigem Issue ohne `pull_request`: Upsert und `LastSeenUtc` aktualisieren; die Zeile bleibt erhalten.
   - HTTP 404 oder 410: Die Issue-Zeile wird gelöscht; Eventzeilen fallen per Cascade mit weg. Dies ist der einzige destruktive Pfad.
   - PR-Antwort oder fachlich ungültige Antwort: kontrolliert als inkonsistent protokollieren, die Zeile bleibt vorsorglich erhalten.
   - 401/403/429/5xx/Netzwerk/Timeout: keine Löschung; der Scan geht in den entsprechenden Fehler-/Retry-Pfad und kann in der Stage `Loeschpruefung` fortgesetzt werden.
5. Sind mehr Kandidaten vorhanden als das Budget erlaubt, bleiben die übrigen ausdrücklich erhalten und werden in einem späteren Full-Scan erneut geprüft. Dadurch ist die Korrektur massenhaft gelöschter Issues begrenzt, aber nicht destruktiv und nicht rate-limit-gefährdend.
6. Bei `Incremental`-Scans wird niemals gelöscht.

Da die Repository-Metadaten unmittelbar vor der Löschprüfung erfolgreich erneut gelesen wurden, ist ein 404/410 auf Issue-Ebene nicht mit einem kompletten Berechtigungs-/Repository-Verlust gleichzusetzen. Kann das Repository in dieser Prüfung nicht gelesen werden, findet keine Löschung statt.

#### 2.5.7 Abschluss, Catch-up und Fehler/Backoff

Nach der letzten Seite und – bei Full – abgeschlossener bzw. budgetbeschränkt beendeter Löschprüfung:

1. Der Runner lädt alle lokalen Issue-Stammdaten des Repositories und ruft den reinen `RepositoryStatisticsCalculator`.
2. In derselben Abschlusstransaktion werden Snapshot, zwölf Monatszeilen und tägliche Backlog-Stützstellen ersetzt. Alte Aggregate werden nur in dieser erfolgreichen Transaktion entfernt.
3. Der Sync-State erhält `Status=Succeeded`, `LastSuccessUtc=now`, `WatermarkUtc=ScanThroughUtc`, bei Full zusätzlich `LastFullScanUtc=now`, `LastError=null`, `NextRetryUtc=null`, `NoProgressFailureCount=0`. Fortschrittszähler bleiben zur Nachvollziehbarkeit sichtbar.
4. Dauerte der Scan von `ScanStartedUtc` bis zum Abschluss in Serverzeit länger als `ScanOverlapMinutes`, wird sofort ein Incremental-Catch-up (`reason="catch-up"`) als neuer persistenter Queue-Eintrag angestoßen. Die Messung über die Scan-Dauer vermeidet einen direkten Vergleich der GitHub-Zeitdomäne von `ScanThroughUtc` mit der Serveruhr. Dadurch holt ein langer Erstscan oder ein nach Rate-Limit fortgesetzter Scan die während des Laufs entstandene Änderungslücke kontrolliert nach, ohne das ursprüngliche Scanfenster nachträglich zu verändern. Da jede Catch-up-Runde eine neue feste Obergrenze besitzt und in aktiven Repositories typischerweise kleiner wird, terminiert auch diese Kette; sie kann durch das Seiten-/Zeitbudget jederzeit unterbrochen und fortgesetzt werden.

Fehlerklassifikation:

- **Rate-Limit/Secondary-Rate-Limit:** Der Fehler erhöht `NoProgressFailureCount` um 1. `NextRetryUtc` ist der API-gelieferte Reset-/Retry-Zeitpunkt; fehlt er, 15 Minuten ab Fehler. Status `WaitingForRetry`, solange `NoProgressFailureCount < MaxNoProgressFailures`; bei Erreichen der Grenze `Failed`. Eine zwischen zwei Rate-Limits committed Seite setzt den Zähler wie bei anderen Fehlern zurück, sodass große Scans mit tatsächlichem Fortschritt nicht allein wegen wiederholter Rate-Limit-Pausen abbrechen.
- **Netzwerk/Timeout/5xx:** Der Fehler erhöht zunächst `NoProgressFailureCount` um 1. Das exponentielle Backoff ist `min(RetryMaxSeconds, RetryBaseSeconds × 2^(NoProgressFailureCount−1))` ohne Zufallsjitter, also bei Default 1, 2, 4, 8, 16, 32, 60 und danach 60 Minuten. Status `WaitingForRetry`, solange `NoProgressFailureCount < MaxNoProgressFailures`; bei Erreichen der Grenze `Failed`.
- **Authentication/Not-found/Invalid-response:** Status `Failed`, kein automatischer Sofort-Retry. Nach Konfigurations-/Reparaturmaßnahmen kann manuell oder durch einen späteren Seitenaufruf fortgesetzt bzw. neu begonnen werden.
- Bei jedem Fehler bleiben `ScanKind`, Zeitgrenzen, Fortschrittszähler, Anker und bereits committed Issues unverändert; alte Snapshots werden nie gelöscht. `NoProgressFailureCount` wird nur erhöht, wenn seit dem letzten persistenten Fortschritt kein Fortschritt entstand; eine committed Seite oder eine erfolgreich abgeschlossene Einzelverifikation setzt ihn zurück. Dadurch kann ein großer Scan trotz wiederholter Rate-Limits weiter voranschreiten, während ein wiederholt fortschrittslos scheiternder Fehler schließlich `Failed` wird.
- Beim Übergang nach `WaitingForRetry` wird `QueuedAtUtc` auf `NextRetryUtc` gesetzt. Dadurch ordnet die persistente Queue fällige Wiederholungen fair nach ihrem tatsächlichen Wiederanlaufzeitpunkt ein; sie laufen nicht allein wegen ihres ursprünglichen Einreihzeitpunkts dauerhaft vor neuen Repositories.
- Vor `NextRetryUtc` starten weder automatische noch manuelle Auslöser einen GitHub-Request. Die UI zeigt „frühestens erneut versuchbar ab …“ in lokaler Serverzeit.

Shutdown/Crash: Bei kooperativer Cancellation versucht der Worker nach der letzten committed Seite, den Status wieder auf `Queued` zu setzen. Bei hartem Crash bleibt `Running` mit ablaufender Lease zurück; das authoritative DB-Polling nimmt den Scan später anhand des Ankers wieder auf. Es findet kein Datenlöschen statt.

Die Kombination aus einem einzigen Hintergrund-Worker und atomarer Lease verhindert parallele Aktualisierungen desselben Repositories. Verschiedene Repositories werden in Version 1 bewusst sequenziell verarbeitet; das schont GitHub-Rate-Limits und SQLite und erfüllt die geforderte sichere Serialisierung.

### 2.6 Berechnungspipeline

Neue reine Typen in `Statistics/Calculation/`:

- `RepositoryIssueCalculationInput` (IDs/Zeitwerte/State)
- `RepositoryStatisticsCalculationResult` (Kennzahlen, Altersklassen, Monats-/Tagespunkte, Trend)
- `RepositoryStatisticsCalculator.Calculate(IReadOnlyList<Input>, DateTimeOffset? repositoryCreatedUtc, DateTimeOffset nowUtc, TimeZoneInfo localTimeZone)`

Festlegungen:

- **Zeitbasis:** `TimeZoneInfo.Local` des Serverprozesses. Die Oberfläche zeigt Zeitzonen-ID und aktuellen Offset, z. B. `Mitteleuropäische Zeit (UTC+01:00)`. UTC-gespeicherte Werte werden erst in Berechnung/Darstellung konvertiert.
- **Backlog:** exakt `Anzahl(created_at <= t) − Anzahl(closed_at <= t)` über ausschließlich echte Issues. Negative Werte werden nicht kaschiert; sie zeigen unvollständige/inkonsistente Daten an.
- **Wiederöffnungen:** Die Näherung nutzt nur aktuelle REST-Stammdaten. Die Seite zeigt sichtbar, dass Wiederöffnungen nicht ereignisgenau rekonstruiert werden können. Tests fixieren dieses Verhalten.
- **Kennzahlen:** offene/geschlossene Issues über normalisiertes `state`; Bearbeitungszeit nur bei geschlossenen Issues mit gültigen Zeitwerten und nicht negativem `closed_at − created_at`. Median bei gerader Anzahl ist der Mittelwert der beiden mittleren Zeiten.
- **Altersklassen:** UTC-Zeitwerte werden in lokale Serverzeit konvertiert; Alter ist Anzahl vollständig verstrichener Tage (`floor(TotalDays)`). Klassen: 0–7, 8–30, 31–90, älter als 90.
- **Monatsaggregation:** aktueller lokaler Kalendermonat plus elf vorangegangene. New/Closed zählen nach lokalem Monat von `created_at`/`closed_at`; `BacklogEnd` am lokalen Monatsende berücksichtigt auch Issues vor dem Zwölfmonatsfenster. Der laufende Monat ist gekennzeichnet.
- **Backlog-Stützstellen:** tägliche End-of-Day-Werte in lokaler Zeit vom Beginn des Zwölfmonatsfensters bis heute.
- **Trendhistorie:** rekonstruierbare Repository-Historie aus dem vollständigen Issuebestand, nicht Wartezeit seit erster Synchronisation. Start bevorzugt `repositoryCreatedUtc`, sonst frühestes Issue-`created_at`, bei leerem Repository erster erfolgreicher Scanzeitpunkt.
- **Trendregel:** `delta = Backlog(aktuell) − Backlog(Vergleichszeitpunkt)`, `schwelle = max(1, ceil(BacklogVergleich × 0.05))`; `delta >= schwelle` wächst, `delta <= -schwelle` schrumpft, sonst stabil. Unter 7 Tagen `InsufficientHistory`; bei 7 bis unter 30 Tagen frühester Stützpunkt plus `TrendUsesShortHistory=true`. Farbe immer zusammen mit Text, Delta und Schwelle.

### 2.7 On-Demand-Trigger, manueller Refresh und Hintergrundlauf ohne JavaScript

`GET /repositories/{id:long}/statistics`:

1. Authentifizierung über `StatusRoles.PageAccessPolicy`.
2. Vor der 404-Entscheidung gezielte `EnsureSystemSourcesAsync`-Auffrischung: Konfiguration samt einmaliger ID-Auflösung sowie indizierte Installations-/SCM-Bestände. Rohpayload-Backfill und App-Snapshot-Auswertung bleiben ihren vorgesehenen Pfaden. Dadurch ist die Route nicht vom vorherigen Aufruf von `GET /` abhängig, erzeugt aber keinen Vollscan.
3. `id <= 0` oder unbekannte Katalog-ID → kontrollierte HTML-404.
4. Schnelle SQLite-Abfragen von Katalog, Sync-State und Aggregaten.
5. Ist kein erfolgreicher Stand vorhanden oder `DataThroughUtc` älter als `FreshnessMinutes`, `RequestAsync(..., force:false, reason:"page-view")` aufrufen; nicht auf den Lauf warten.
6. Sofort persistenten Zustand rendern: Erstbefüllung/Warten/Lauf mit Fortschritt, Retry-Hinweis, veraltete Daten, Fehler mit altem Stand oder frische Statistik.

`POST /repositories/{id:long}/statistics/refresh`:

- `PageAccessPolicy` plus `.RequireAntiforgery()`;
- `RequestAsync(..., force:true, reason:"manual")`;
- Post/Redirect/Get mit festen `StatusMessages`-Schlüsseln (`statistics-refresh-queued`, `statistics-refresh-already-active`, `statistics-refresh-not-before`); kein Freitext in der URL;
- vor `NextRetryUtc` erfolgt kein GitHub-Request.

Ohne JavaScript nutzt die Seite den bewährten Meta-Refresh-Mechanismus:

- Während `Queued`, `Running` oder bereits fälligem `WaitingForRetry` enthält das HTML `<meta http-equiv="refresh" content="{Page:RefreshSeconds}">`; jede Nachladung liest nur persistenten Fortschritt und löst dank Queue/Lease keinen zweiten Lauf aus.
- Bei noch nicht fälligem `WaitingForRetry` wird stattdessen ein einmaliger Meta-Refresh auf `max(Page:RefreshSeconds, Sekunden bis NextRetryUtc + 1)` gesetzt. Der Tab lädt damit erst wieder, als der früheste Wiederanlauf erreicht ist; auch dann verhindert `RequestAsync` jeden GitHub-Request vor `NextRetryUtc`.
- Bei `Succeeded` oder `Failed` wird kein automatisches Meta-Refresh gesetzt, damit ein geöffneter Tab keine endlosen Fehlversuche erzeugt.
- Keine JavaScript-Dateien, Frameworks oder clientseitigen Diagrammbibliotheken.

### 2.8 Routen, Composer, ViewModel und SVG

Neue Datei `server/Softwareschmiede.StatusServer/Endpoints/RepositoryStatisticsEndpoints.cs`:

```csharp
app.MapGet("/repositories/{id:long}/statistics", GetStatistics)
   .RequireAuthorization(StatusRoles.PageAccessPolicy);
app.MapPost("/repositories/{id:long}/statistics/refresh", PostRefresh)
   .RequireAuthorization(StatusRoles.PageAccessPolicy)
   .RequireAntiforgery();
```

`Program.cs` registriert `app.MapRepositoryStatisticsEndpoints()` neben den bestehenden Endpoint-Gruppen. Alle Redirects, Links und Formular-Actions verwenden `PageShell.BasePath`.

Neue Darstellungstypen:

- `RepositoryStatisticsPageViewModel` und Unterrecords: Repository-Metadaten, historische Quellen, Sync-/Fortschrittszustand inklusive Retry-Zeitpunkt, Datenstand/Freshness, Kennzahlen, Trend, Monatsreihe, Altersverteilung, Zeitzonenbeschreibung, Meldungsschlüssel.
- `RepositoryStatisticsViewModelFactory` (scoped): kombiniert EF-Zustand und injizierbare Zeit, ohne HTML.
- `RepositoryStatisticsPageComposer` (zustandsloser öffentlicher Singleton): vollständiges HTML per `StringBuilder`, `PageShell.BeginPage`/`EndPage`, alle Texte `WebUtility.HtmlEncode`, externe Links nur über http/https-Whitelist.
- `Statistics/Svg/IssueActivityChartRenderer`: kombinierte Balken-/Liniengrafik mit gemeinsamer Anzahl-Y-Achse; blaue Balken neue Issues, grüne Balken geschlossene Issues, rote Linie/Punkte Backlog; Textlegende und laufender Monat mit abweichender Kontur plus Text.
- `Statistics/Svg/AgeDistributionChartRenderer`: vier diskrete Balken mit Zahlenlabels und Legende.
- interner `SvgChartBuilder` für Skalen, Achsen, escaped Text und Farbklassen.

SVG wird inline als `<svg role="img" aria-labelledby=...>` erzeugt; keine externen Bilder/Skripte. Farben nutzen CSS Custom Properties und sind in Light/Dark lesbar. Farbe ist nie alleiniges Merkmal: Textlegende, Werte, Formen und Zustandsbezeichnung werden zusätzlich gerendert.

Seitenaufbau:

1. Kopf mit `Issue-Statistik {owner/repo}`, GitHub-Link, numerischer ID und historischen Erkennungsquellen als Chips.
2. Datenstand-Zeile mit lokalem Zeitpunkt der letzten erfolgreichen Aktualisierung, fachlichem `DataThroughUtc`, Zeitzone/Offset, Freshness-/Stale-Hinweis und Refresh-Schaltfläche mit Antiforgery-Feld.
3. Fortschrittskarte bei `Queued`/`Running`/fälligem `WaitingForRetry` mit Status, Stage, Startzeitpunkt, Seitenzahl, verarbeiteten Issues, übersprungenen PRs und ggf. Löschprüfungszählern.
4. Retry-/Fehlerkarte mit frühestem Wiederversuch; bei vorhandenem älteren Snapshot ausdrücklich „Letzte Aktualisierung fehlgeschlagen – angezeigte Daten vom …“.
5. Fünf Kennzahlenkarten.
6. Diagramm „Aufgabenentwicklung“ inklusive Wiederöffnungshinweis.
7. Diagramm „Altersstruktur offener Issues“.
8. Verständliche Leerzustände.

Responsive Umsetzung im Precision-Operations-Stil; Desktop nutzt die Breite, Tablet um 900 px bricht Karten/Diagramme sauber um, `viewBox`/`max-width:100%` vermeidet Clipping. Da kein separater Stitch-Entwurf der Statistikseite vorliegt, ist das bereits implementierte Stitch-/PageShell-Designsystem die gestalterische Orientierung.

## 3. Integration der Statistik-Links an realen Render-Stellen

1. **`StatusPageComposer.RenderGitHubRepository`:** Jede Repository-Sektion erhält einen sichtbaren Link „Issue-Statistik“ zur numerischen Route, sobald die Katalogauflösung eine ID kennt. Ohne auflösbare ID erscheint ein kurzer nichtinteraktiver Hinweis.
2. **Kompakter Abschnitt „Repository-Statistiken“ auf `GET /`:** alle deduplizierten Katalog-Repositories als Tabelle/Kartenliste mit Anzeigename, historischen Quellen-Chips, `Zuletzt erkannt` und numerischem Statistik-Link. Installations-/webhook-/scm-/app-erkannte Repositories ohne eigene GitHub-Statussektion erhalten hier ihren Repository-Kontext.
3. **`RenderTaskRow`:** Bei eindeutiger GitHub-Identität (`IssueUrl` oder PR-`RepositoryId` als `owner/repo`) und vorhandenem Katalogeintrag erscheint in der Repository-Zelle ein kleiner „Statistik“-Link. Bare lokale Repository-Namen bleiben unverändert Text.
4. **`RenderScmFeed`:** Bei eindeutig parsebarer GitHub-URL wird neben der Ereignisreferenz ein kleiner Statistik-Link angeboten, sofern das Repository bekannt ist.
5. **Navigation `PageShell`:** keine neue Hauptnavigation; die Statistik ist repositorykontextbezogen.
6. **`GET /status.json`:** bleibt ohne Statistikdaten/Links unverändert; keine neue API.
7. **`server/README.md`:** Endpunkt-Tabelle, Optionen, Credential-Verhalten und Betriebssemantik werden ergänzt.

## 4. Querschnittsliste betroffener Stellen

| Bereich | Datei/Stelle | Änderung |
|---|---|---|
| Composition Root | `server/Softwareschmiede.StatusServer/Program.cs` | Optionen, HttpClient `github-statistics` ohne Default-Authorization, DI, Hosted Services, Endpoint-Mapping, `GET /` lädt Katalog |
| Routing | neue `Endpoints/RepositoryStatisticsEndpoints.cs` | GET-Statistikseite, POST-Refresh, HTML-404, PRG, Antiforgery |
| Statusmeldungen | `Endpoints/StatusMessages.cs` | feste Schlüssel queued/already-active/not-before |
| Shell/CSS | `Pages/PageShell.cs` | nur falls nötig kleine gemeinsame Klassen; primär eigene Composer-CSS |
| Root-Composer | `Status/StatusPageComposer.cs` | Statistik-Links, Katalogabschnitt, kontextuelle Links in Aufgaben/SCM-Feed |
| GitHub-Statusaggregation | `GitHub/GitHubStatusService.cs`, `Options/StatusServerOptions.cs` | `id` in Discovery-Response, interne RepositoryId/IsAutoDiscovered, optionale Metadatenauflösung, `GitHub:ApiBaseUrl` nur für `github-status`, kein JSON-Schema-Bruch |
| Webhook-Eingang | `GitHub/GitHubWebhookIngestionService.cs` | Katalog-Upsert aus signaturvalidierter Payload in derselben Transaktion |
| Installationen | `GitHub/GitHubAppInstallationStore.cs` | keine fachliche Änderung; vorhandene ID-/FullName-Lookups werden konsumiert |
| SCM-Aufträge | `Scm/ScmWorkOrder.cs`, Tabelle | keine Entity-Änderung; neuer Index auf `NumericRepositoryId` |
| Persistenz | `Data/StatusServerDbContext.cs`, neue Entities, Migration | DbSets, Konverter, Keys/Indizes/FKs |
| Hintergrund | neue `Statistics/RepositoryStatisticsSyncBackgroundService.cs`, `RepositoryCatalogBackgroundService.cs` | authoritative DB-Queue-Worker und Katalog-Backfill/Scan |
| GitHub-API | neue `Statistics/GitHubRepositoryStatisticsApiClient.cs`, `GitHubStatisticsAccessService.cs` | Pagination, PR-Ausschluss, Credential-Matrix, Tokenrefresh, Fehlerklassifikation |
| Berechnung | neue `Statistics/Calculation/*` | reine deterministische Statistiklogik |
| Darstellung | neue `Statistics/RepositoryStatisticsPageComposer.cs`, `Statistics/Svg/*` | ViewModel-Rendering, inline SVG, responsives Light/Dark-CSS |
| Konfiguration/Doku | `appsettings.json`, `server/README.md` | neue Optionen inklusive `RepositoryStatistics:*` und `GitHub:ApiBaseUrl`, Endpunkt-/Betriebsdoku |
| Tests | `server/Softwareschmiede.StatusServer.Tests/**` | Unit-, Integrations-, Migrations- und Sync-Tests |
| Reale Abnahme | `scripts/acceptance/*` | temporäre/std-library-basierte Mock-, HTTP- und CDP-Hilfen; keine Produktivabhängigkeit |

## 5. Überprüfbare Akzeptanzszenarien

### 5.1 Vollständiger Happy Path

1. Ein Repository ist über mindestens einen Erkennungsweg bekannt und dedupliziert im Katalog.
2. Ein angemeldeter Benutzer ruft `GET /` auf.
3. Die Root-Seite enthält im Repository-Kontext den Link `/repositories/123456789/statistics` mit `PageShell.BasePath`-Präfix.
4. Der Benutzer folgt dem Link.
5. Da noch kein erfolgreicher Stand existiert, antwortet die Statistikseite sofort mit Status „Aktualisierung wurde gestartet/wartet“ und persistiertem Fortschritt; im Hintergrund beginnt der Worker die Erstbefüllung.
6. Nach erneutem Laden bzw. Meta-Refresh sind Seitenzahl/Issue-Zähler fortgeschritten.
7. Nach Abschluss zeigt dieselbe URL ohne erneuten manuellen Eingriff die fünf Kennzahlen, beide SVG-Diagramme, Datenstand/`DataThroughUtc`, Zeitzone und den laufenden Monat als unvollständig.
8. Gemischte GitHub-Testdaten enthalten Pull Requests mit `pull_request`-Objekt; diese PRs tauchen in keiner Statistikgröße auf. Der Fortschrittszähler weist sie als übersprungen aus.
9. Ein zweiter Seitenaufruf innerhalb einer Stunde und mit frischem `DataThroughUtc` verursacht keinen zusätzlichen GitHub-Issues-Abruf.

### 5.2 Fehlerszenarien

- **Unbekannte/ungültige ID:** verständliche HTML-404, kein 500er.
- **Nicht authentifiziert:** Weiterleitung auf Login/Setup wie bei bestehenden Seiten; Überwacher hat Zugriff, anonyme Aufrufe nicht.
- **Ungültiges Antiforgery:** bestehende verständliche 400-Formularseite; nichts wird gestartet.
- **Rate-Limit:** kein Datenverlust, persistenter `NextRetryUtc`, UI mit „frühestens erneut versuchbar ab …“, keine GitHub-Anfrage vor diesem Zeitpunkt – auch nicht durch manuellen Refresh.
- **Netzwerk/5xx/Timeout/unvollständiges JSON:** letzte erfolgreiche Daten bleiben sichtbar; Fehlerzeitpunkt/Kategorie erscheinen; keine Tokens oder Response-Bodies im HTML.
- **Repository gelöscht/umbenannt/nicht erreichbar:** numerische Route bleibt stabil. Umbenennung wird nach erfolgreichem API-Zugriff angezeigt; Nicht-Erreichbarkeit erzeugt kontrollierten Fehler ohne Löschung.
- **Leeres Repository / keine geschlossenen Issues / keine Historie:** erklärende Leerzustände bzw. Hinweis statt Trend.
- **7–30 Tage Historie:** Trend mit deutlicher Kennzeichnung verkürzter Historie.

### 5.3 Parallelaufrufe, Wiederaufnahme und mutable Paginierung

- Zehn gleichzeitige GETs und mehrere manuelle POSTs desselben Repositories erzeugen genau einen Hintergrundlauf.
- Ein persistent `Queued` eingetragener Lauf ohne erfolgreichen Channel-Wake-up wird dennoch spätestens über das Worker-Polling gestartet.
- Abbruch nach committed Seite 1 von 3: Nach Lease-Ablauf/Neustart wird nicht blind mit der alten Seitenzahl fortgesetzt, sondern über `ResumeAnchorUtc` neu verankert. Bereits gespeicherte Issues bleiben erhalten.
- Simulierte Löschung eines bereits hinter der Scanposition liegenden GitHub-Eintrags während des Scans führt nicht zum ungeprüften Löschen eines übersprungenen Issues. Beim Full-Abschluss wird der Kandidat einzeln geprüft: HTTP 200 erhält ihn, HTTP 404/410 entfernt ihn.
- Fehler auf Seite 2 und späterer erneuter Auslöser setzen denselben Scan mit unverändertem `ScanSinceUtc`/`ScanThroughUtc` fort; nach Erfolg wird die Watermark genau einmal auf `ScanThroughUtc` gesetzt.
- Ein langer Scan, dessen Obergrenze inzwischen zurückliegt, löst nach erfolgreichem Abschluss einen Incremental-Catch-up aus.
- Ein laufender Scan meldet bei manuellem Refresh verständlich „bereits aktiv“.

### 5.4 Erstbefüllung, Frische, Termination und PR-Ausschluss

- Erstbefüllung läuft außerhalb des ersten HTTP-Requests: Der erste Response kommt vor der letzten GitHub-Seite zurück und enthält Fortschritt.
- Bei frischem `DataThroughUtc` zeichnet die Fake-API nach einem weiteren GET keine neue Issues-Anfrage auf.
- Bei veraltetem `DataThroughUtc` wird genau ein inkrementeller Scan mit `since=Watermark−5min` gestartet, sofern kein Full fällig ist.
- Manuelle Aktualisierung innerhalb der Stunde startet denselben fachlich passenden Scan (typischerweise Incremental), bleibt serialisiert und respektiert Backoff.
- Ein Full-Scan verwendet `sort=created` ohne `since`; ein Incremental verwendet `sort=updated` mit `since`.
- In einer Fake-Aufzeichnung mit laufend neu hinzugefügten/aktualisierten Einträgen endet der Scan am ersten Datensatz oberhalb `ScanThroughUtc` oder an einer unvollständigen Rohseite; er läuft nicht endlos.
- REST-Einträge mit `pull_request` verändern keine Statistikgröße; ein Vergleich mit und ohne zusätzlichem PR-Eintrag ist identisch.

## 6. Automatisierte Tests

### 6.1 Unit-Tests Berechnung

Neue `server/Softwareschmiede.StatusServer.Tests/Statistics/RepositoryStatisticsCalculatorTests.cs` mit fester Zeitquelle/festem `now`:

- offene/geschlossene Zähler und Average/Median für gerade/ungerade Stichproben;
- ungültige negative/fehlende Bearbeitungszeiten werden ignoriert;
- exakte Backlog-Formel inklusive Issues vor dem Zwölfmonatsfenster;
- dokumentierte Wiederöffnungs-Näherung;
- Trendschwellen an den Grenzen (`backlogBefore=0`, `1`, `20`; `delta` exakt ±Schwelle sowie innerhalb);
- weniger als 7 Tage, 7–29 Tage, mindestens 30 Tage Historie;
- vier Altersklassen an den Halbintervall-Grenzen;
- 12 Monatszeilen in Reihenfolge, laufender Monat, lokale Monatsgrenzen mit Zeitzone;
- Determinismus bei zweimaliger Berechnung.

### 6.2 Unit-Tests Persistenz, Katalog, Migration und Sync

- `RepositoryStatisticsStoreTests` mit `StatusServerTestDb`: Katalog-Upsert/Flags, Issue-Upsert idempotent, Event-Dedup, Snapshot-/Punkte-Transaktion, atomare Lease-Updates, Unique-Verhalten.
- **Dedup-/Source-Testmatrix über alle Erkennungsquellen** in `RepositoryCatalogServiceTests` bzw. Integrationstests:
  1. Konfiguration,
  2. Auto-Discovery,
  3. App-Installation,
  4. Webhook,
  5. SCM-Ereignis,
  6. App-Snapshot.
  Dieselbe numerische ID erscheint in mindestens einer Matrixzeile über alle sechs Quellen genau einmal; die Flags werden OR-verknüpft. Eine zweite Matrixzeile verwendet nach Umbenennung denselben `RepositoryId` mit altem und neuem `full_name` und prüft, dass der kanonische Name aktualisiert wird, ohne Dublette. Nicht eindeutige lokale Namen und nicht-`github.com`-Hosts erzeugen keinen Eintrag.
- `GitHubRepositoryIdentityResolverTests`: erfolgreiche ID-Auflösung, Nutzung von `FindMappingsByFullNameAsync` vor PAT/anonym, 404/403 als kontrollierter Misserfolg, Negativcache verhindert Sofort-Wiederholung, positiver Cache verfällt nach 15 Minuten und erkennt eine simulierte Namenswiedervergabe mit neuer numerischer ID.
- **Migrationstest mit Bestandsdaten:** Neue Testdatei `Data/RepositoryIssueStatisticsMigrationTests.cs` nutzt eine SQLite-Datei, migriert zunächst explizit auf den letzten Migrationsstand vor diesem Feature, `20261205150426_ScmWorkOrderEventVersionKeys`, fügt repräsentative Zeilen in `ScmWorkOrders`, GitHub-App-Installationen/Repositories und Webhook-Deliverys ein, migriert dann auf `latest` und prüft Schema/Indizes (insbesondere `ScmWorkOrders.NumericRepositoryId`) sowie unveränderte Bestandsdaten. Damit ist nicht nur Fresh-`EnsureCreated` abgedeckt.
- `RepositoryStatisticsSyncRunnerTests` mit aufzeichnendem Fake-`HttpMessageHandler`:
  - Full nutzt `sort=created&direction=asc` ohne `since`; Incremental nutzt `sort=updated&direction=asc` mit korrektem `since`;
  - beide stoppen am ersten Rohdatensatz oberhalb `ScanThroughUtc` und verarbeiten Datensätze oberhalb nicht;
  - `ScanThroughUtc` wird primär aus dem GitHub-`Date`-Header der Metadatenantwort bestimmt; ein Test mit absichtlich stark abweichender Serveruhr beweist, dass die Obergrenze nicht in der Zukunft liegt, und ein zweiter Test prüft den lokalen Fallback bei fehlendem/ungültigem Header;
  - eine aktive Fake-API, die während des Scans neue/aktualisierte Einträge anhängt, terminiert trotzdem;
  - Rohzählung vor PR-Filter: Seite 1 enthält exakt 100 Rohdatensätze, davon mindestens ein PR; es wird eine Folgeseite angefragt. Ein zweiter Test mit exakt 100 Rohdatensätzen ohne PRs akzeptiert die zusätzliche leere Endabfrage;
  - PR-Filter, Fortschrittswerte, Erfolg-Watermark, Fehler lässt Anker/Daten unverändert;
  - out-of-order-Antwort erzeugt `invalid-response` ohne Löschung;
  - hartes Seiten-/Zeitbudget setzt den Lauf kontrolliert wieder auf `Queued` und verlängert das Scanfenster nicht;
  - Restart-/Reanchor-Test: nach committed Seite 1 wird in der Fake-API ein Eintrag vor der Scanposition entfernt; die Wiederaufnahme nutzt nicht blind `NextPage`, sondern Anker/Binärsuche bzw. konservativen Fallback und verliert keine bereits gespeicherten Daten;
  - kein ungeprüftes Löschen: ein vom Listen-Endpunkt ausgelassenes Issue bleibt bei direkter HTTP-200-Verifikation erhalten und wird bei direkter 404/410 gelöscht; bei 403/429 bleibt es erhalten und der Scan geht in Retry/Fehler; schlägt die erneute Repository-Metadatenprüfung vor der Einzelverifikation fehl, wird selbst ein späteres 404 nicht als Löschbeweis verwendet;
  - nach Abschluss eines alten Scanfensters wird ein Incremental-Catch-up eingereiht.
- Queue-/Backoff-Tests:
  - persistent `Queued` ohne Channel-Wake-up wird vom DB-Polling aufgenommen;
  - voller Wake-up-Channel verhindert keine Ausführung;
  - doppelte Wake-ups erzeugen keine parallelen Läufe;
  - `WaitingForRetry` vor `NextRetryUtc` wird nicht gestartet, danach automatisch;
  - exponentielles Backoff ist deterministisch; Rate-Limit-Reset/`Retry-After` gewinnt;
  - nach `MaxNoProgressFailures` ohne committed Seite wird `Failed`, während Fortschritt den Zähler zurücksetzt.
- Credential-Tests:
  - der `github-statistics`-Client besitzt kein statisches Authorization-Default;
  - anonyme Requests enthalten keinen Authorization-Header;
  - Installation → PAT → anonym wird in der richtigen Reihenfolge für Metadaten per ID verwendet;
  - ein Installationstoken mit lesbaren Metadaten, aber 403 oder berechtigungsgetarntem 404 auf der `per_page=1`-Issues-Probe wird nicht gewählt; der nächste Kandidat kann den Scan übernehmen;
  - Rate-Limit/5xx auf der Probe erzeugt dagegen kein stilles Durchprobieren aller Credentials;
  - FullName-Auflösung nutzt zuerst `FindMappingsByFullNameAsync`;
  - bei kurz vor Ablauf stehendem Installationstoken wird derselbe Installation-Token erneuert, nicht auf PAT/anonym gewechselt;
  - Tokens erscheinen nicht in Exceptions/Logs/HTML.

### 6.3 Unit-Tests Darstellung und SVG

- `RepositoryStatisticsPageComposerTests` nach dem `StatusPageComposerTests`-Muster:
  - vollständiger Happy Path enthält Kennzahlen, Texttrend, Zeitzone, Datenstand/`DataThroughUtc`, inline `<svg>` und kein `<script>`;
  - Fortschritt, queued/running/waiting-for-retry, Fehler mit altem Stand, stale-Hinweis, leere Zustände;
  - Retry-Zeitpunkt wird lokal und verständlich angezeigt;
  - Light/Dark über vorhandene Theme-Attribute/CSS-Variablen; Farbe plus Text;
  - externe Inhalte/HTML-Namen encoded; keine Tokens.
- `StatusPageComposerTests` erweitern: numerische Statistiklinks, kein Link bei unbekannter ID, Links in eindeutigen Aufgaben-/SCM-Kontexten, `PageShell.BasePath`.
- SVG-Assertions: 12 Monatslabels, laufender Monat, vier Altersklassen, `aria`-Attribute, keine externen Ressourcen.

### 6.4 Integrations-/Endpunkt-Tests über `WebApplicationFactory`

Neue `RepositoryStatisticsTestWebApplicationFactory` nach dem `GitHubDiscoveryTestWebApplicationFactory`-Muster:

- ersetzt `github-statistics` durch aufzeichnende Fake-Handler;
- nutzt isolierte SQLite-Datei und bei Restarttests `DatabasePathOverride`;
- verkürzt `WorkerPollSeconds` für deterministische, schnelle Tests;
- registriert Benutzer über `AuthTestClient`/`StatusServerDbSeeder`.

Geplante Tests in `Statistics/RepositoryStatisticsEndpointTests.cs` bzw. `E2E/RepositoryStatisticsFlowTests.cs`:

1. Authentifizierter Happy Path vom Root-Link bis zur fertigen HTML-Statistik; kurzes Polling statt festem Sleep.
2. Konsolidierter HTTP-Test der Root-Links aus allen Erkennungswegen (Konfiguration, Auto-Discovery, Installation, Webhook, SCM, App-Snapshot), jeweils dedupliziert über numerische IDs.
3. Frischeverhalten durch direktes Setzen von `DataThroughUtc`/`LastSuccessUtc`: frisch kein API-Call, veraltet genau ein API-Scan.
4. Parallele GET/POST-Aufrufe und genau ein Scan.
5. HTML-404, Login-Redirect, Überwacher-Zugriff und Antiforgery-400.
6. Fehlerlauf mit altem Snapshot: HTML enthält beide Zustände und Datenstand.
7. Restart/Fortsetzung mit zwei Factory-Instanzen auf derselben SQLite-Datei.
8. Rate-limit-Retry: Mock liefert 429/403 mit Reset; UI zeigt den Zeitpunkt; vor Reset keine Requests, nach Reset Fortsetzung.
9. Leeres Repository und fehlende geschlossene Issues.
10. `PathBase`-Test: Links/Formular-Actions besitzen den konfigurierten Präfix.

### 6.5 Build-/Testkommandos

Vor jeder Testausführung vollständiger Build gemäß Projektregeln:

```bash
dotnet build Softwareschmiede.slnx -c Debug
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj -c Debug
```

`dotnet test` wird synchron im Vordergrund ausgeführt. Vor Abschluss zusätzlich:

```bash
dotnet format Softwareschmiede.slnx --verify-no-changes
```

## 7. Reproduzierbare reale HTTP/HTML-End-to-End-Abnahme und Screenshots

Es werden keine Playwright-/Selenium-Abhängigkeiten eingeführt. Für die reale Abnahme werden drei kleine, ausschließlich auf Standardbibliotheken/.NET basierende Hilfen unter `scripts/acceptance/` geplant; sie sind Test-/Nachweiswerkzeuge und keine Produktivabhängigkeit:

1. `github_mock.py` – Python-Standardbibliothek, lokaler GitHub-Mock auf Port 5081.
2. `verify_live_flow.py` – Python-Standardbibliothek mit `http.cookiejar` für echte HTTP-Registrierung/Login/Linkfolge/Polling/Refresh.
3. `capture_live_screenshots.ps1` – PowerShell plus `System.Net.WebSockets.ClientWebSocket` für Chrome DevTools Protocol; keine externe Paketinstallation.

### 7.1 Konkrete Startumgebung

Arbeitsverzeichnis der Abnahme: `%TEMP%\sws-issue551-abnahme` (bei Wiederholung vorher leeren). Ports: StatusServer `5055`, GitHub-Mock `5081`, Chrome-Debugging `9222`.

Vor dem Start werden die Verzeichnisse einmalig im ersten PowerShell-Terminal angelegt:

```powershell
$abnahme = Join-Path $env:TEMP 'sws-issue551-abnahme'
$resultsDir = Join-Path $abnahme 'results'
$requestLog = Join-Path $resultsDir 'github-requests.jsonl'
New-Item -ItemType Directory -Force -Path `
  (Join-Path $abnahme 'data'), `
  (Join-Path $abnahme 'secrets'), `
  $resultsDir | Out-Null
```

Startbefehl des Mocks anschließend in diesem ersten Terminal:

```powershell
python scripts\acceptance\github_mock.py --port 5081 --scenario default `
  --request-log $requestLog
```

PowerShell-Umgebung für den StatusServer im zweiten Terminal (vollständig dort ausführen, weil Umgebungsvariablen nicht terminalübergreifend gelten):

```powershell
$abnahme = Join-Path $env:TEMP 'sws-issue551-abnahme'
$resultsDir = Join-Path $abnahme 'results'
$env:ASPNETCORE_URLS = 'http://127.0.0.1:5055'
$env:ASPNETCORE_ENVIRONMENT = 'Production'
$env:Data__DatabasePath = (Join-Path $abnahme 'data\statusserver.db')
$env:Data__SecretsDirectory = (Join-Path $abnahme 'secrets')
$env:SecretStorage__MasterKey = 'MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY='
$env:Update__Enabled = 'false'
$env:Update__HostedServicesEnabled = 'false'
$env:GitHubInstallationSync__Enabled = 'false'
$env:GitHub__Repositories__0 = 'octo/demo'
$env:GitHub__AutoDiscover = 'false'
$env:GitHub__ApiBaseUrl = 'http://127.0.0.1:5081/'
$env:RepositoryStatistics__ApiBaseUrl = 'http://127.0.0.1:5081/'
$env:RepositoryStatistics__WorkerPollSeconds = '1'
```

Der Master-Key ist Base64 für die 32 ASCII-Bytes `0123456789abcdef0123456789abcdef` und ausschließlich ein lokaler Testwert. Der Server wird bewusst ohne Launch-Profile gestartet, weil keine reproduzierbare `Properties/launchSettings.json` vorausgesetzt werden soll. Startbefehl im zweiten Terminal mit den oben gesetzten Umgebungsvariablen:

```powershell
dotnet run --project server/Softwareschmiede.StatusServer --no-launch-profile
```

Startreihenfolge: zuerst Mock auf `5081`, dann StatusServer auf `5055`. Bereitschaft wird per HTTP-GET auf `http://127.0.0.1:5081/` bzw. `http://127.0.0.1:5055/login` geprüft. Der Mock stellt für die Abnahme zusätzlich einen rein lokalen Steuer-Endpunkt `/__control/rate-limit` bereit; dieser Endpunkt gehört nur dem Mock, nicht dem StatusServer. Konkret schaltet `POST /__control/rate-limit?enabled=true&retryAfterSeconds=120` den Fehlerfall ein und `...?enabled=false` wieder aus. Im eingeschalteten Zustand antworten die statistischen Issues-Endpunkte mit HTTP 403, `X-RateLimit-Remaining: 0`, `Retry-After: 120` und einem kleinen tokenfreien JSON-Fehler. `verify_live_flow.py` wertet die JSONL-Requestaufzeichnung aus; es muss nach Aktivierung genau einen rate-limitierten Issues-Versuch und danach für mindestens 5 Sekunden keinen weiteren Issues-Request vor dem angezeigten Retry-Zeitpunkt geben. Das Warten auf die vollen 120 Sekunden ist nicht Teil der Pflichtabnahme.

### 7.2 Mock-Daten

Der Mock liefert mindestens:

- `GET /repos/octo/demo` und `GET /repositories/123456789` mit `id=123456789`, `full_name=octo/demo`, `html_url`, `created_at` sowie gültigem HTTP-`Date`-Header;
- leere `pulls`-, `releases`- und `issues?state=open`-Antworten für die bestehende Statusseite, ebenfalls mit `Date`-Header;
- mehrere statistische Issues-Seiten für `state=all` mit offenen/geschlossenen Issues unterschiedlichen Alters, sowohl auf `/repositories/123456789/issues` als auch auf `/repos/octo/demo/issues`, jeweils mit den Query-Varianten `sort=created` ohne `since`, `sort=updated` mit `since`, `per_page=1` für die Probe und `per_page=100&page=N` für die Paginierung;
- mindestens einen PR-Eintrag mit `pull_request`-Objekt auf einer vollen Rohseite mit exakt 100 Rohdatensätzen, damit auch real die Rohpaginierung sichtbar wird;
- steuerbar einen 429/403-Rate-Limit-Fall mit `Retry-After` oder `X-RateLimit-Reset`;
- Aufzeichnung aller Requests inklusive Authorization-Header-Nichtvorhandensein beim anonymen Lauf.

### 7.3 Echte HTTP-Interaktionen

`verify_live_flow.py` wird nach dem Bereitstellen beider Prozesse in einem dritten PowerShell-Terminal ausgeführt:

```powershell
$abnahme = Join-Path $env:TEMP 'sws-issue551-abnahme'
$resultsDir = Join-Path $abnahme 'results'
python scripts\acceptance\verify_live_flow.py `
  --base-url http://127.0.0.1:5055 `
  --mock-control http://127.0.0.1:5081/__control `
  --out-dir $resultsDir
```

Das Skript führt gegen die live laufende URL aus:

1. `GET /register`, Antiforgery extrahieren, ersten Benutzer registrieren;
2. falls nötig `GET/POST /login` mit Cookie;
3. `GET /`, Extrahieren des numerischen Statistik-Links aus dem HTML;
4. `GET` der extrahierten live URL, nicht einer hartcodierten Datei;
5. Polling des Fortschritts bis `Succeeded` bzw. fertiger Statistik;
6. Prüfen, dass PR-Zahlen nicht enthalten sind und der PR-Skip-Fortschritt erscheint;
7. POST des manuellen Refresh mit extrahiertem Antiforgery-Token und Redirect-Folge; anschließend erneut bis `Succeeded` bzw. ruhigem Fortschrittszustand pollen, damit kein früherer Scan mehr läuft;
8. erst danach den Rate-Limit-Lauf aktivieren, einen weiteren manuellen Refresh auslösen und prüfen, dass vor dem angezeigten Retry-Zeitpunkt keine weiteren Issues-Requests beim Mock eingehen;
9. Theme einmal auf `dark` über die echte Profil-Theme-Route stellen, den erfolgreichen POST/Redirect prüfen und anschließend wieder auf `light` zurückstellen. Das verify-Skript endet daher deterministisch im Light-Theme; der spätere Dark-Screenshot nutzt denselben echten Formularweg erneut über die Browser-Automatisierung.

Die empfangenen Cookies werden anschließend an das CDP-Screenshot-Hilfsskript übergeben, indem `verify_live_flow.py` alle relevanten Cookies inklusive Namen, Wert, Domain und Pfad als `auth-cookie.json` im übergebenen `--out-dir` schreibt.

### 7.4 Screenshots direkt gegen die live laufende URL

Mindestens ein Screenshot – geplant sind alle finalen Screenshots – wird direkt über `http://127.0.0.1:5055/repositories/123456789/statistics` erzeugt, nicht über `file://`. Ablauf des Screenshot-Nachweises:

1. Nach erfolgreichem `verify_live_flow.py` wird Chrome in einem vierten Terminal mit separatem Profil gestartet (der Prozess bleibt dort im Vordergrund, bis die Abnahme endet). Vorher wird dort ebenfalls `$abnahme` gesetzt:
   ```powershell
   $abnahme = Join-Path $env:TEMP 'sws-issue551-abnahme'
   & "C:\Program Files\Google\Chrome\Application\chrome.exe" --headless --disable-gpu `
     --remote-debugging-port=9222 --user-data-dir="$abnahme\chrome" about:blank
   ```
2. Danach wird im dritten Terminal aufgerufen:
   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\acceptance\capture_live_screenshots.ps1 `
     -BaseUrl http://127.0.0.1:5055 `
     -CookieFile "$resultsDir\auth-cookie.json" `
     -OutDir $resultsDir `
     -ChromeDebuggingPort 9222
   ```
3. `capture_live_screenshots.ps1` liest `http://127.0.0.1:9222/json/list`, wählt das `about:blank`-Page-Target (oder erzeugt bei Bedarf eines über `/json/new`) und verbindet sich mit dessen `webSocketDebuggerUrl`. Über diesen Target-WebSocket setzt es alle Cookies aus `auth-cookie.json` per `Network.setCookie` für `127.0.0.1`, navigiert per `Page.navigate` zur live laufenden Statistik-URL und wartet auf `load` bzw. Netzwerkruhe.
4. `Emulation.setDeviceMetricsOverride` erzeugt reproduzierbare Viewports; `Page.captureScreenshot` schreibt zunächst die Light-PNGs:
   - Light/Desktop `1366×1200`,
   - Light/Tablet `900×1200`.
5. Für den Dark-Nachweis navigiert das Hilfsskript im selben authentifizierten Browser zur Profilseite, wählt über `Runtime.evaluate` das native Radio `input[name="theme"][value="dark"]`, sendet das zugehörige HTML-Formular ab und wartet auf die Redirect-/Ladekette. Dadurch entsteht ein echter `POST /profile/theme` inklusive Antiforgery-Feld; es wird kein interner Serverzustand direkt manipuliert. Anschließend navigiert es zurück zur Statistikseite und schreibt Dark/Desktop `1366×1200`. Zum Schluss stellt es auf demselben Formularweg wieder `light` her.
6. Fortschrittszustand und Fehler-mit-altem-Stand werden zusätzlich als PNG geschrieben, sofern die Mock-Steuerung diese zeitlich erreicht; sie sind ergänzende Nachweise, während die drei finalen Light/Dark/Tablet-Screenshots Pflicht sind.
7. Das Screenshot-Hilfsskript darf im Browser JavaScript nur als Testwerkzeug für CDP-Warte-, Navigations- und Formularautomatisierung verwenden; die Produktseite selbst bleibt nachweislich JS-frei.
8. Die PNGs werden gesichtet: keine abgeschnittenen Diagramme, lesbare Kontraste, Texttrend nicht nur farbcodiert, Tablet-Umbruch korrekt.
9. `test-results.md` dokumentiert exakte Kommandos, Ports, Umgebungsvariablen, Ablauf, Mock-Requests, Screenshots und Auffälligkeiten. Etwaig zusätzlich gespeicherte HTML-Bytekopien dienen nur der Diagnose und ersetzen nicht den Live-Screenshot-Nachweis.

## 8. Reihenfolge kleiner, umsetzbarer Arbeitspakete

1. **Berechnungskern zuerst:** Calculation-DTOs und `RepositoryStatisticsCalculator` plus vollständige reine Unit-Tests.
2. **Persistenzgrundlage:** Entities, DbContext-Konfiguration, Migration, `RepositoryStatisticsStore`, In-Memory-SQLite-Tests und Migrationstest mit Bestandsdaten.
3. **GitHub-Zugriff:** `github-statistics`-Client ohne statische Authorization, API-Exceptions, Pagination/PR-Filter, Credential-Matrix, Tokenrefresh, Identity-Resolver und Fake-Handler-Tests.
4. **Repository-Katalog:** Discovery-ID-Erweiterung, Observation-Parsing, Katalog-Upserts aus allen sechs Quellen, kumulativer Lebenszyklus, Katalog-Background-Backfill und Dedup-Matrix.
5. **Sync-Orchestrierung:** Request-Service, authoritative DB-Queue, Channel-Wake-up, Lease/Statusmaschine, Seiten-/Zeitbudget, Anker-Neuverankerung, verifizierter Bestandsabgleich, Rate-Limit-/Backoff-Persistenz, Startup-/Polling-Recovery; Runner- und Queue-Tests.
6. **Statistikseite:** ViewModel/Factory, Composer, SVG-Komponenten, GET/POST-Routen, Security/Antiforgery/404/PRG/Meta-Refresh; Composer- und Endpointtests.
7. **Root-Integration:** Linkübergabe an `StatusPageComposer`, GitHub-Sektionslinks, Katalogabschnitt, Aufgaben-/SCM-Kontextlinks, bestehende Composer-/Discovery-Tests aktualisieren.
8. **Endpunktintegration härten:** Parallelität, Frische, Fehler, Restart/Wiederaufnahme, Rate-Limit, leere Repositories, PathBase und Auth in `WebApplicationFactory`-Tests.
9. **Dokumentation und Konfiguration:** `appsettings.json`, `server/README.md`, Hilfe/Release-Notizen gemäß Lifecycle; Formatierung prüfen.
10. **Reale Serverabnahme:** Acceptance-Hilfen nach Abschnitt 7 erstellen, Kestrel-/Mock-Lauf durchführen, echte HTTP-Flows und Live-Screenshots erzeugen, sichten und in `test-results.md` dokumentieren.

## 9. Akzeptierte Restrisiken und bewusste Vereinfachungen

- **Eventually consistent bei mutierender Listenpaginierung:** REST-Offset-Paginierung kann während einer einzelnen Traversierung trotz Neuverankerung einzelne Zeilen übersehen. Das wird akzeptiert, weil keine ungeprüfte Löschung erfolgt. Die intervallgesteuerte Full-Reconciliation bei später anfallenden Aktualisierungen kann solche Zeilen erneut einlesen, garantiert aber bei erneuter Mutation keine zeitliche Korrektur. Incremental-Überlappungen reduzieren Ränder, garantieren ebenfalls keine Korrektur solcher Auslassungen. Ein streng konsistenter Snapshot über einem aktiven GitHub-Repository ist mit dieser API nicht garantierbar.
- **Importierte/backdatierte Issues:** Normal erzeugte GitHub-Issues werden bei `sort=created` hinten angehängt. Importwerkzeuge könnten theoretisch Einträge mit altem `created_at` in bereits gelesene Bereiche einfügen. Solche Einträge werden erst durch einen späteren Full-Scan erfasst. Dieses seltene Verzögerungsrisiko wird zugunsten einer terminierenden, wesentlich stabileren created-Sortierung akzeptiert.
- **Issue-Transfers:** Ein Transfer, der von GitHub als Redirect auf eine gültige Issue-Antwort statt als 404/410 sichtbar wird, kann vorübergehend als lokaler Stützdatensatz im alten Repository erhalten bleiben. Es wird nicht ohne eindeutigen 404/410-Beweis gelöscht. Spätestens echte 404/410-Antworten oder spätere Repository-/Eventdaten korrigieren den Zustand; ein ungeprüftes Löschen wäre schlimmer.
- **Kumulativer Katalog:** Historisch erkannte private Repository-Namen bleiben für authentifizierte StatusServer-Benutzer sichtbar, auch wenn die Quelle später verschwindet. Da es keine repositoryindividuelle ACL gibt und der Katalog stabilen Statistikzugriff gewährleisten soll, wird dieses eingegrenzte Sichtbarkeitsrisiko akzeptiert und in der UI als historische Erkennung kenntlich gemacht.
- **Sequentieller Worker:** Verschiedene Repositories werden nicht parallel synchronisiert. Das verlängert Wartezeit bei vielen gleichzeitigen Erstscans, ist aber bewusst einfach serialisiert, schont Rate-Limits/SQLite und erfüllt die Anforderung sicher.
- **Catch-up-Kette bei sehr aktiven/großen Repositories:** Ein sehr großer Erstscan kann mehrere Incremental-Catch-ups benötigen. Jede Runde ist budgetiert und terminierend; extreme Fälle bleiben länger im Fortschrittszustand, verlieren aber keine Daten und erzeugen keine endlosen Requests innerhalb eines einzelnen Scanfensters.

## 10. Offene Punkte

Keine.
