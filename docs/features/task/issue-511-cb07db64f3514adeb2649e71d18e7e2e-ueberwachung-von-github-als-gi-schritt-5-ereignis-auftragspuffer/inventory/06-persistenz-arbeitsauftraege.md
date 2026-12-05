# 6. Persistenz / Arbeitsaufträge – Ist-Stand

## Desktop-App (Softwareschmiede)

EF Core + SQLite, Kontext `src/Softwareschmiede/Infrastructure/Data/
SoftwareschmiedeDbContext.cs` mit Migrationen in `src/Softwareschmiede/Migrations/`.
Konvention: `DateTimeOffset` als Unix-ms persistiert.

### Aufgaben (WorkItems)

`src/Softwareschmiede/Domain/Entities/WorkItem.cs` — die fachliche Bearbeitungseinheit:
Titel, Status-Enums (`WorkItemStatus`, `WorkItemKind`, `WorkItemExecutionStatus` in
`Domain/Enums/`), Verknüpfungen `GitRepository`, `IssueReference`, `PullRequests`,
`Purpose`-Markierung, `PausedUntilUtc`. WorkItems sind **keine** Warteschlangen-
Einträge im Sinne eines Auftrags-Puffers, sondern langlaufende Arbeitskontexte mit
CLI-Sitzungen.

### Ereignis-Pipeline als de-facto-Warteschlange

Die Tabellen `ScmIncomingEvents`, `ScmContentSnapshots`, `ScmObservationCheckpoints`,
`ScmOutgoingActions`, `ScmTaskLeases` (DbContext Z. 94–102) bilden zusammen ein
persistentes Ereignis-/Auftragsystem innerhalb der App — mit den unter [Detaildatei 03]
beschriebenen Statuswerten und Retry-Feldern. Begrifflich: das Issue trennt
„SCM-Arbeitsauftrag" (StatusServer-Puffer) von „Aufgabe/WorkItem"; im Ist-Stand
existiert nur das App-seitige Ereignis (= bereits einer Aufgabe zugeordnet oder
verworfen) — es gibt keinen vorgelagerten, aufgabenlosen Puffer außer den Diagnose-
Einträgen an Snapshots/Checkpoints.

### Lease-/Sperrmechanismen (mehrere Ebenen)

1. **Instanzübergreifende Aufgaben-Lease** (SQLite):
   `ScmEventStore.ClaimTaskAsync` (`src/Softwareschmiede/Application/Services/
   ScmEventStore.cs` ca. Z. 200–207):
   `INSERT INTO ScmTaskLeases … ON CONFLICT(AufgabeId) DO UPDATE … WHERE ExpiresUtc < now
   OR Owner = owner` — atomare Reservierung mit 60-s-Ablauf, `RenewTaskAsync`/
   `ReleaseTaskAsync` jeweils owner-gebunden. Lease-Verlust wird im Orchestrator als
   Abbruch erkannt (`ScmEventOrchestrator.cs` Z. 1281–1291).
   Hinweis: Die Tabelle nutzt in der Roh-SQL den deutschen Spaltennamen `AufgabeId`,
   die Entität heißt `WorkItemId` — die Migration hat die Umbenennung offenbar abgebildet
   bzw. die SQL wurde angepasst; relevant bei Schema-Neuanlagen.
2. **Prozessinterne Aufgabensperre**: `ScmTaskCoordinator` (Semaphore je WorkItem,
   prozessweit geteilt, AsyncLocal-Wiedereintritt).
3. **Lease-Felder direkt am Ereignis**: `ScmIncomingEvent.LeaseOwner`/`LeaseUntilUtc`
   für die Zustellungssteuerung.
4. **Ausführungsbegrenzung**: `ScmEventExecutionLimitService` (Startplätze).

Multi-Instanz-Koordination ist also **innerhalb der App-Domäne bereits real**
(mehrere Softwareschmiede-Instanzen mit geteilter SQLite-DB); instanzübergreifende
Duplikatvermeidung zusätzlich über Remote-Reaktionen (`AlreadyReactedRejection`).

## StatusServer

EF Core + SQLite, Kontext `server/Softwareschmiede.StatusServer/Data/
StatusServerDbContext.cs`. Tabellen: Identity-Schema, `RelayTokens`, `ServerSettings`.
**Kein Auftrags-/Queue-/Ereignismodell, keine Leases, keine Hintergrund-Verarbeitung
von SCM-Ereignissen.** Die einzigen Hintergrunddienste sind die Update-Services der
`msTools.Updater`-Bibliothek. Snapshots liegen flüchtig im Memory-Cache.
