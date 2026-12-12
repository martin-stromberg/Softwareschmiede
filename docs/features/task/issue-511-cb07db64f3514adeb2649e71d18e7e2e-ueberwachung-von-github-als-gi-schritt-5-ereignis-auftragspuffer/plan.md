# Umsetzungsplan: Transformation in das generische SCM-Ereignismodell und persistenter SCM-Arbeitsauftrags-Puffer

## Übersicht

Der StatusServer erhält einen SCM-neutralen, persistenten Transport-Puffer für SCM-Arbeitsaufträge und eine GitHub-spezifische Transformationskomponente. Signaturvalidierte Webhooks der drei freigegebenen Typen werden atomar mit ihrem durable Rohbeleg als `Pending`-Auftrag gespeichert; das verwendete Ereignismodell ist das vorhandene `ScmEventObservation`-Modell aus `Softwareschmiede.Plugin.Contracts`.

## Scope-Klärung

| Feld | Festlegung |
|------|------------|
| Verarbeitungseinheit | Ein validiertes Webhook-Ereignis `issues.opened`, `issue_comment.created` (Issue oder PR) oder `pull_request.opened` je zugeordneter App-Installation |
| Auslösende Ereignisse | HTTP-POST auf `/api/github-apps/{connectionId}/webhook` mit gültigen GitHub-Headern und gültiger HMAC-Signatur |
| Erwartete Wirkung | Genau ein persistenter SCM-Arbeitsauftrag im Status `Pending` mit allen Mindestfeldern und `EventKey`-konsistenter generischer Beobachtung; Rohbeleg und Auftrag entstehen atomar |
| Umgang mit fehlenden Objekten | Installation↔Repository-Mapping wird wiederverwendet; bei fehlender/passender Zuordnung schlägt die Verarbeitung vor dauerhafter Annahme fehl (5xx/Neuzustellung). Bereits vorhandene Deliveries und fachlich identische Aufträge werden dedupliziert. Nicht unterstützte Aktionen werden nach Rohablage verworfen. |

### Scope-Ausschlüsse

| # | Einschränkung / Ausschluss | Begründung | Status |
|---|----------------------------|------------|--------|
| 1 | Keine HTTP-Pull-Abholschnittstelle und keine Statusrückmelde-Endpunkte | Verbindlich Schritt 6; hier werden nur Datenmodell und speicherseitige atomare Reservierungs-/Statusoperationen vorbereitet | bestätigt (2026-12-05, durch Projektplan/Nutzerauftrag) |
| 2 | Keine Verarbeitung weiterer Aktionen (`edited`, `reopened`, `synchronize` u. a.) | Ausdrücklich vom Anwender auf `opened`/`created` begrenzt | bestätigt (2026-12-05, durch Projektplan/Nutzerauftrag) |
| 3 | Kein serverseitiges Nachladen von GitHub-Ressourcen | Ausdrücklich bestätigt; Payload gilt als ausreichend | bestätigt (2026-12-05, durch Projektplan/Nutzerauftrag) |
| 4 | Keine UI- oder App-Integration | Gehört zu späteren Schritten 2/7/9; dieser Schritt betrifft StatusServer und geteilte Verträge | bestätigt (2026-12-05, durch Projektplan/Nutzerauftrag) |

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Generisches SCM-Modell | Direkte `ProjectReference` des StatusServers auf `Softwareschmiede.Plugin.Contracts` | Das Modell ist bereits provider-neutral und in einer eigenständigen Vertragsassembly verortet; kein Parallelmodell und keine riskante Verschiebung |
| Zentrale Auftragsverwaltung | Neuer Namespace `Softwareschmiede.StatusServer.Scm` mit SCM-neutralem Entity/Store; GitHub bleibt ausschließlich in `Softwareschmiede.StatusServer.GitHub` | Nachweisbare Trennschicht: ein zweites SCM benötigt nur Empfang/Auth/Transformation |
| Atomare Annahme | `GitHubWebhookIngestionService` orchestriert Transformation + Rohbeleg + Auftrag in einer EF-Transaktion | Verhindert den Verlust valider Ereignisse durch „Rohbeleg gespeichert, Auftrag fehlgeschlagen“; bei Fehler 5xx und GitHub-Neuzustellung |
| Installationsidentität | Opaquer `ProviderInstallationKey` im Format `github-app/{connectionId:N}/installation/{installationId}` | Teil der Auftragsidentität, ohne dass das zentrale Modell GitHub-Typen oder FKs kennt |
| Fachliche Deduplizierung | `DeduplicationKey = ProviderInstallationKey + "/" + EventKey`, zusätzlich zur Delivery-Deduplizierung | Push- und Pull-Identität bleiben gleich; manuelle/mehrfache Neuübertragungen desselben fachlichen Ereignisses erzeugen keinen zweiten Auftrag |
| Viewer-/Berechtigungsfelder im generischen Repository | Installation als nicht-leere Viewer-Identität, generischer Login `github-app`, `CanWrite=false`, Konto `UserAccount` | Die Webhook-Payload enthält keine Viewer-/Permission-Auflösung und Nachladen ist verboten. Diese Felder sind nicht Teil von `ContentKey`/`EventKey`; die App löst Berechtigungen später wie bisher über den Plugin-Pfad erneut auf. Konservative, dokumentierte Annahme |
| Retry | `MaxAttempts=8`, Staffel 30 s/2 min/10 min/30 min + 0–3 s Jitter | Begrenzte Maximalversuchszahl ist verbindlich, der exakte Zahlenwert nicht; acht Versuche sind eine konservative, dokumentierte Implementierungskonstante |
| Retention | Endstatus-Aufträge (`Completed` und permanent `Failed`) werden 30 Tage nach ihrem Endzeitpunkt physikalisch entfernt | „Abgeschlossen“ wird als Transport-Endstatus interpretiert; bis dahin bleibt die Diagnose vollständig erhalten. Dokumentierte Interpretation des unbestimmten Begriffs |
| Reservierungsvorbereitung | `ScmWorkOrderStore.TryReserveAsync` als einzelnes atomares SQL-UPDATE mit Status-, Lease- und NextAttempt-Bedingung | Schritt 6 kann daraus direkt einen HTTP-Endpunkt bauen; keine Halbreservierung durch lesen-then-schreiben |

