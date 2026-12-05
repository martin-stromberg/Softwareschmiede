# Abnahmeprüfung – Entwicklungsschritt 5

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

- [ ] Keine Abweichungen festgestellt.

## Hinweise

### Prüfnachweise

**Build/Tests (selbst ausgeführt, synchron, keine Hintergrundausführung):**
- `dotnet build Softwareschmiede.slnx` — erfolgreich, 0 Warnungen, 0 Fehler.
- `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj` — **237/237 bestanden, 0 Fehler, 0 übersprungen**.

### Schlüsselkonsistenz Push vs. Pull (kritischster Prüfpunkt) — im Detail

Verifiziert durch Feld-für-Feld-Vergleich der Schlüsseleingangswerte. Da beide Wege denselben
Record `ScmEventObservation` verwenden, sind `ContentKey`/`EventKey`-Berechnung
(`src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs:64-70`) identisch —
die Konsistenzfrage reduziert sich auf die Eingangsfelder:

| Schlüsselbestandteil | Pull-Weg (`plugins/Softwareschmiede.Plugin.GitHub/GitHubPlugin.Events.cs`) | Push-Weg (`server/.../GitHubWebhookEventTransformer.cs`) | Konsistent |
|---|---|---|---|
| ProviderPrefix | `PluginPrefix` = `"Softwareschmiede.GitHub"` (GitHubPlugin.cs:54) | Konstante `"Softwareschmiede.GitHub"` (Z. 16) | ja |
| Host | validierter Repository-Host (`github.com`); im Key ohnehin lowercased | hartkodiert `"github.com"` (Z. 15) | ja (Einschränkung s. u.) |
| RepositoryId | `node_id` des Repos (ResolveEventRepositoryRestAsync, Z. 123) | `repository.node_id` des Payloads (Z. 72) | ja — GitHub-REST-`node_id` ist die GraphQL-Node-ID |
| Kind/Number | Issue/PullRequest + Nummer | korrekte Abbildung inkl. PR-Erkennung bei `issue_comment` über `issue.pull_request` (Z. 113-115) | ja — Pull-Weg liest PR-Kommentare ebenfalls unter `issues/{nr}/comments` mit ReferenceKind PullRequest (Events.cs:197) |
| ContentKind | Description für Issue-/PR-Text, IssueComment für Kommentare | identische Abbildung (Z. 94-121) | ja |
| RemoteNodeId | GraphQL-`id` des Textobjekts (AddObservation: `Required(node, "id")`); Kommentare werden im Pull-Weg per GraphQL über die REST-`node_id` nachgeladen, also identischer Wert | `node_id` des Inhaltsobjekts aus dem Payload (Z. 146) | ja |
| Revision (`LastEditedAt ?? CreatedAt`) | `lastEditedAt` aus GraphQL — bei uneditiertem Neuinhalt `null` → Revision = CreatedAt | `LastEditedAt: null` — für die drei Erzeugungsereignisse (`opened`/`created`) ist der Inhalt per Definition neu und uneditiert → Revision = CreatedAt | ja für dieselbe Inhaltsversion |
| BodyHash | SHA-256 über GraphQL-`body` | SHA-256 über Payload-`body` | konstruktionsbedingt gleich, sofern GitHub denselben gespeicherten Text ausliefert (s. Restrisiko) |
| Zeitstempel | GraphQL `createdAt`/`updatedAt` (ISO-8601, Sekundenpräzision) | Payload `created_at`/`updated_at`, UTC-normalisiert (Z. 214-219) | ja — gleiche serverseitige Instants |

**Konkretes Beispiel (durchgespielt):** Issue #17, neu erstellt, uneditiert, Body „Zeile1\r\nZeile2":
- Pull: `ContentKey` = `softwareschmiede.github/github.com/R_kw…/Issue/17/Description/I_kw…`, Revision = CreatedAt, Hash über den gespeicherten Body.
- Push: identischer `ContentKey` (gleiche Node-IDs, gleiche Konstanten), identische Revision, identischer Body — **gleicher `EventKey`**.
Zusätzlich existiert ein Test (`GitHubWebhookEventTransformerTests.TransformIssueOpenedMapsToPullConsistentObservation`, Z. 19-75), der den EventKey gegen ein unabhängig konstruiertes Referenz-Observation-Objekt prüft.

