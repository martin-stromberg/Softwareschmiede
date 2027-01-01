# 2. Bestehender Inbox-Abruf / Polling – Ist-Stand

## Überblick

Die Softwareschmiede kennt heute **ausschließlich Pull/Polling**; es gibt keinerlei
Push-/Webhook-Eingang. Zentrale Komponente:

`src/Softwareschmiede/Application/Services/ScmEventMonitoringService.cs` (411 Zeilen)
— ein `PeriodicBackgroundService` mit `ScmEventOptions.PollInterval` = **60 s**
(`src/Softwareschmiede/Application/Services/ScmEventOptions.cs` Z. 8).

Laufzeit-Schalter: `AppSettingService.GetScmMonitoringEnabledAsync` (Key
`scm.monitoring.enabled`, Default true) — bei deaktivierter Überwachung wird der
Durchlauf komplett übersprungen (ScmEventMonitoringService.cs ca. Z. 45–55).

## Beobachtungswege (drei Quellen pro Zyklus)

1. **Verknüpfte Referenzen**: Issues/PRs, die einer lokalen Aufgabe (`WorkItem`)
   zugeordnet sind (`LinkedReference`, ca. Z. 60–85).
2. **Repository-weite Enumeration**: `IScmEventSource.EnumerateReferencesAsync` listet
   offene (und seit `sinceUtc` aktive) Issues/PRs aller aktiven Projekt-Repositories.
3. **Notifications-Inbox** (nur im Kontomodus `SeparateAccount`):
   `IScmNotificationSource.EnumerateNotificationsAsync(host, sinceUtc)` liefert rohe
   Inbox-Einträge (`ScmNotification` mit `ThreadId`, `RepositoryNodeId`, `Reason`);
   `mention` und `assign` sind die auslösenden Reasons
   (`src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs` —
   `ScmNotification.MentionReason`/`AssignReason`). Die Zuordnung erfolgt über
   Repository-Node-IDs, nicht über geratene Aliase.

Kontomodi: `ScmAccountMode` (`src/Softwareschmiede.Plugin.Contracts/Domain/Enums/ScmAccountMode.cs`)
mit den Werten `UserAccount`/`SeparateAccount` — Einstellungsschlüssel
`scm.monitoring.accountmode` (`AppSettingService.ScmAccountModeKey`, Z. 118).

## Datenmodelle

- Abrufanfrage/-ergebnis: `ScmEventReadRequest`, `ScmEventBatch`, `ScmEventObservation`
  in `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs`.
  `ScmEventObservation` trägt u. a. `RemoteNodeId`, `CreatedAt`/`UpdatedAt`/`LastEditedAt`,
  Autor/Editor (Id+Login), `Body`, `Url`, `ViewerReactions` und optionalen
  `ScmEventTrigger` (serialisierte Auslöseherkunft; `null` = Texttrigger).
  Zwei Schlüsselbegriffe:
  - `ContentKey` — stabiler, versionsunabhängiger Schlüssel eines Texts
    (`provider/host/repoId/kind/number/contentKind/nodeId`).
  - `EventKey` — Dedup-Schlüssel einer beobachteten **Version**:
    `ContentKey/Revision/BodyHash` (SHA-256 des UTF-8-Texts).
- Inhaltsarten: `ScmContentKind` = `Description | IssueComment | ReviewComment |
  PullRequestReview`; Referenzarten `ScmReferenceKind` = `Issue | PullRequest`.

## Deduplizierung und Persistenz

- `ScmContentSnapshot` (`src/Softwareschmiede/Domain/Entities/ScmContentSnapshot.cs`):
  letzter bekannter Stand je `ContentKey` (`BodyHash`, `Revision`, Diagnose) —
  Grundlage der Versions-Dedup.
- `ScmObservationCheckpoint` (`src/Softwareschmiede/Domain/Entities/ScmObservationCheckpoint.cs`):
  Watermark (`WatermarkUtc`) je Quelle (`SourceKey`), Fehlerzähler, `NextAttemptUtc`
  für Backoff, Fehlerdiagnosen.
- Atomare Aufnahme: `ScmEventStore.AcceptBatchAsync`
  (`src/Softwareschmiede/Application/Services/ScmEventStore.cs` ca. Z. 66–160) speichert
  Beobachtungen + Checkpoint in **einer Transaktion**; neue Versionen werden als
  `ScmIncomingEvent` (Status `Aufgenommen`) angelegt, unveränderte Versionen erzeugen
  kein Ereignis. Bereits reagierte Kommentare (`ViewerReactions`) werden als
  instanzübergreifende Duplikaterkennung verwendet
  (`ScmEventValidationService.AlreadyReactedRejection`).
- Aufgabenlose/mehrdeutige Referenzen erhalten Diagnosen am Snapshot/Checkpoint statt
  Ereignissen (`UnassignedDiagnostic`, `AmbiguousAssignmentDiagnostic`,
  `InboxDiscardDiagnosticPrefix` — ScmEventStore.cs Z. 22–35).

## Ereignisvalidierung

`src/Softwareschmiede/Application/Services/ScmEventValidationService.cs` (143 Zeilen):
prüft Trigger (Keyword `$Softwareschmiede` im Benutzerkonto-Modus bzw. frei stehende
Erwähnung des Kontos im Separates-Konto-Modus), Akteursvertrauen (Repository-Owner,
`github-actions[bot]`), Assign-Auslöser (Zuweisender-Kreis, leere Beschreibung).
Einstellungen: `scm.trigger.keyword`, `scm.delay.keyword` (Verzögerungsdirektive).

## Fehler- und Backoff-Modell

- Typisierte Providerfehler `ScmProviderException` mit `ScmProviderFailureKind`
  (`Authentication | Permission | RateLimit | Temporary | Permanent`) sowie
  `RetryAfterUtc` und `OutcomeUncertain` (ScmEvents.cs, Ende).
- Retry-Staffel in `ScmEventStore.RetryAt` (ScmEventStore.cs ca. Z. 45):
  30 s / 120 s / 600 s / 1800 s + Jitter bis 3 s.
- Sicherheitsabstand beim GitHub-`since`-Filter: 2 h
  (`GitHubPlugin.Events.cs` ca. Z. 37, `SinceSafetyMargin`), weil GitHub Zeitpunkte in
  der US-Zeitumstellungsstunde verschoben vergleicht.
- Rate-Limit-Gates pro (Client, Host, Budgettyp) im Plugin
  (`GitHubPlugin.Events.cs` ca. Z. 20–30).

## GitHub-seitige Umsetzung des Inbox-Abrufs

`plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.Events.cs`:
- `EnumerateNotificationsAsync` (ca. Z. 271–299): REST `GET notifications?all=true&
  participating=true&per_page=100` mit Pagination.
- Textstände überwiegend per **GraphQL** (eine Abfrage für Viewer+Repo+Permission,
  REST als Fallback), Feldzug `TextFields` (Z. 31) inkl. `reactionGroups { content
  viewerHasReacted }`.
- Auflösungscache `_resolutionCache` mit TTL, damit zyklische Auflösungen keinen
  Transport-Call erzeugen.

## Auslösung heute (die zwei bestehenden Mechanismen des Issues)

1. Keyword im Beschreibungstext/Kommentar (`$Softwareschmiede`, konfigurierbar) —
   `ScmEventValidationService`.
2. Erwähnung/Zuweisung eines überwachten Kontos mit anschließendem Inbox-Abruf —
   `IScmNotificationSource`-Weg im Modus `SeparateAccount`.