## Programmabläufe

### Validiertes unterstütztes Webhook wird zum persistenten Auftrag

1. `GitHubWebhookEndpoints.HandleAsync` validiert Anbindung, Header, Größe und HMAC wie bisher.
2. `GitHubWebhookIngestionService.StoreAsync` prüft zunächst die Delivery-Deduplizierung.
3. `GitHubWebhookEventTransformer.TransformAsync` liest den JSON-Payload, erkennt ausschließlich die drei unterstützten `eventType`/`action`-Paare und lädt über `GitHubAppInstallationStore.FindMappingsByRepositoryIdAsync` die zur Payload-Installation und aktuellen Anbindung passende Zuordnung.
4. Der Transformer erzeugt ein `ScmEventObservation` mit denselben Schlüsselfeldern wie der Pull-Weg: ProviderPrefix `Softwareschmiede.GitHub`, Host `github.com`, Repository-Node-Id, kanonischer Owner/Name, Referenzart/-nummer, ContentKind (`Description` oder `IssueComment`), Node-Id des Inhalts, exakter Body, `CreatedAt`, `LastEditedAt=null` und Beobachtungszeitpunkt.
5. `ScmWorkOrderStore` erzeugt daraus die neutralen Auftragsfelder einschließlich `EventKey`, `DeduplicationKey`, Repository- und Referenzdaten, `EventTimestampUtc`, `Status=Pending`, `AttemptCount=0` und JSON-serialisierter Beobachtung.
6. `GitHubWebhookIngestionService` fügt `GitHubWebhookDelivery` und — falls nicht bereits ein Auftrag mit gleichem `DeduplicationKey` existiert — `ScmWorkOrder` in derselben Transaktion ein.
7. Erst nach erfolgreichem Commit quittiert der Endpunkt mit 202.

Beteiligte Klassen/Komponenten: `GitHubWebhookEndpoints`, `IGitHubWebhookIngestionService`, `GitHubWebhookEventTransformer`, `GitHubAppInstallationStore`, `ScmWorkOrderStore`, `StatusServerDbContext`.

### Nicht unterstützte oder duplizierte Zustellung