**Restrisiko (kein Verstoß, aber in Schritt 9 empirisch zu verifizieren):** Weder Pull- noch
Push-Weg normalisieren Zeilenenden. Nach aktuellem Kenntnisstand (u. a. GitHub-Mitarbeiter-Aussage
in actions/runner#1462) speichert GitHub den Body, wie eingereicht (Web-UI typischerweise mit
`\r\n`), und liefern sowohl Webhook-Payload als auch GraphQL/REST denselben gespeicherten Text —
dann stimmen die Hashes überein. Sollte GitHub die Serialisierung zwischen Webhook-Payload und
GraphQL-`body` dennoch unterschiedlich normalisieren, würden mehrzeilige Inhalte unterschiedliche
`BodyHash`/EventKey-Werte erzeugen und die Push/Pull-Deduplizierung in Schritt 9 für diese Inhalte
nicht greifen. Eine Normalisierung (z. B. CRLF→LF vor der Schlüsselbildung) wäre die robuste
Absicherung und sollte in Schritt 9 mit einem realen mehrzeiligen Beispiel verifiziert werden.

**Bewusst korrekte Versionssemantik:** Wird ein Inhalt zwischen Ereignis und Pull-Beobachtung
editiert, erzeugen beide Wege unterschiedliche EventKeys — das ist kein Dedup-Versagen, sondern
die geforderte versionsbewusste Abbildung (unterschiedliche Inhaltsversionen sind unterschiedliche
Aufträge).

### Weitere Akzeptanzkriterien — Einzelprüfung

- **Genau ein persistenter Auftrag je Ereignis im Status Pending mit Mindestfeldern:** erfüllt.
  `ScmWorkOrder` enthält Id (Guid), ScmType, Repository-Identifikation inkl. App-Instanz
  (`ProviderInstallationKey` = `github-app/{connectionId}/installation/{installationId}`),
  EventType, Referenz (Kind/Number/NodeId/Url), EventTimestampUtc, Status, EventJson
  (`ScmWorkOrderStore.CreatePendingEntity`, Z. 68-104). Dedup über Unique-Index auf
  `DeduplicationKey` (StatusServerDbContext, `HasIndex(o => o.DeduplicationKey).IsUnique()`)
  verhindert Doppelanlage bei Mehrfachzustellung; der Rohbeleg bleibt dennoch durable.
- **Generisches Modell, kein GitHub-Payload nötig:** erfüllt — `EventJson` ist die vollständige
  serialisierte `ScmEventObservation` (inkl. Body); die Verarbeitung benötigt keinen Roh-Payload.
- **4-Status-Transportsemantik:** erfüllt — `ScmWorkOrderStatus` kennt exakt
  Pending/Running/Completed/Failed, keine Spiegelung feiner App-Zustände.
- **Retry-Staffel + Maximalversuche + Failed mit Diagnose:** erfüllt — `RetryDelay` =
  30 s/2 min/10 min/30 min + Jitter 0-3000 ms (`ScmWorkOrderStore.cs:53-63`), `MaxAttempts = 8`,
  danach dauerhaft `Failed` mit gekürzter Diagnose in `LastError` (max. 4000 Zeichen) und
  `FailedUtc` (Z. 182-214).
- **30-Tage-Retention:** erfüllt — `TerminalRetention = 30 Tage`, `CleanupRetainedAsync` entfernt
  nur Endstatus-Aufträge nach Ablauf; `ScmWorkOrderRetentionBackgroundService` (alle 12 h,
  in `Program.cs` registriert).
- **Per-App-Instanz-Identifikation:** erfüllt — Installationsidentität ist Teil des
  DeduplicationKey; keine instanzübergreifende Zusammenfassung.
- **Nur die 3 Ereignistypen:** erfüllt — Switch in Z. 59-65, alles andere → `Unsupported`
  (Rohablage durable, kein Auftrag).
- **Kein Nachladen:** erfüllt — der Transformer hat keinerlei HTTP-/API-Abhängigkeit, arbeitet
  ausschließlich auf Payload + Installationszuordnung.
