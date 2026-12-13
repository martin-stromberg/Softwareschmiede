# Abnahmeprüfung – Entwicklungsschritt 2

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- Keine.

## Hinweise

Prüfmaßstab: `git diff` des Schritt-Branches gegen den Projekt-Basisbranch, die verbindlichen Inventory-Dateien `inventory/github-event-mapping.md` und `inventory/app-contract-decisions.md` sowie die Akzeptanzkriterien aus `project-plan.md` (Schritt 2, Zeilen 85–109). Eigene Test-/Build-Ausführung war untersagt (laufender Orchestrierer-Testlauf); die Testaussagen beruhen auf codebasierter Prüfung der Testinhalte plus den Lifecycle-Nachweisen in `test-results.md` (StatusServer 281/281, Integration 464/464, stabile Lane 3243/0 Fehler, fokussierter E2E grün), die der Orchestrierer unabhängig bestätigt hat.

### Akzeptanzkriterium 1: Testnachweis aller 13 Ereignistypen bis in die App — erfüllt

- `server/Softwareschmiede.StatusServer.Tests/GitHub/GitHubWebhookExtendedEndpointTests.cs` (`AllLogicalEventTypesReachAppPullContractWithVariantsAndDurablePayloads`, ab Zeile 84) sendet alle 24 Webhook-/Variantenkombinationen als signierte HTTP-Webhooks durch den produktiven Endpunkt und liest sie über den produktiven App-Pullclient `ScmWorkOrderPullClient` zurück; alle 13 `kind`-Werte, alle `commentForm`-/`merged`-/`closeReason`-/`conclusion`-Varianten sowie Sender-Node-ID, `default_branch`, `installation.id`, Rohpayload und SHA-256 werden kollektiv belegt.
- Typ 4: `GitHubWebhookEventTransformerExpandedTests.cs` `PullRequestCommentFormsAreNormalizedWithDistinctCommentForm` (Zeilen 18–41) belegt alle drei technischen Formen mit den verbindlich korrekten Werten `issueComment`/`reviewComment`/`review` (Transformer: `GitHubWebhookEventTransformer.cs` Zeilen 238–343) sowie die Nicht-Behandlung leerer Review-Bodies (`IsSupported` Zeilen 134–140; leerer Body → `IsSupported=false`).
- Typ 9: `CloseAndReopenEventsCarryRequiredDiscriminators` (Zeilen 73–95) belegt `merged=true` (mit `MergedAt`/`MergeCommitSha`) und `merged=false` mit unterscheidbaren EventKeys (`closed-merged`/`closed-unmerged`, Transformer Zeilen 290–293).
- Typ 11: `DependabotOpenedVariantsCarrySecurityContract` (Theory `created`/`reintroduced`/`auto_reopened`, Zeilen 99–124). Die Wiedereröffnungsklasse ist über das im Mindestdatenvertrag verbindlich transportierte rohe `eventType` (`dependabot_alert.reintroduced`/`auto_reopened` vs. `created`) unterscheidbar — das ist die im Inventory selbst designierte Unterscheidungsmarke („rohes eventType plus normalisierten kind“); es gibt keinen separaten Diskriminator, was der Vertragsliste (`commentForm`, `merged`, `closeReason`, `alertClass`, `conclusion`) entspricht. Grenzwertige, aber vertragskonforme Auslegung.
- Typ 12: `DependabotCloseVariantsCarryDistinctCloseReason` (Theory alle vier Aktionen, Zeilen 128–150) inkl. `dismissed_reason`/`dismissed_comment`/`dismissed_by` im Security-Kontext.
- Typ 13: `WorkflowRunFailureConclusionsCarryWorkflowContract` (Theory alle vier Conclusions, Zeilen 154–181); `run_attempt` ist Teil des EventKeys (`github/workflow-run/<repo>/<runId>/<attempt>/<conclusion>`, Transformer Zeile 396) und im Endpointtest als `/987654321/3/` belegt.