1. Nicht unterstützte Ereignistypen/Aktionen liefern ein „nicht transformierbar/außerhalb des Umfangs“-Ergebnis.
2. Der Rohbeleg wird weiterhin durable gespeichert (Diagnose und spätere Erweiterbarkeit), aber kein SCM-Arbeitsauftrag angelegt.
3. Eine bereits bekannte `X-GitHub-Delivery` wird wie bisher als `duplicate` quittiert und erzeugt keine weitere Wirkung.
4. Eine neue Delivery desselben fachlichen Ereignisses erzeugt einen Rohbeleg, aber wegen des eindeutigen `DeduplicationKey` keinen zweiten Auftrag.

### Reservierung, Retry und Endstatus (vorbereitete Transportsemantik)

1. `TryReserveAsync` setzt einen freien und fälligen `Pending`-Auftrag oder einen abgelaufenen/eigenen `Running`-Lease atomar auf `Running`, `LeaseOwner` und `LeaseUntilUtc`.
2. `MarkCompletedAsync` beendet eine owner-gebundene Reservierung als `Completed` mit `CompletedUtc`.
3. `RecordFailureAsync` erhöht `AttemptCount`, berechnet bei verbleibenden Versuchen `NextAttemptUtc` nach der Staffel und setzt den Auftrag zurück auf `Pending`; ab der achten fehlgeschlagenen Verarbeitung wird der Auftrag dauerhaft `Failed` mit Diagnose und `FailedUtc`.
4. `CleanupRetainedAsync` entfernt Endstatus-Aufträge, deren Endzeitpunkt älter als 30 Tage ist.
5. `ScmWorkOrderRetentionBackgroundService` ruft die Aufräumung beim Start verzögert und danach periodisch auf; Fehler werden geloggt und beim nächsten Intervall erneut versucht.

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `ScmWorkOrderStatus` | Enum | Grobe Transportstatus `Pending`, `Running`, `Completed`, `Failed` |
| `ScmWorkOrder` | Datenmodellklasse | Persistenter SCM-neutraler Arbeitsauftrag inkl. Lease-, Retry-, Identitäts- und Diagnosefeldern |
| `ScmWorkOrderInput` | Record | SCM-neutrale Eingabe zur Auftragserzeugung aus einer generischen Beobachtung |
| `ScmWorkOrderStore` | Service Layer/Repository | Erzeugungsparameter, atomare Reservierung, Statusübergänge, Retry-Staffel und Retention-Bereinigung |
| `ScmWorkOrderRetentionBackgroundService` | BackgroundService | Periodische 30-Tage-Aufräumung |
| `GitHubWebhookEventTransformer` | Gateway/Transformer | GitHub-Payload → `ScmEventObservation` + neutrale Auftragsdaten |
| `GitHubWebhookTransformationResult` | Record | Transformationsergebnis bzw. „nicht unterstützt“ |
| `GitHubWebhookTransformationException` | Exception | Fachlich/technisch unvollständige unterstützte Payload oder fehlende Mapping-Zuordnung |

## Änderungen an bestehenden Klassen

### `StatusServerDbContext` (Datenbankkontext)

- **Neue DbSets:** `ScmWorkOrders`
- **Neue Konfiguration:** Required-/MaxLength-Felder, Unix-ms-Konverter, Unique-Index auf `DeduplicationKey`, Indizes für `(Status, NextAttemptUtc)`, `ProviderInstallationKey`, Endzeitpunkte und `EventKey`

### `GitHubWebhookIngestionService` (Service)

- **Geänderte Methoden:** `StoreAsync` transformiert vor dem Persistieren und speichert Rohbeleg/Auftrag in einer Transaktion; unterstützte fehlerhafte oder nicht zugeordnete Payloads führen zu einer Ausnahme vor dauerhafter Annahme.
- **Neue Abhängigkeit:** `IGitHubWebhookEventTransformer` bzw. dessen Implementierung über DI.

### `GitHubWebhookEndpoints` (Minimal-API)

- keine Routenänderung; Verhalten bei Transformationsfehlern bleibt durch den vorhandenen 5xx-Pfad abgedeckt. Keine GitHub-Payload-Verarbeitung außerhalb der GitHub-Anbindung.