- **Atomare Lease-Reservierung instanzübergreifend:** erfüllt — einzelnes parametrisiertes
  UPDATE mit Fälligkeits-/Lease-Bedingungen (`TryReserveAsync`, Z. 124-147), `rows == 1`
  entscheidet; Lease-Übernahme nach Ablauf durch fremde Instanzen abgedeckt; Endmeldungen
  owner-gebunden (`MarkCompletedAsync`/`RecordFailureAsync`).
- **Pufferung unabhängig von laufender App:** erfüllt — Annahme hängt nur von Signaturvalidierung
  und Installationszuordnung ab, nicht von einer verbundenen Softwareschmiede; SQLite-Persistenz
  überlebt Server-Neustarts (Migration `20261205120735_ScmWorkOrders`).
- **Providerneutraler SCM-Auftragsbereich:** erfüllt — Namespace `StatusServer.Scm` ohne
  GitHub-Referenzen, nachgewiesen durch `ScmWorkOrderArchitectureTests`
  (Quelltext-Scan verbietet selbst die Zeichenfolge „GitHub" im Scm-Verzeichnis); Test bestanden.

### Fehlersemantik bei fehlender Installation↔Repository-Zuordnung (Bewertung)

Umsetzung: Die Transformation läuft **vor** der durable Rohablage; schlägt sie fehl
(u. a. unzugeordnetes Repository), wird nichts persistiert und der Endpunkt antwortet 500
(`GitHubWebhookEndpoints.cs:166`). Das ist **designkonform**: Klärung 3/8 des Projektplans
legt verbindlich fest, dass Fehler ohne dauerhafte Speicherung mit 5xx beantwortet werden,
„damit GitHub erneut zustellt", und die GitHub-Wiederzustellung der primäre Korrekturweg ist.

**Bewertung des Verlustszenarios:** Die Rohablage geht in diesem Fall tatsächlich verloren.
Das ist fachlich vertretbar, weil (a) der Verlustfall typischerweise eine Race ist — der
`installation`-/`installation_repositories`-Webhook bzw. der periodische API-Abgleich aus
Schritt 4 etabliert die Zuordnung zeitnah, sodass eine Neuzustellung dann erfolgreich ist —
und (b) Schritt 8 zusätzlich einen periodischen Abgleich der Repository-Aktivität gegen den
Auftragsbestand als Korrektiv vorsieht, das verspätet oder nie zugestellte Ereignisse nachzieht.
Verbleibendes Restrisiko: Hält die fehlende Zuordnung länger an, als GitHub Zustellwiederholungen
vornimmt (GitHub wiederholt nur ein begrenztes Zeitfenster), hängt die Lücke bis Schritt 8
vollständig am Korrektiv — das ist jedoch exakt die vom Anwender bestätigte Architekturentscheidung.

Nebenbefund (unbedenklich): Auch dauerhaft unverarbeitbare Payloads (z. B. ungültiges JSON)
führen zu wiederholten 5xx-Neuzustellungen (Poison-Message-Muster); da die Payloads von GitHub
selbst stammen und signaturvalidiert sind, ist das ein theoretischer Grenzfall.

### Sonstige Hinweise (keine Abweichungen)

- `EventType` wird als GitHub-Webhook-Bezeichner (`issues.opened` etc.) persistiert, obwohl der
  Entitätskommentar ein neutrales Kürzel (z. B. `issue-opened`) als Beispiel nennt. Da die zentrale
  Auftragsverwaltung den Wert ausschließlich opaque führt und nicht interpretiert, ist die
  SCM-Neutralität der Verarbeitung nicht berührt — allenfalls kosmetisch.
- Der Host ist im Transformer hartkodiert auf `github.com`; GitHub Enterprise Server wäre so nicht
  abbildbar. Der Projektumfang (GitHub-App auf github.com) deckt das ab.
- `CanWrite: false`/`ViewerLogin: "github-app"`/`Account: UserAccount` im transformierten
  Repository-Objekt sind Platzhalter, die keine Schlüsselbestandteile sind; sie müssen erst in
  späteren Schritten (antwortende Verarbeitung) fachlich korrekt befüllt/ignoriert werden.