### Akzeptanzkriterium 2: Mindestdatenvertrag je Ereignisart testbelegt — erfüllt

- Gemeinsame Pflichtfelder werden in der Test-Hilfsmethode `TransformAsync` (Zeilen 216–245) für jedes transformierte Ereignis erzwungen: `EventContractVersion=2`, `DeliveryId`, `EventKey`-Konsistenz, Repository `node_id`/numerische ID/`full_name`/`default_branch`/Owner mit Node-ID+Type, `InstallationId`, `sender` Node-ID+NumericId, Rohpayload, 64-stelliger SHA-256, Trunkierungsflag.
- PR-Kontext `head/base.ref`+`sha`, `draft`, `merged`, `merge_commit_sha`: `ReadPullRequestContext` (Transformer Zeilen 514–529), belegt u. a. in Zeilen 36–39 und 90–91 der Expanded-Tests.
- Security: `ghsa_id`, `cve_id`, `severity`, `summary`, Paket-Ökosystem/-Name, `manifest_path`, `vulnerable_version_range`, `first_patched_version` (als Objekt-`identifier` oder String, Zeilen 555–562) — vollständig in Zeilen 115–123 belegt.
- Workflow: `head_branch`, `head_sha`, auslösendes `event`, `run_number`, `run_attempt`, `previous_attempt_url`, `pull_requests[]` — Zeilen 172–180 belegt.
- `ServerSequence` ist im Vertrag vorgesehen (`ScmEvents.cs`), aber bewusst `null` — monotone Serversequenz ist ausdrücklich Schritt 3; im Schritt-2-Akzeptanzkriterium nicht gefordert.

### Akzeptanzkriterium 3: Migrationsdiagnose mit FlaUI-E2E und Screenshots — erfüllt

- Serverseitige Verifikation: `GitHubAppMigrationDiagnosticsService.cs` kombiniert Live-App-Metadaten (`GET /app` über `GitHubAppInstallationApiClient`, Berechtigungsschlüssel korrekt `vulnerability_alerts` für Dependabot) mit tatsächlich beobachteten Webhook-Zustellungen; ein beobachtetes Ereignis gilt als empirischer Zustellnachweis (Zeilen 103–114).
- Admin-Endpunkt `GET /api/admin/github-apps/migration` (`GitHubAppAdminEndpoints.cs`); `GitHubAppMigrationDiagnosticsApiTests.cs` belegt: nicht migrierte App benennt konkret „Repository-Berechtigung Actions (read)“ und „Webhook-Abonnement Workflow runs“, migrierte App meldet `requiresMigration=false`, beobachtete Zustellung zählt als Beleg, keine Geheimnisse (Private Key/Webhook Secret) in der Antwort.
- UI: `SettingsView.xaml` (Ereignis-Migration-Abschnitt mit je-Ereignis-Status, Fehlende-Anforderungen-Text, nummerierter manueller Anleitung), `SettingsViewModel.RefreshGitHubAppMigrationDiagnosticsAsync` mit verständlichen Zusammenfassungen und Fehlerzuständen; ViewModel-Tests in `SettingsViewModelGitHubAppSetupTests.cs` und `GitHubAppAdminClientTests.cs` vorhanden.
- FlaUI-E2E: konsolidiert in der bestehenden Methode `General_BaseAndSettings_E2E` (`E2E_RemoteStatusSettings.cs` ab Zeile 126) — beide Konstellationen (nicht migriert → migriert) im selben App-Lifecycle ohne zusätzliche Testmethode, mit konkreten Assertions auf Berechtigungs-/Subscription-Namen und Sichtbarkeit der manuellen Anleitung. Screenshots `artifacts/e2e-screenshots/github-app-migration-unmigrated.png`, `github-app-migration-migrated.png`, `scm-observation-mode-github-app-warning.png` existieren mit realem Inhalt (je ~80 KB).
- Einrichtungsdokumentation `docs/help/einstellungen/github-app-einrichten.md` aktualisiert (Zielkonfiguration mit allen Berechtigungen/Subscriptions, Migrationsprüfung, `Checks` explizit nicht erforderlich).