### `Softwareschmiede.StatusServer.csproj`

- Projektverweis auf `src/Softwareschmiede.Plugin.Contracts`.

### `Program.cs`

- DI-Registrierung von Transformer, `ScmWorkOrderStore` und Retention-Hintergrunddienst.

## Datenbankmigrationen

| Migrationsname | Betroffene Tabellen/Spalten | Beschreibung der Änderung |
|----------------|----------------------------|---------------------------|
| `ScmWorkOrders` | neue Tabelle `ScmWorkOrders` | Alle Auftragsfelder, Unique-Index `DeduplicationKey`, Abfrageindizes für Status/Fälligkeit, Installation und Endzeitpunkt |

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| `eventType`/`action` | Nur die drei freigegebenen Paare erzeugen Aufträge; andere werden nach Rohablage ignoriert | kein Auftrag |
| Pflicht-JSON-Felder | Bei unterstütztem Typ müssen Repository, Installation, Referenz, Node-Ids, Nummer und Zeitstempel vorhanden und wohlgeformt sein | Transformationsausnahme → keine durable Annahme, 5xx |
| Repository-Mapping | Numerische Repository-Id muss zur Payload-Installation und aktuellen Anbindung gemappt sein | Transformationsausnahme → 5xx/Neuzustellung |
| `deliveryId`/`eventType` | Bisherige Längen-/Pflichtvalidierung bleibt unverändert | 400 |
| Lease-/Statusoperationen | Owner- und statusgebunden sowie atomar | keine Wirkung bei verlorenem/fremdem Lease |
| Diagnose | `LastError` wird auf ein schemaverträgliches Maximum begrenzt | keine unbeschränkten Fehlertexte |

## Konfigurationsänderungen

Keine. Retention- und Retry-Werte sind fachliche Konstanten dieses Schritts; der Retention-Dienst kann in Tests über das vorhandene Hosted-Service-Muster deaktiviert bzw. direkt getestet werden.

## Seiteneffekte und Risiken

- **Bestehende Webhook-Tests:** Das bisherige Minimal-Testpayload ist keine fachlich gültige `issues.opened`-Payload mehr; Tests werden auf realistische Payloads samt Seed-Mapping umgestellt.
- **Fehlende Mapping-Reihenfolge:** Ein fachliches Ereignis vor Erkennung der Installation wird mit 5xx beantwortet statt unvollständig gepuffert; GitHub-Neuzustellung und der periodische Installationsabgleich bilden den Wiederaufnahmeweg.
- **Viewer-/CanWrite-Unschärfe:** Bewusst konservative Platzhalter, weil kein Nachladen erlaubt ist; sie beeinflussen den Dedup-Anker nicht und werden in der App später erneut aufgelöst.
- **Mehrere Apps/Installationen:** `ProviderInstallationKey` verhindert Zusammenfassung; jede Installation erhält ihre eigene Auftragsidentität.

## Umsetzungsreihenfolge

1. **Geteiltes Modell verfügbar machen**
   - Voraussetzungen: keine neuen Pakete; `Softwareschmiede.Plugin.Contracts` existiert bereits
   - Beschreibung: Projektverweis vom StatusServer auf die Vertragsassembly ergänzen

2. **SCM-neutrales Auftragsmodell und DbContext erweitern**
   - Voraussetzungen: Schritt 1
   - Beschreibung: `ScmWorkOrderStatus`, `ScmWorkOrder`, `ScmWorkOrderInput`, DbSet/Konfiguration und EF-Migration anlegen

3. **SCM-neutralen Store mit Transportsemantik implementieren**
   - Voraussetzungen: Schritt 2
   - Beschreibung: Auftragsfabrik, Reservierung, Completion, Failure/Retry, Retention-Cleanup sowie Hintergrunddienst implementieren und in `Program.cs` registrieren

4. **GitHub-Transformation implementieren**
   - Voraussetzungen: Schritt 1; Schritt-4-Mapping ist bereits vorhanden
   - Beschreibung: JSON-Parsing, Supported-Filter, Mappingauflösung, Beobachtungserzeugung und installationsbezogene Eingangsdaten implementieren

