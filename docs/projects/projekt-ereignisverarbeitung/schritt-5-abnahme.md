# Abnahme — Entwicklungsschritt 5: Korrekte Projektzuordnung, deterministische Worker-Ausführung und Ende des NotApplicable-Loops

**Abnahmerunde:** 1 (unabhängige Abnahme über die Umsetzungsgeschichte `e4916c00` → `1c49dd3a` → `18e1a891`)
**Prüfgegenstand:** Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`, HEAD `18e1a89178f924be4c7a5e4711831524f09a370d` (verifiziert, Arbeitsbaum sauber)
**Prüfart:** Statische Code-Prüfung aller abnahmerelevanten Pfade am finalen Stand, inhaltliche Lektüre der drei neuen Round-Robin-Tests und der Kernlogik (keine Schein-Assert-Stichprobe — vollständige Lektüre), Verifikation der Migrationskette gegen die Git-Historie, Konsistenzprüfung von Hilfe/README/Vertragskommentaren gegen das finale Verhalten. Keine eigene vollständige Testausführung — die Zahlen (Server 617/621, Client 3882/3885) wurden mehrfach unabhängig verifiziert (`test-results-final-iteration.md`, `test-results-re-verification.md`); die dokumentierte Zwischenbilanz (11 Harness-Registrierungsfehler im ersten Lauf, behoben) ist ehrlich ausgewiesen.

## Gesamturteil

**Abgenommen** — mit dokumentierten Residualrisiken, die ausdrücklich keine Abnahmeblocker sind (Abschnitt 3). Alle fünf Akzeptanzkriterien sind am realen finalen Code erfüllt; die beiden verbindlichen Re-Review-Auflagen N1 (Owner-Mengen-Persistenz) und N4 (aktivierungsbewusster Classic-Pfad) sind nachweislich behoben, nicht nur behauptet; die dokumentierten Residuen (client-deklarierter Owner-String, flüchtiger Problemspeicher, Mehrinstanzen-Fehlpositiv-Grenze) sind ehrlich benannt und fachlich vertretbar.

---

## 1. Verdikte zu den Akzeptanzkriterien

### AK1 — Projekt-Default schlägt globale Bevorzugung; kein deaktiviertes Plugin in orchestrierten Startpfaden — **erfüllt**

- Die fail-closed-Kette ist in `PluginSelectionService.ResolveEnabledDevelopmentAutomationPluginWithProjectScopeAsync` (`src/Softwareschmiede/Application/Services/PluginSelectionService.cs:143-200`) implementiert: Aufgaben-Plugin → Projekt-Default → globaler Default → konfigurierte Standard-CLI, wobei `ResolveEnabledPrefix` jede Stufe gegen die aktivierungsgefilterte Plugin-Menge (`GetEnabledDevelopmentAutomationPluginsAsync`) prüft. Ein konfigurierter Projekt-Default wird **vor** dem globalen Default ausgewertet — die Priorität ist strukturell, nicht sortierungsabhängig; die alte `GetAiFallbackSortKey`-Bevorzugung ist in diesem Pfad vollständig eliminiert.
- Deaktivierte Plugins können nicht ausgewählt werden, weil die Auflösung ausschließlich über die gefilterte Menge läuft; fehlende Aktivierungseinträge gelten als aktiviert (`PluginActivationService.IsEnabledValue`: leer/fehlend → `true`), sodass keine Fehlklassifikation unberührter Bestandsinstallationen droht.
- Nicht ausführbare konfigurierte Zuordnungen werden nachvollziehbar benannt: Sie landen in `IgnoredPluginPrefixes` (mit `LogWarning` je Prefix) und erscheinen im MCP-Fehler als `ignoredPluginPrefixes` (`OrchestrationMcpToolService.cs:1087-1098`).

### AK2 — Alle vier Startwerkzeuge, Erststart und Neustart einheitlich — **erfüllt**

- Alle orchestrierten Starts laufen über die zentrale Stelle `OrchestrationExecutionGateway.StartOrRestartAsync` (`IOrchestrationExecutionGateway.cs:97-122`): Dort wird die aktivierungs- und projektbewusste Auflösung genau einmal vorgenommen; bei leerer Kette wird typisiert `PluginConfigurationException` geworfen, mit benannten ignorierten Zuordnungen und ausdrücklichem Restart-Verbot in der Anwender-Hinweisung.
- Erststart und Neustart im vorhandenen Klon sind beide strict: `StartOrRestartAsync` des produktiven Starters verzweigt auf `StartProcessAndCliAsync(..., strictPluginSelection: true)` bzw. `RestartCliAsync(..., strictPluginSelection: true)` (`IOrchestrationExecutionGateway.cs:60-78`); `DevelopmentProcessService` nutzt in beiden Fällen `ResolveDevelopmentAutomationPluginStrictAsync` (`DevelopmentProcessService.cs:168,186,300`), das ein deaktiviertes/nicht mehr installiertes explizit gewähltes Plugin typisiert ablehnt statt es zu benutzen.
- Alle vier Werkzeuge durchlaufen denselben Ergebnis-Automaten: `start_issue_task`/`start_pull_request_task`/`start_security_issue_task` über `StartCreatedWorkItemAsync` (`OrchestrationMcpToolService.cs:764-798`) und `start_cli` direkt (`:799-850`) — jeder mit identischer Unterscheidung `PluginConfigurationError`/`StartFailed`/`AlreadyActive`. Der klassische Pfad (`ScmEventOrchestrator.cs:320,355,824,853`) verwendet dieselbe aktivierungsbewusste Kette bzw. Strict-Auflösung.

### AK3 — PLUGIN_CONFIGURATION von ALREADY_ACTIVE unterscheidbar, kein stiller Fallback — **erfüllt**

- `PluginConfigurationException` ist eine `InvalidOperationException`-Spezialisierung (`IOrchestrationExecutionGateway.cs:40-46`); der spezifische Catch steht vor dem generischen (`OrchestrationMcpToolService.cs:1067`), und der generische Catch meldet `AlreadyActive` nur noch, wenn `execution.IsRunning(workItem.Id)` den Laufzustand tatsächlich bestätigt — sonst ehrliches `START_FAILED` (`:1074-1083`). Das Typloch des Erstreviews ist geschlossen: Auch typlos geworfene Zwischenstellen landen wegen der Vererbung im richtigen Kanal, und ein nicht bestätigter Laufzustand kann niemals mehr als „bereits aktiv" erscheinen.
- Der MCP-Fehler trägt `PLUGIN_CONFIGURATION`, `retryable=false` und die ignorierten Präfixe (`:1087-1098`); es gibt keinen stillen Fallback auf ein anderes Plugin — die Kette endet im diagnostizierbaren Konfigurationsfehler.
- Kleinrest (aus dem Re-Review übernommen, niedrig): In einer schmalen Race (Prozess endet exakt zwischen Startversuch und `IsRunning`-Prüfung) kann ein echtes „bereits aktiv" als `START_FAILED` erscheinen — harmlos, weil dann tatsächlich nichts mehr läuft.

### AK4 — Kein Endlos-Loop; endliche Behandlung mit anwendersichtbarem Vermerk — **erfüllt**

Die drei Kernfragen der Abnahme einzeln beantwortet:

**Gilt die Endlichkeit auch bei Crash-Loops (Lease-Übernahme)? — Ja.**
`TryReserveAsync` (`server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:397-418`) zählt eine abgelaufene Lease genau einmal als verlorene Zustellung (atomare CASE-Logik `:425-429`: eigene gültige Verlängerung und frischer Pending-Claim zählen nicht, fremde Übernahme zählt). Die Vorsorge-Terminalisierung verhindert die neunte Zustellung atomar: Erreicht die Zählung das Budget, wird der Auftrag statt erneut zugestellt terminal (`Failed`, `LostDeliveryDiagnosis`). Maximal 8 Zustellungen auf jedem Pfad; einziger Reset ist der bewusste administrative `RequeueFailedAsync`. Die Genau-einmal-Zählung ist strukturell gegeben (nur ein UPDATE kann das Claim-Rennen gewinnen).

**Garantiert die Owner-Mengen-Dämpfung eine reale Zustellchance der zuständigen Instanz? — Ja, und zwar konstruktiv.**
Die finale Iteration persistiert pro Auftrag die **Menge** aller freigebenden Besitzer mit individuellen, je Besitzer über den eigenen `ReleaseCount` eskalierenden Sperrfristen (Tabelle `ScmWorkOrderReleaseBackoffs`, Verbundschlüssel `WorkOrderId`/`Owner`; `ScmWorkOrderReleaseBackoff.cs`). Der Reserve-WHERE (`ScmWorkOrderStore.cs:437-443`) sperrt einen Besitzer nur über seine **eigene** Zeile; die zuständige Instanz gibt niemals frei, erscheint daher nie in der Menge und kann jederzeit — auch mitten im Round-Robin und ohne Zeitverlauf — zugreifen. Das ist keine Statistik, sondern eine Mengen-Inklusions-Eigenschaft: Die Dämpfung kann die zuständige Instanz definitionsgemäß nicht treffen. Die drei neuen Tests sind inhaltlich gelesen und substanziell (keine Schein-Asserts):
- `RoundRobinOfWrongInstancesCannotBurnBudgetAndCompetentInstanceCanClaimAnytime` (`ScmWorkOrderStoreTests.cs:454-489`): Zwei falsche Instanzen im Wechsel **ohne jede Zeitprogression** — nach je einer Freigabe ist keine der beiden erneut zustellfähig (genau der N1-Bruchpunkt der Ein-Besitzer-Variante), `AttemptCount == 2`, dann holt „zustaendig" sofort ab und schließt erfolgreich ab. Das ist die korrekte Positiv- wie Negativprobe.
- `RoundRobinRemainsFiniteWithTimeProgressionAndEscalatesPerOwner` (`:493-551`): Schleife mit Zeitfortschritt bis terminal — exakt `MaxAttempts` Zustellungen, `ReleaseCount`-Summe über beide Besitzer gleich 8, beide Besitzer in der Cap-Stufe, und nach Terminalisierung ist auch die zuständige Instanz endgültig ausgeschlossen (kein Zombie-Requeue).
- `RequeueFailedResetsOwnerBackoffs` (`:554-580`): Der administrative Requeue löscht die Sperrfristen transaktional mit (`ScmWorkOrderStore.cs:648-680`) — eine korrigierte Instanz ist danach sofort wieder zustellfähig.

**Kann das Budget noch unfaireweise verbrannt werden? — Nebenbedingungen geprüft, Restrisiko ehrlich dokumentiert.**
Ohne Zeitverlauf ist der Verbrauch nach je einer Freigabe pro Instanz erschöpft; zwei falsche Instanzen benötigen für alle acht Versuche mindestens den kumulierten Staffelverlauf (30 s → 2 min → 10 min → 30 min Cap je Besitzer, also grob dreiviertel Stunden und mehr), in dem die zuständige Instanz ungedämpft zugreifen kann. Das Versuchs-Budget ist auftragsweit monoton; die Eskalation akkumuliert je Besitzer über die Auftragslebensdauer. Verbleibende Vertrauensgrenze: Die Instanzkennung ist client-deklariert (N2 des Re-Reviews) — ein böswilliger Client mit gültigem Token könnte sie variieren. Das ist im Entity-Kommentar und in den Vertragskommentaren ehrlich benannt, eröffnet keine neue Angriffsfläche (ein Token-Inhaber kann ohnehin Schlimmeres) und ist als dokumentierte Grenze vertretbar.

**Anwendersichtbarer Vermerk:** Die terminale Freigabe-Diagnose (`ScmWorkOrderStore.cs:503-509`) ist consumer-neutral, nennt die typischen Ursachen und den Requeue-Weg; sie wird nur beim terminalen Übergang geschrieben und überlagert keine konkretere frühere Fehlerursache. Clientseitig warnt der Pull-Dienst bei terminaler Freigabe (`ScmSmartWorkOrderPullService.cs:344-345`), und die Zuordnungsprobleme sind in der App-Statuszeile sichtbar (siehe AK5). Die Lifecycle-Entscheidung „Release = Nichtzuständigkeitsmeldung, zählt als Versuch, endet als requeue-fähiger terminaler `Failed`" ist im Projektplan dokumentiert und ohne Contract-Ausbau umgesetzt — konsistent zur Schalter-Behandlung aus Schritt 1.

### AK5 — Sichtbarkeit inkl. Mehrfachzuordnungs-Konflikt; Konfliktdiagnose-Regressionsschutz — **erfüllt**

- `SmartOrchestrationIngestionService` meldet jede Nichtzuständigkeits- und Konfliktlage über `ReportAssignmentProblem` in den `SmartOrchestrationRuntimeStatus`: Plugin deaktiviert/nicht vorhanden/ohne Ereignisquelle (mit je passender Handlungsanleitung, `:112-131`), Repository keinem aktiven Projekt zugeordnet (`:150-155`), Verifikationswiderspruch (`:195-199`), Mehrfachzuordnungs-Konflikt (`:164-176`). Die Konfliktdiagnose ist unverändert handlungsleitend (Konflikt in der Projektverwaltung lösen, Zuordnung bis auf ein Projekt entfernen) und endet weiterhin als `Failed` mit serverseitigem Retry — der Regressionsschutz ist gewahrt, jetzt zusätzlich mit `HealingHint` in der serverseitigen Diagnose.
- Die Sichtbarkeit ist begrenzt und ehrlich: FIFO-Kappe 50 mit Verdrängung des ältesten Eintrags (`SmartOrchestrationRuntimeStatus.cs:154-181`), instanzlokale Kennzeichnung („auf dieser Installation") mit selbsttragend erklärter Mehrinstanzen-Klammer, der HealingHint steht in der Statuszeile einmalig am Ende statt je Beispielmeldung (`:238-241`). Die Statuszeile benennt die Konsequenz fett („Diese Ereignisse werden nicht verarbeitet…") vor den Detailzeilen.
- Gesundung löscht die Meldung ereignisscharf (`ClearAssignmentProblem` nach erfolgreicher Verifikation, `SmartOrchestrationIngestionService.cs:201`).

---

## 2. Skeptische Gegenproben

### G1 — Migration `20261222032312_ScmWorkOrderReleaseFairness`: rein additiv und rolloutsicher? — **ja, Kette sauber**

- Die Migration enthält ausschließlich ein `CREATE TABLE ScmWorkOrderReleaseBackoffs` (plus FK mit Cascade); `Down` droppt nur diese neue Tabelle. Kein `DROP COLUMN`, kein Tabellen-Neuaufbau.
- Die Geschichte der verworfenen DROP-COLUMN-Variante ist nachvollzogen und stimmt: Die Einzelbesitzer-Migration `20261222020457` existierte **ausschließlich** in den Branch-internen Commits `1c49dd3a`/`18e1a891` (verifiziert per `git log --all` — kein anderer Branch enthält sie; die Version 1c49dd3a ist in keinem gemeinsamen Staging-Strang). Sie wurde nicht destruktiv migriert, sondern **gelöscht und durch die Neuerstellung ersetzt** — die Spalten `LastReleaseOwner`/`ReleaseBackoffUntilUtc` entstehen produktiv gar nicht erst. Produktiv (1.86.0-rc.1) enthält keine der beiden Varianten; die finale Kette ist durchgehend additiv. Entwicklerdatenbanken mit der Zwischenvariante behalten allenfalls zwei funktionslose Orphan-Spalten, die EF ignoriert — ehrlich dokumentiert in `test-results-final-iteration.md` §5.
- Der Migrations-Guard `MigrationPreservesConnectionsAndAddsitiveColumnsOnly` generiert das Skript **ab dem Pre-Feature-Stand** und verbietet `DROP TABLE`/`DROP COLUMN`/`DROP INDEX` — er erfasst die neue Migration vollständig und ist in der verifizierten Server-Lane grün.
- Rollback-Betrachtung: Ein Rückfall auf 1.86.0-rc.1 nach angewendeter Migration ist ungefährlich, weil die alte Version die zusätzliche Tabelle schlicht ignoriert.

### G2 — Klassischer Pull: weiterhin funktionsfähig, keine Fehlklassifikation legitimer Fälle? — **ja**

- Die produktive Änderung am klassischen Pull-Dienst ist minimalinvasiv: exakt +2 Zeilen (warnendes Log bei terminaler Freigabe) — verifiziert per Diffstat. Die Abruf-/Lease-/Completion-Mechanik ist unangetastet.
- Der Classic-Pfad ist jetzt aktivierungsbewusst (`ScmWorkOrderEventIngestionService.cs:69-75`, `ScmEventOrchestrator.cs:230,746`, alle fünf Monitoring-Dienste über `GetEnabledSourceCodeManagementPluginsAsync`). Die entscheidende Gegenprobe — werden dadurch legitime Classic-Fälle falsch klassifiziert? — verneint sich konstruktiv: `IsEnabledValue` behandelt fehlende/leere Aktivierungseinträge als **aktiviert** (`PluginActivationService.cs:82-88`); nur eine ausdrückliche, bewusste Deaktivierung des Anwenders filtert ein Plugin heraus. Eine unberührte Bestandsinstallation erfährt exakt null Verhaltensänderung.
- Semantische Verhaltensänderung bleibt bestehen und ist bewusst entschieden: Die Endlichkeit gilt auch für Classic-Aufträge (im Gleichlauf getestet, als Produktentscheidung dokumentiert, Release-Notes-Pflicht in `RELEASE_NOTES.md` nachgezogen). Nach Deaktivierung eines Plugins werden dessen Classic-Aufträge nun endlich statt endlos freigegeben — das ist die intendierte M4-Korrektur, kein Versehen, und der terminale Zustand ist in der Server-Administration sichtbar und requeue-fähig.
- Verbleibende ungefilterte `GetSourceCodeManagementPlugins()`-Stellen sind geprüft und unschädlich: `RepositoryCanonicalizer.cs:67` benutzt den Normalisierer eines Plugins nur als reinen String-Normalisierer für die Identitätskanonisierung — die kanonische Form muss aktivierungsunabhängig stabil sein, hier greift keine Aktivierungslogik; `ProjectService.cs:250` ist der interaktive Aufnahme-Dialog (Anwender wählt bewusst), kein automatisierter Verarbeitungspfad.

### G3 — Interaktion mit Schritt 1–4 unverletzt? — **ja**

- **Schalter (Schritt 1):** Die projektbezogene Schalterprüfung steht unverändert in der Ingestion (`SmartOrchestrationIngestionService.cs:240-263`): hinter Zuordnung/Retention-Marke, vor jeder durablen Aufnahme, je Ereignis frisch aus der DB gelesen, fail-safe „deaktiviert" bei fehlendem Datensatz, deterministic-Reject mit Audit (`ingestion_project_disabled`).
- **Watchdog/Host-Kontinuität (Schritt 4):** `ProjectOrchestrationSessionHost.cs`, `SessionManager.cs`, `OrchestrationMcpServer.cs` sind im gesamten Schritt-5-Diff unberührt (Diffstat-Verifikation) — kein Eingriff in Turn-Überwachung, Eskalation oder Widerrufssemantik.
- **Zwei-Token/Consumer-Trennung (Schritte 2/3):** unverändert; die Release-/Claim-Contracts tragen weiterhin die deklarierte Consumer-Art mit klassischem Mischstands-Default.

### G4 — Vertragskompatibilität v1 in beide Richtungen? — **gegeben**

- Format unverändert, Version bleibt 1 — die Begründung im Vertragskommentar (`ScmWorkOrderPullContracts.cs:9-15`) ist stichhaltig: Die Endlichkeit ist eine reine Servereigenschaft, vor die kein Versionswechsel bewahren könnte.
- Alter Client → neuer Server: `OrderStatus` in der Release-Antwort ist additiv mit Default `null` (`:104-107`); die optionslose System.Text.Json-Deserialisierung ignoriert unbekannte Felder — alte Clients funktionieren unverändert, erleben nur die dokumentierte Endlichkeit.
- Neuer Client → alter Server: `OrderStatus` bleibt `null`, der terminale Warnhinweis entfällt schlicht — kein Fehlerpfad.

---

## 3. Verbindliche Re-Review-Auflagen und Residualrisiken

### N1 (Owner-Menge gegen Round-Robin) — **geschlossen**

Wie unter AK4 im Detail belegt: persistierte Besitzer-Menge statt Einzelbesitzer, per-Owner-Eskalation, Reserve-WHERE gegen die eigene Zeile, atomare Transaktion aus Auftragsumschaltung und Eskalationsgedächtnis, Requeue-Reset. Die drei neuen Tests sind keine Schein-Asserts — sie prüfen genau die Bruchstelle (gegenseitiges Löschen der Sperrfrist), die Endlichkeit mit Zeitprogression und die Zustellchance der zuständigen Instanz. Die Befund-Korrekturrichtung des Re-Reviews ist exakt die implementierte Lösung.

### N4 (aktivierungsbewusster Classic-Pfad) — **geschlossen**

Alle im Re-Review benannten Stellen sind umgestellt: `ScmWorkOrderEventIngestionService.cs:69`, `ScmEventOrchestrator.cs:230,746`, `ScmEventMonitoringService.cs:76`, `ScmBackmergeMonitoringService.cs:47`, `ScmIssuePreparationMonitoringService.cs:54`, `ScmTaskCompletionMonitoringService.cs:261`, `PullRequestMonitoringService.cs:253`. Die Scope-Entscheidung ist damit nicht mehr nötig — der Befund ist beseitigt statt dokumentiert.

### Dokumentierte Residuen — **ehrlich und vertretbar**

- **Client-deklarierter Owner-String (N2):** Im Entity-Kommentar und den Vertragskommentaren ausdrücklich als Vertrauensgrenze benannt; keine neue Angriffsfläche, da ein Token-Inhaber ohnehin mächtigere Angriffe hat. Vertretbar.
- **Flüchtiger Problemspeicher:** Der `SmartOrchestrationRuntimeStatus` ist bewusst In-memory; nach App-Neustart werden weiterhin bestehende Probleme durch den nächsten Pull erneut gemeldet — der Endzustand auf dem Server bleibt in der Server-Administration sichtbar. Die Meldungsformulierung ist jetzt instanzlokal ehrlich. Vertretbar; die Alternative (serverseitige Zustandsableitung) wäre ein eigener großer Eingriff.
- **Mehrinstanzen-Fehlpositiv-Grenze:** Jede nicht zuständige Instanz meldet ein lokales Zuordnungsproblem, auch wenn eine andere Instanz erfolgreich verarbeitet. Durch ehrliche Wortwahl („auf dieser Installation") entschärft, strukturell vorhanden — als dokumentierte Grenze akzeptabel, im Mehrinstanzenbetrieb zu beobachten.
- **N3-Rest (Vorsorge-Terminalisierung am Completion-Rand):** Erfordert sieben vorangegangene verlorene Zustellungen — ein ohnehin krankes System; bekannte Lease-Semantik-Grenze, keine Korrektur erforderlich.
- **Dokumentarische Kleinigkeit ohne Gehalt:** `plan.md:14` beschreibt noch das ursprünglich geplante, in der Iteration verworfene konstante Fehlerfeld `configuredFallbackChain`; `review.md:60` trägt die redaktionelle Nachschrift der Korrektur. Als Planungs-/Arbeitsdokumente mit Nachschrift ist das historisch korrekt und nicht irreführend — Hinweisniveau.

---

## 4. Doku-Ehrlichkeit

- `project-plan.md` (Umsetzungsstand 2026-01-05) beschreibt die Lifecycle-Entscheidung korrekt und ohne Contract-Ausbau — stimmt mit dem Code überein.
- `docs/help/einstellungen/ablauf-anwender.md:149` benennt die Backoff-Geduldsfrist ehrlich („einige Minuten bis zu einer halben Stunde", stehenbleibende Meldungen als normaler Verzögerungsverlauf vs. terminaler Sonderfall mit Server-Requeue) — die Usability-N2-Nachbesserung ist real umgesetzt.
- `docs/help/status-webseite/ablauf-technisch.md:274-288` und `server/README.md` beschreiben die Besitzer-Mengen-Dämpfung korrekt inklusive der eskalations-tragenden `ReleaseCount`-Logik.
- Die Testnachweise dokumentieren den Zwischenbefund (11 Harness-Fehler) offen statt ihn zu glätten; die Testzahlen sind als mehrfach unabhängig verifiziert übernommen.

## Auflagen

Keine. Empfehlung ohne Abnahmecharakter: Die semantische Endlichkeit auch für Classic-Aufträge in den Release-Notes der nächsten produktiven Bereitstellung ausdrücklich als Verhaltensänderung ausweisen (ist in `RELEASE_NOTES.md` bereits nachgezogen — bei der Veröffentlichung nicht verwässern).