### Akzeptanzkriterium 4: Vertragliche Versionierung und Mischstände — erfüllt

- `ScmNormalizedEventContractVersion.Current = 2` (`ScmEvents.cs` Zeilen 49–55); das normalisierte Ereignis ist rein additiv am bisherigen `ScmEventObservation`-Vertrag (optionales `NormalizedEvent`-Feld).
- Neue App gegen alten Vertrag: `ScmEventWireCompatibilityTests.Observation_LegacyJsonWithoutNormalizedEvent_Deserializes` — altes JSON ohne `normalizedEvent` bleibt lesbar.
- Alte App gegen neue Serverantwort: `Observation_LegacyShape_IgnoresAdditiveNormalizedEvent` — die alte DTO-Form ignoriert das additive Feld fehlerfrei.
- Alter Client gegen neuen Server: serverseitiger Legacy-Filter in `ScmWorkOrderStore.ListAvailableCoreAsync` liefert ohne `eventContractVersion>=2` nur die drei bisherigen Kombinationen; belegt in `ExtendedWebhookReachesAppPullClientWhileLegacyFilteredViewStaysCompatible` (Legacy-Abruf sieht `workflow_run.completed` nicht).
- Unbekannte/erweiterte Ereignisarten werden freigegeben statt als Fehler behandelt: `ScmWorkOrderEventIngestionService.cs` Zeilen 51–60, testbelegt in `ScmWorkOrderEventIngestionServiceTests.IngestAsync_ShouldReleaseNonLegacyEventTypesWithoutError` inklusive eines künftigen unbekannten Typs (`future_provider_event.unknown`) ohne Providerzugriff und ohne `ScmIncomingEvent`-Schreibung.

### Akzeptanzkriterium 5: Durable Rohpayloads und 256-KiB-Trunkierung — erfüllt

- `GitHubWebhookIngestionService.StoreAsync` legt jede signaturvalidierte Zustellung (auch nicht transformierbare wie `check_run`) durable ab; Trunkierung über `GitHubWebhookPayloadLimits.TruncateForStorage`, Hash stets über die vollständige Originalpayload vor der Trunkierung (`CreateOriginalSha256(rawPayload)`), Flag `RawPayloadTruncated` — identisch im normalisierten Transport (Transformer Zeilen 93–98).
- Endpointtest `OversizeWebhookPayloadIsStoredAndTransportedTruncatedWithOriginalHash` belegt: durable Payload exakt 256 KiB, Flag gesetzt, Hash identisch mit dem Original-Hash, transportierte Textform ≤ 256 KiB.
- UTF-8-Sicherheit: `TruncateForStorage` schneidet an der letzten vollständigen Zeichengrenze (`FindUtf8PrefixLength`, Zeilen 38–58); Unit-Test `PayloadTruncationEndsAtUtf8CharacterBoundary` belegt Grenzeinhaltung der Textform und Abwesenheit von Ersatzzeichen (U+FFFD).

### Akzeptanzkriterium 6: check_run/check_suite ohne normalisierte Ereignisse — erfüllt

- `IsSupported` (Transformer Zeilen 124–152) kennt beide Typen nicht; `CheckEventsRemainUnsupported` (Transformer-Ebene) und `CheckEventsAreStoredRawOnly` (Endpoint-Ebene: Rohbeleg durable, keine WorkOrder) testbelegt. Dependabot ist die einzige v1-`alertClass` (`DependabotAlertClass = "dependabot"`, einziger alertClass-Setzer). Kein Scope Creep erkennbar.

### Akzeptanzkriterium 7: Klassischer Pfad unverändert — erfüllt