5. **Atomic Ingestion integrieren**
   - Voraussetzungen: Schritte 2–4
   - Beschreibung: `GitHubWebhookIngestionService` um Transformation und transaktionale Rohbeleg+Auftragsablage erweitern; DI in `Program.cs` ergänzen

6. **Tests schreiben und bestehende Webhook-Tests anpassen**
   - Voraussetzungen: Schritte 1–5
   - Beschreibung: Transformer-/Store-Unit-Tests, WebApplicationFactory-HTTP-Tests, Persistenz-/Dedup-/Lease-/Retry-/Retention-Tests; bisherige Minimalpayloads realistisch machen

7. **Vollständiger Build, Formatprüfung und Tests**
   - Voraussetzungen: Schritte 1–6
   - Beschreibung: `dotnet build Softwareschmiede.slnx`, `dotnet format --verify-no-changes`, StatusServer-Tests synchron mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`; bei `src/`-Berührung zusätzlich reguläre App-Testlane

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `Transform_IssueOpened_MapsToPullConsistentObservation` | `GitHubWebhookEventTransformerTests` | Vollständiges Mapping, `ContentKey`/`EventKey` gegen unabhängig berechnete Pull-Schlüssel |
| `Transform_IssueCommentCreated_DistinguishesIssueAndPullRequest` | `GitHubWebhookEventTransformerTests` | Referenzart und IssueComment-Mapping inkl. numerischer Kommentar-Id/Fragment-URL |
| `Transform_PullRequestOpened_MapsDescription` | `GitHubWebhookEventTransformerTests` | PR-Beschreibung als `Description` mit PullRequest-Referenz |
| `Transform_UnsupportedAction_ReturnsNotSupported` | `GitHubWebhookEventTransformerTests` | Kein Auftrag für `edited`/`reopened`/`synchronize` u. a. |
| `Transform_MissingInstallationMapping_Throws` | `GitHubWebhookEventTransformerTests` | Fehler statt unvollständiger Auftragsidentität |
| `Store_ThreeSupportedEvents_CreatePendingWorkOrders` | `GitHubWebhookWorkOrderEndpointTests` | realer HTTP-POST → SQLite-Persistenz, alle Mindestfelder für die drei Ereignisse |
| `Store_DuplicateDeliveryAndLogicalRedelivery_DoNotDuplicateWorkOrder` | `GitHubWebhookWorkOrderEndpointTests` | Delivery- und fachliche Deduplizierung |
| `Store_OverlappingRepositories_CreateSeparateInstallationKeys` | `GitHubWebhookWorkOrderEndpointTests` | keine instanzübergreifende Zusammenfassung |
| `Store_MissingMapping_ReturnsServerErrorWithoutDurableEffect` | `GitHubWebhookWorkOrderEndpointTests` | atomic all-or-nothing |
| `WorkOrders_SurviveServerRestart` | `GitHubWebhookWorkOrderEndpointTests` | Neustart-Persistenz ohne verbundene Softwareschmiede |
| `TryReserveAsync_ClaimsAtomicallyAndHonorsLease` | `ScmWorkOrderStoreTests` | erste Reservierung gewinnt, fremde/aktive Lease verliert, abgelaufene Lease kann übernommen werden |
| `RecordFailureAsync_UsesRetryScheduleAndFailsPermanentlyAtMaxAttempts` | `ScmWorkOrderStoreTests` | Staffel/Jitter-Grenzen, Statusrückfall und Endfailure mit Diagnose |
| `CleanupRetainedAsync_RemovesTerminalOrdersOlderThanThirtyDays` | `ScmWorkOrderStoreTests` | 30-Tage-Retention, jüngere/offene bleiben erhalten |
| `EventJson_RoundTripsGenericScmObservation` | `ScmWorkOrderStoreTests` | kein GitHub-spezifisches Nachladen für Weiterverarbeitung nötig |
| `CentralWorkOrderModel_HasNoGitHubDependency` | `ScmWorkOrderArchitectureTests` | Trennschicht: zentrale Entität/Store arbeiten ausschließlich mit generischen SCM-Daten und ohne GitHub-Typen/-Namen |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `GitHubWebhookEndpointTests` | Realistische Payloads und Seed-Mapping für unterstützte `issues.opened`-Zustellungen; unveränderte Prüfung von Signatur/Headern/Duplikaten/Persistenz |
| `GitHubInstallationWebhookEndpointTests` | voraussichtlich unverändert, da `installation`-Ereignisse nicht transformiert werden; Regression prüfen |

### E2E-Tests (primärer Funktionsnachweis)

Diese Anforderung enthält keinen Endanwender-UI-Fluss. Der primäre Funktionsnachweis ist dennoch ein realer System-E2E-Test über HTTP und SQLite: signierter POST vom externen GitHub-Webhooksimulator (`HttpClient`) bis zur persistent sichtbaren Auftragszeile und deserialisierbaren generischen Beobachtung. Das ist keine Komponentenersetzung, sondern der tatsächliche öffentliche Auslöser mit realer Persistenz.

| Priorität | Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium | Warum E2E nötig ist |
|-----------|----------|------------------------|-------------------------------|-------------------|
| Pflicht | Happy Path: valides signiertes `issues.opened` erzeugt genau einen `Pending`-Auftrag | `GitHubWebhookWorkOrderEndpointTests` | Auftragserzeugung, Mindestfelder, generisches Modell | Nur so sind Signaturweg, Transformation, EF-Mapping und Persistenz zusammen nachgewiesen |
| Pflicht | `issue_comment.created` auf PR und `pull_request.opened` erzeugen Aufträge mit konsistenten Schlüsseln | `GitHubWebhookWorkOrderEndpointTests` | drei unterstützte Typen, EventKey-Konsistenz | Externer Auslöser bis sichtbarer Persistenzwirkung |
| Pflicht | Neustart ohne Softwareschmiede-Verbundenheit erhält Auftrag | `GitHubWebhookWorkOrderEndpointTests` | Ausfallsicherheit | erfordert zwei reale Serverinstanzen auf derselben SQLite-DB |

Keine bestehenden E2E-Tests müssen angepasst werden.

## Akzeptanzszenarien

| # | Szenario | Auslöser | Ausgangszustand | Schritte | Sichtbare Wirkung | Nachweis |
|---|----------|----------|------------------|----------|-------------------|----------|
| 1 | Happy Path Issue | Externer signierter Webhook-POST | Anbindung und Installation↔Repository-Mapping vorhanden; keine Softwareschmiede verbunden | HMAC validieren → transformieren → Rohbeleg+Auftrag atomar speichern | Eine `ScmWorkOrders`-Zeile `Pending` mit generischem `ScmEventObservation`, installationsbezogener Identität und erwartetem `EventKey` | HTTP/SQLite-Integrationstest |
| 2 | Kommentar auf Pull Request | Signierter `issue_comment.created`-POST | Mapping vorhanden | Payload-Typ an `issue.pull_request` erkennen → Referenzart PR → Auftrag speichern | Auftrag mit `ScmReferenceKind.PullRequest`, `ScmContentKind.IssueComment` und kommentarspezifischem `ContentKey` | Transformer- und HTTP-Test |
| 3 | Fehlende Installation | Signierter POST | Repository-Mapping fehlt noch | Transformation schlägt fehl → keine durable Annahme → 5xx | Weder Rohbeleg noch Auftrag; GitHub kann nach späterer Mapping-Erkennung erneut zustellen | HTTP-Test |
| 4 | Wiederholte Zustellung | Zwei POSTs mit gleicher Delivery bzw. zwei Deliveries desselben fachlichen Ereignisses | Erstzustellung erfolgreich | Dedup prüft DeliveryId/DeduplicationKey | Nur eine Rohzeile je Delivery und genau ein Auftrag | HTTP-Test |
| 5 | Neustart/Ausfall | Server wird nach Annahme neu gestartet | Keine Softwareschmiede je verbunden | zweite Serverinstanz liest dieselbe SQLite-DB | Auftrag ist weiterhin `Pending` und vollständig deserialisierbar | Neustarttest |
| 6 | Retry/Retention | direkte Store-Verarbeitung | Auftrag reserviert | Fehler melden, MaxAttempts erreichen, Endzeitpunkt älter als 30 Tage setzen | gestuftes `NextAttemptUtc`, danach dauerhaft `Failed` mit Diagnose; alte Endstatusaufträge werden entfernt | Store-Tests |

## Offene Punkte

Keine.