- `ScmWorkOrderEventIngestionService.cs`: ausschließlich additive Vorschaltprüfung, die nicht-klassische `EventType`s (die es vor diesem Schritt serverseitig nie gab) als `NotApplicable` freigibt; die drei klassischen Kombinationen durchlaufen den unveränderten Codepfad.
- Textuelle Legacy-Ereignisse behalten exakt den bisherigen `EventKey` (`ContentKey/Revision/BodyHash`), weil der normalisierte Schlüssel aus der Legacy-Beobachtungsidentität berechnet wird (Transformer `CreateTextualTransformation` Zeile 446) — Dedup-/Pull-Kompatibilität mit Bestandsaufträgen bleibt erhalten; `ScmWorkOrderStore.CreateDeduplicationKey` verzweigt nur für den neuen `State`-ContentKind.
- `ScmWorkOrderPullClient.cs`: einzige Änderung ist der additive Query-Parameter `eventContractVersion=2`.
- Enum-Erweiterungen (`ScmReferenceKind`, `ScmContentKind`) nur am Ende angehängt — numerisch persistierte Altbestände bleiben gültig.
- Änderungen an Bestandstests sind minimal und nicht schwächend (`ScmWorkOrderPullEndpointTests_PullAndClaim.cs`: Abrufe deklarieren jetzt `eventContractVersion=2`; Fakes/Testbasen rein additive Interface-Erweiterungen).
- Bestandstestgrün ist nicht eigenständig wiederholt (untersagt), aber durch Lifecycle-Nachweise und Orchestrierer-Verifikation gedeckt; der dokumentierte `General_DatabasePathSwitch_E2E`-Fehlschlag ist vom Orchestrierer als lastinduzierte Flakiness bestätigt.

### EF-Migration

`20261213003351_GitHubWebhookPayloadTruncation` fügt ausschließlich die Spalte `RawPayloadTruncated` (bool, nicht null, Default `false`) hinzu — additiv, keine Datenzerstörung; Bestandszeilen erhalten semantisch korrekt `false` (ihre Payloads sind unverkürzt). Für Bestandsinstallationen sicher.

### Weitere Beobachtungen (keine Abweichungen, aber transparent festgehalten)

1. **`issues.opened` mit `issue.pull_request`-Schlüssel** löst im Transformer eine `GitHubWebhookTransformationException` aus (Zeilen 209–210) statt still als Nicht-Ereignis verworfen zu werden — Folge wäre 5xx mit GitHub-Retry statt stiller Annahme. Da GitHub für Pull Requests real niemals `issues`-Webhooks sendet, ist die Konstellation praktisch nicht erreichbar; die Vorgabe „gelten nicht als Issue-Ereignis“ ist im Ergebnis eingehalten (es entsteht kein Issue-Ereignis). Verbesserungswürdig, aber kein Vertragsbruch.
2. **Re-Claim-Churn erweiterter Aufträge:** Eine v2-deklarierende App nimmt erweiterte Aufträge an, gibt sie als `NotApplicable` frei, und der Server stellt sie ohne Backoff sofort wieder bereit (`ReleaseAsync` setzt direkt auf `Pending`). Bis zur smarten Orchestrierung (Schritt 4+) entsteht so ein zyklischer Claim/Release-Umlauf je Poll-Intervall — ohne Fehlereskalation und ohne Fortschrittsschleife im Pull-Dienst. Diese Semantik ist in `review-code.md` explizit als bewusste Schritt-2-Entscheidung dokumentiert und entspricht der Anforderung „sauber freigeben“.
3. **Lifecycle-Dokumentationsfehler:** `review.md` nennt für die PR-Kommentarformen die Werte „inlineReviewComment“/„reviewSummary“ — tatsächlich implementiert und verbindlich korrekt sind `reviewComment`/`review` (Code und Tests stimmen mit dem Inventory überein). Reiner Dokumentationsfehler im Lifecycle-Artefakt, nicht im Produkt.
4. Keine scope-fremden Änderungen im Diff festgestellt; alle 39 Nicht-Dokumentationsdateien gehören zum Schrittgegenstand (Server, Verträge, App-Ingestion/Pullclient, Einstellungs-UI, Tests).
