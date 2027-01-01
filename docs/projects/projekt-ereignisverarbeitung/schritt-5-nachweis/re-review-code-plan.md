# Re-Review Schritt 5 — Nachbesserungs-Iteration

Geprüfter Stand: Branch `projekt-ereignisverarbeitung-schritt-5-projektzuordnung`, HEAD `1c49dd3a` (bestätigt), Diff der Iteration `e4916c00..1c49dd3a` (+2764/−93 Zeilen) am realen Code, nicht an der Selbstauskunft. Build/Tests wurden im Rahmen dieses Reviews nicht erneut ausgeführt; alle Aussagen folgen aus statischer Lektüre der produktiven Pfade und der neuen Tests.

## Gesamturteil

**Nicht freigabefähig ohne eine weitere, kleine serverseitige Korrektur.** Die Iteration ist substanziell: Sieben von acht Plan-Residualbefunden und vier von sechs Code-Review-Befunden sind nachweisbar korrekt und durchdacht behoben (teilweise besser als gefordert). Der kritische Fairness-Kernbefund ist jedoch nur für den Ein-Instanz-Fall gelöst: Die Dämpfung speichert genau **einen** `LastReleaseOwner`, und gerade im Mehrinstanzen-Normalfall (mehrere nicht zuständige Installationen, eine zuständige) löscht jede Freigabe die Sperrfrist des vorherigen Freigebers. Damit kann ein Kollegium falscher Instanzen im Round-Robin alle acht Versuche weiterhin in wenigen Minuten verbrauchen — genau das verteilte Szenario, für das die Dämpfung gebaut wurde.

---

## Verifikation der Erstbefunde

### review.md (Plan-Review)

**Residualbefund 1 [hoch] — Deaktivierte SCM-Provider-Plugins weiterverwendet: BEHOBEN.**
- `SmartOrchestrationIngestionService.cs:100-127` nutzt jetzt `PluginActivationService.GetEnabledSourceCodeManagementPluginsAsync` und unterscheidet sauber drei Fälle: deaktiviert (mit Aktivierungsanleitung), nicht vorhanden, ohne `IScmEventSource`. Das rohe `pluginManager.GetSourceCodeManagementPlugins()` wird nur noch für die deaktiviert/vorhanden-Differenzierung benutzt — korrekt.
- `OrchestrationMcpToolService.cs` (Repositoryauflösung, ehemals Zeile 1119) nutzt jetzt ebenfalls `pluginActivation.GetEnabledSourceCodeManagementPluginsAsync(ct)`; die Abhängigkeit `IPluginManager` wurde durch `PluginActivationService` ersetzt.
- **Aber es gibt ungefilterte Reststellen außerhalb des Erstbefund-Fokus** (siehe Neubefund N4): klassische Ingestion `ScmWorkOrderEventIngestionService.cs:64` und klassische Orchestrierung `ScmEventOrchestrator.cs:228,744` verwenden weiterhin ungefilterte Plugin-Listen.

**Residualbefund 2 [hoch] — Strict-Versagen als ALREADY_ACTIVE maskiert: BEHOBEN.**
- `PluginConfigurationException` ist jetzt eine `InvalidOperationException`-Spezialisierung (`IOrchestrationExecutionGateway.cs:40-46`); der Strict-Resolver wirft sie typisiert (`PluginSelectionService.cs:93-97`). Da der Catch für `PluginConfigurationException` vor dem generischen Catch steht (`OrchestrationMcpToolService.cs:1067-1084`), ist das Typloch geschlossen — die Vererbung ist hier bewusst clever, weil sie auch alle vorhandenen typlosen Wurfstellen abfängt, ohne dass Zwischenschichten sie verschlucken können.
- Der Catch-all ist ehrlich geworden: generische `InvalidOperationException` wird nur noch dann als `AlreadyActive` gemeldet, wenn `execution.IsRunning(workItem.Id)` den Laufzustand tatsächlich bestätigt; sonst neuer ehrlicher `START_FAILED` (`:1074-1083`).
- `START_FAILED` ist in allen vier Startwerkzeugen verdrahtet: ereignisbasierte Starts über `StartCreatedWorkItemAsync` (`:771-778`) und — der im Erstreview besonders irritierende Fall — `start_cli` (`:828-838`), wo AlreadyActive weiterhin als Erfolgszustand gilt, jetzt aber nicht mehr vom Fehlerkanal erreichbar ist.
- Kleinrest: In einer sehr schmalen Race (Prozess endet exakt zwischen Startversuch und `IsRunning`-Prüfung) kann ein echtes „bereits aktiv" als `START_FAILED` erscheinen — harmlos, weil dann tatsächlich nichts mehr läuft. Niedrig, keine Korrektur nötig.

**Residualbefund 3 [mittel] — Endlichkeit bei Release-Verlust/Crash: BEHOBEN.**
- Lease-Übernahme nach Ablauf zählt jetzt als Zustellversuch (`ScmWorkOrderStore.cs:425-429`, CASE-Logik); gültige eigene Verlängerungen und frische Pending-Claims zählen korrekt nicht.
- Die Vorsorge-Terminalisierung (`:402-418`) verhindert die neunte Zustellung atomar: Lief die achte Zustellung in den Lease-Ablauf, wird der Auftrag statt erneut zugestellt terminal — das Off-by-one ist nachvollziehbar geschlossen. Maximal 8 Zustellungen, konsistent zum Failure-Pfad.
- Genau-einmal-Zählung ist gegeben: Nur ein UPDATE kann das Claim-Rennen gewinnen (Lease-Fortschreibung macht die WHERE-Bedingung des Verlierers falsch); in Postgres/SQLite-Serialisierung kein Doppelinkrement.
- Kein unbeabsichtigter Reset-Pfad: `AttemptCount` wird nur bei Erzeugung (`:160`) und im administrativen `RequeueFailedAsync` (`:633`) zurückgesetzt — letzterer ist der bewusste, dokumentierte Weg.
- Test `LeaseTakeoverCountsLostDeliveriesAndTerminatesCrashLoop` (`ScmWorkOrderStoreTests.cs:381-422`) belegt Crash-Loop-Terminierung und Nicht-Zählung der Eigenverlängerung.

**Residualbefund 4 [mittel] — Falsche Instanzen verbrauchen alle Versuche: NUR TEILWEISE BEHOBEN — siehe Neubefund N1 (hoch).**

**Residualbefund 5 [mittel] — Selbstheilung/Requeue-Führung: BEHOBEN.**
- Alle Zuordnungsdiagnosen enthalten jetzt den `HealingHint` mit explizitem Hinweis auf die erneute Freigabe in der Server-Administration nach terminalem Endstatus (`SmartOrchestrationIngestionService.cs:63-67` und alle vier Meldungsstellen). Die terminale Release-Diagnose serverseitig nennt den Requeue ebenfalls (`ScmWorkOrderStore.cs:505-509`).

**Residualbefund 6 [niedrig] — Classic falsch spezialisierte Diagnose: BEHOBEN.**
- Die neue terminale Diagnose ist consumer-neutral und nennt mehrere typische Ursachen inklusive Nichterreichbarkeit (`ScmWorkOrderStore.cs:505-509`). Zusätzlich wird sie nur noch im terminalen Übergang geschrieben und überlagert keine konkrete frühere Fehlerursache — belegt durch `NonTerminalReleaseDoesNotOverwriteConcreteFailureDiagnosis` (`ScmWorkOrderStoreTests.cs:356-379`).

**Residualbefund 7 [niedrig] — Vertragstests für alle vier Werkzeuge: BEHOBEN (nicht im Detail verifiziert, aber +160 Zeilen in `OrchestrationMcpToolServiceTests.cs` inklusive StartFailed-Fällen erkennbar).**

**Residualbefund 8 [niedrig] — AK-Nummerierung in Doku: nicht erneut geprüft, da rein dokumentarisch.**

### review-code.md (Code-Review)

**Befund 1 [kritisch] — Releases sofort wieder fällig, keine faire Zustellchance: TEILWEISE BEHOBEN.**
- Behoben für die Einzelinstanz: `ReleaseBackoffUntilUtc` folgt der `RetryDelay`-Staffel 30s → 2min → 10min → 30min (Cap) inklusive Jitter 0–3000ms (`ScmWorkOrderStore.cs:107-120`, `:499-502`, `:519-524`). Der Schnellloop-Test von einst ist umgeschrieben: Dieselbe Instanz kann nicht sofort erneut reservieren (`ScmWorkOrderStoreTests.cs:320-345`).
- Andere Instanzen werden wirklich nicht verzögert: `NextAttemptUtc = NULL` im Release und die Backoff-Bedingung ist owner-selektiv im WHERE (`:431-433`) — fachlich korrekt und im Test belegt (`:318-319`, `:321-323`).
- **Nicht behoben für den Mehrinstanzen-Normalfall — siehe N1.** Zusätzlich ist der Owner-String client-deklariert (N2).
- Diagnose-Überlagerung und `NextAttemptUtc`-Endzustandsinkonsistenz (alter Minor-Befund 6) sind mitbehoben: terminal `NextAttemptUtc = NULL`, `ReleaseBackoffUntilUtc = NULL` (`:513-520`).

**Befund 2 [wichtig] — v1-Vertragssemantik inkompatibel: TEILWEISE / ALS PRODUKTENTSCHEIDUNG DOKUMENTIERT.**
- Die XML-Vertrags- und Client-Kommentare sind jetzt ehrlich und vollständig (`ScmWorkOrderPullContracts.cs:6-12, 40-41, 91-96`; `ScmWorkOrderPullClient.cs:61-71`). Die Begründung „v1 bleibt, weil die Zählung eine reine Servereigenschaft ist, vor der kein Versionswechsel bewahren könnte" ist stichhaltig.
- `OrderStatus` ist ein additives Feld mit Default `null` in der Release-Antwort (`ScmWorkOrderPullContracts.cs:104-107`; Endpoint `ScmWorkOrderEndpoints.cs:119-120`): alte Clients ignorieren es (System.Text.Json-Neutralität vorausgesetzt — die Contracts verwenden Optionslos-Deserialisierung, unbekannte Felder werden standardmäßig ignoriert); neue Clients mit altem Server erhalten `null`. Formatseitig rückwärtskompatibel: ja. Klassischer Pull bleibt funktionsfähig und loggt terminal sogar warnend (`ScmWorkOrderPullService.cs:241-242`, smart analog).
- **Unverändert semantisch entschieden gegen die Erstreview-Empfehlung:** Die Endlichkeit gilt weiterhin auch für Classic-Aufträge (jetzt explizit als Gleichlauf getestet, `ReleaseCountingAppliesEquallyToClassicAndSmartOrders`). Das ist eine bewusste, dokumentierte Produktentscheidung, keine versehentliche Regression — aber sie bleibt eine Verhaltensänderung für Bestandsinstallationen und sollte in den Release-Notes stehen.

**Befund 3 [wichtig] — Strict-Typloch: BEHOBEN** (siehe Plan-Residualbefund 2 oben; identischer Sachverhalt).

**Befund 4 [wichtig] — Zuordnungsdiagnose-Lebenszyklus: TEILWEISE BEHOBEN.**
- Begrenzung: harte Obergrenze 50 mit Verdrängung des ältesten Eintrags nach `SinceUtc` (`SmartOrchestrationRuntimeStatus.cs:137-143, 159-166`). Korrekt implementiert; FIFO-Charakter gegeben, solange `SinceUtc` monoton genug ist — bei Gleichstand willkürlich, aber harmlos. O(n·Limit) im schlimmsten Fall bei n≤51 irrelevant.
- Instanzlokale Kennzeichnung: Alle Meldungen sagen jetzt „auf dieser Installation" und erklären den Mehrinstanzen-Zusammenhang ohne Jargon (`MultiInstanceHint`, `:71-73`).
- **Nicht behoben:** Die strukturelle Fehlpositiv-Quelle bleibt — jede nicht zuständige Instanz meldet weiterhin ein „Zuordnungsproblem" im eigenen RuntimeStatus, auch wenn das Ereignis auf einer anderen Instanz erfolgreich verarbeitet wird. Die Heilung hängt weiterhin an exakt derselben erneuten Ingestion auf derselben Instanz; nach App-Neustart/terminalem Serverzustand bleibt der Endzustand in der App unsichtbar. Die neue ehrliche Wortwahl mildert das ab (der Anwender liest korrekt „auf dieser Installation"), aber der Zähler in der Statusanzeige kann im Mehrinstanzenbetrieb weiterhin dauerhaft ungesunde Normalität anzeigen. — Bewertung: **niedrig bis mittel, als dokumentierte Grenze akzeptabel**, weil die Alternativen (serverseitige Zustandsableitung) einen eigenen größeren Eingriff bedeuten.

**Befund 5 [wichtig] — Testlücken: ÜBERWIEGEND BEHOBEN.**
- Neuer HTTP-Endpunkt-Lifecycle-Test existiert (`ScmWorkOrderPullEndpointTests_ReleaseLifecycle.cs`), inklusive mehrerer unterschiedlicher Owner (`app-{attempt}`) und Cross-Owner-Abholung (`app-b`, Zeile 106).
- Classic/Smart-Gleichlauf getestet; Crash-Loop getestet; Diagnose-Nichtüberlagerung getestet.
- **Verbliebene Lücke:** Kein Test prüft die Round-Robin-Umgehung der Dämpfung (siehe N1) — im Gegenteil, der Test `:321-323` belegt die sofortige Abholbarkeit durch eine andere Instanz als gewollte Eigenschaft, ohne den dahinterliegenden Systemzusammenhang zu problematisieren. Kein Test für variierende Owner-Strings.

**Befund 6 [minor] — veraltetes NextAttemptUtc in terminalen Release-Zeilen: BEHOBEN** (`:514`, terminal NULL).

---

## Neue Befunde dieser Iteration

### N1 [hoch] Die Owner-Dämpfung ist im Mehrinstanzen-Normalfall wirkungslos: Round-Robin falscher Instanzen löscht die Sperrfrist jeweils sofort

**Ort:** `server/Softwareschmiede.StatusServer/Scm/ScmWorkOrderStore.cs:486-527` (Release), `:420-436` (Reserve-WHERE), Spalten `LastReleaseOwner`/`ReleaseBackoffUntilUtc` (`ScmWorkOrder.cs:101-108`).

**Befund:** Die Dämpfung kennt genau einen einzigen `LastReleaseOwner`. Sobald Instanz B freigibt, wird `LastReleaseOwner` auf B überschrieben — die Sperrfrist von Instanz A existiert danach nicht mehr. Ablauf mit zwei oder mehr nicht zuständigen Instanzen:

1. A claimt, released → `LastReleaseOwner=A`, Backoff A 30 s.
2. B claimt sofort (B ≠ A, zulässig und gewollt), released → `LastReleaseOwner=B`; **As Backoff ist gelöscht.**
3. A kann sofort wieder claimen — ganz ohne Zeitverlauf.

Zwei falsche Instanzen verbrauchen so alle acht Versuche im Wechsel, gebremst allein durch ihren Pull-Takt (~1 Minute): Terminal in grob 4–8 Minuten. Mit drei oder mehr falschen Instanzen entsprechend schneller. Der Test `ScmWorkOrderStoreTests.cs:321-323` bestätigt genau diese Sofort-Abholbarkeit durch die andere Instanz — als erwünschte Fairness-Eigenschaft, ohne den Zusammenhang zu erkennen.

**Warum hoch und nicht mittel:** Der Mehrinstanzenfall ist das Designzentrum dieses Schritts. In einer typischen Installation mit N Instanzen, von denen nur eine das Projekt besitzt, sind N−1 Instanzen „falsch" — Round-Robin ist kein exotisches Fehlerbild, sondern der Normalfall, sobald mehrere Apps denselben Statusserver pollen. Eine zuständige Instanz, die wenige Minuten offline/neustartend/überlastet ist, verliert den Auftrag weiterhin terminal an die manuelle Requeue-Pflicht. Die Einzelinstanz-Dämpfung (der laute Fall aus dem Erstreview) ist gelöst; der verteilte Kernfall nicht. Die Endlichkeit selbst (kein Endlos-Loop) ist davon unberührt und gilt — es geht allein um die faire Zustellchance.

**Korrekturrichtung:** Serverseitig eine kleine Tabelle/JSON-Spalte der zuletzt freigebenden Owner mit ihren individuellen Sperrfristen (z. B. begrenzt auf die letzten ~8 Owner je Auftrag) und die Reserve-WHERE gegen diese Menge prüfen; alternativ als Minimalkorrektur die Sperrfrist owner-übergreifend auf den Auftrag anwenden, sobald mehr als ein unterschiedlicher Owner freigegeben hat (erfordert ebenfalls Persistenz der Owner-Menge). Beides erfordert eine kleine Migration — die ohnehin schon für `LastReleaseOwner`/`ReleaseBackoffUntilUtc` angelegte Migration `ScmWorkOrderReleaseFairness` zeigt, dass der Mechanismus dafür existiert. Zusätzlich Round-Robin-Test mit zwei/drei falschen Instanzen ohne Zeitverlauf: Der Auftrag darf nicht ohne Zeitprogression terminal werden.

### N2 [niedrig] Die Dämpfung beruht auf einem client-deklarierten Owner-String

**Ort:** `ScmWorkOrderEndpoints.cs:99-118` — `request.InstanceId` ist frei client-wählbar (nur Format validiert); token-authentifiziert ist nur die Consumer-Art, nicht die Instanzidentität.

**Befund:** Ein defekter oder böswilliger Client mit gültigem Relay-Token kann die `InstanceId` je Zyklus variieren und die Dämpfung vollständig umgehen. Ein normaler Defekt ist unwahrscheinlich, weil die InstanceId über `GetOrCreateRemoteStatusInstanceIdAsync` stabil persistiert wird (`ScmWorkOrderPullService.cs:88`). Ein Angreifer mit Token kann ohnehin Schlimmeres (Aufträge fremdcompleten wäre durch Owner-Bindung zwar begrenzt, aber DoS durch Dauerclaimen ist möglich) — die realistische Einordnung ist daher: keine neue Angriffsfläche, aber eine dokumentierte Vertrauensgrenze, die im Kommentar (`ScmWorkOrder.cs:101-104`: „Der Server kennt keine Instanzregistrierung") bereits ehrlich benannt ist. Keine Korrektur erforderlich; allenfalls Rate-/Fehlerlimit-Beobachtung in Serverbetriebsdoku aufnehmen.

### N3 [niedrig] Vorsorge-Terminalisierung kann eine zwar langsame, aber erfolgreich arbeitende Instanz am Completion-Rand verlieren

**Ort:** `ScmWorkOrderStore.cs:397-418`.

**Befund:** Läuft die Lease ab, während die verarbeitende Instanz noch ehrlich arbeitet (Lease-Verlängerung unterblieben/zu spät), und ruft irgendeine Instanz in diesem Fenster `TryReserveAsync` mit bereits erreichtem Zählstand 7 auf, wird der Auftrag sofort terminal — eine wenige Sekunden später eintreffende echte `MarkCompletedAsync` scheitert dann am Status. Das ist keine neue Semantik (Lease-Ablauf bedeutete schon immer „Zustellung verloren, Übernahme erlaubt" inklusive Doppelverarbeitungsrisiko), aber die neue Vorsorge macht aus dem bisherigen Doppelverarbeitungs-Randfall einen Terminierungs-Randfall. Praktisch gering, weil sieben vorangegangene verlorene Zustellungen ohnehin ein krankes System anzeigen. Als bekannte Lease-Semantik-Grenze akzeptabel; keine Korrektur erforderlich.

### N4 [mittel] Ungefilterte SCM-Plugin-Nutzung im klassischen Pfad bleibt bestehen

**Ort:** `src/Softwareschmiede/Application/Services/ScmWorkOrderEventIngestionService.cs:64` (klassische Ingestion), `src/Softwareschmiede/Application/Services/ScmEventOrchestrator.cs:228` und `:744` (Providerauflösung in der klassischen Verarbeitung), ferner diverse Monitoring-Dienste (`ScmEventMonitoringService.cs:76`, `ScmBackmergeMonitoringService.cs:47`, `PullRequestMonitoringService.cs:251`, `ScmTaskCompletionMonitoringService.cs:261`).

**Befund:** Der Erstbefund wurde nur für smarte Ingestion und MCP geschlossen — das war auch sein Wortlaut. Dieselbe Defektklasse besteht aber unverändert im Classic-Pfad: Ein ausdrücklich deaktiviertes SCM-Plugin wird dort weiterhin für Aliasvergleich, Verifikation, Hostaktionen und Antworten benutzt. Da „fehlender Eintrag = aktiviert" gilt (`PluginActivationService.IsPluginEnabledAsync`), betrifft das nur ausdrücklich deaktivierte Plugins — also genau die Fälle, in denen der Anwender eine bewusste Entscheidung getroffen hat, die der Classic-Pfad dann ignoriert. Ein legitimer Fall wird durch die Iteration hier nicht falsch gemeldet (kein Regressionsbefund im engeren Sinn), aber die Aktivierungskonsistenz des Gesamtsystems ist halb umgesetzt. Bewusste Scope-Entscheidung oder Folgeaufgabe — sollte entschieden und dokumentiert werden.

### N5 [niedrig] Kein neues regressionsbedingtes Fehlverhalten in den DI-/Harness-Änderungen gefunden — mit einer Einschränkung

Die neue Abhängigkeit `PluginActivationService` ist produktiv registriert (`App.xaml.cs:391`, scoped — konsistent zu den übrigen Application-Services, die der MCP-Tool-Service ohnehin schon scoped konsumiert). Die Testharness-Änderungen sind je eine Zeile (Konstruktorargument), kein versteckter Eingriff. Regressionseinschätzung zum Aktivierungsfilter: Weil fehlende Einstellungen als aktiviert gelten, kann kein bislang funktionierender Fall durch die Umstellung fälschlich als Zuordnungsproblem gemeldet werden — außer in Mehrinstanzen-Konstellationen, wo die Meldung jetzt zumindest ehrlich instanzlokal formuliert ist (siehe Befund 4-Rest). **Einschränkung:** Build und Tests wurden in diesem Review nicht ausgeführt; die Compile-Konsistenz der 42 geänderten Dateien (insbesondere die neue `ExecutionStartState`-Enumeration und die Migration `20261222020457_ScmWorkOrderReleaseFairness`) ist plausibel, aber nicht verifiziert. Vor Merge mindestens `dotnet build` der Server- und Hauptprojekte sowie die Store-/Endpoint-Testsuite laufen lassen.

---

## Antworten auf die gestellten Prüffragen (Kurzfassung)

1. **Owner-Backoff:** Implementiert mit Staffel 30s/2min/10min/30min-Cap und 0–3s-Jitter; andere Instanzen werden nicht verzögert — aber die Dämpfung gilt nur für den *einen* zuletzt freigebenden Owner und ist im Round-Robin mehrerer falscher Instanzen wirkungslos (N1). Owner-Variation ist möglich, aber praktisch unwahrscheinlich (N2). Off-by-one korrekt geschlossen: maximal 8 Zustellungen in allen Pfaden.
2. **Endlichkeit:** Garantiert endlich in allen untersuchten Pfaden inklusive Ping-Pong (Zählung ist monoton auftragsweit; einziger Reset ist der bewusste Admin-Requeue). Genau-einmal-Zählung der Lease-Übernahme korrekt.
3. **Aktivierungsblindheit:** In smart Ingestion und MCP vollständig behoben; klassischer Pfad weiterhin ungefiltert (N4).
4. **ALREADY_ACTIVE/START_FAILED:** Behoben und ehrlich, inklusive start_cli; Vererbungstrick der `PluginConfigurationException` schließt das Typloch zuverlässig.
5. **Zuordnungsdiagnose:** FIFO-50 korrekt implementiert; instanzlokale Kennzeichnung sinnvoll und ehrlich; strukturelles Mehrinstanzen-Fehlpositiv bleibt als dokumentierte Grenze.
6. **Vertrag:** `OrderStatus` ist echt additiv und rückwärtskompatibel; klassischer Pull unverändert funktionsfähig (nur zusätzliches Warn-Log). Die semantische Endlichkeits-Entscheidung auch für Classic ist jetzt zumindest ehrlich dokumentiert und getestet — Release-Notes-Pflicht.
7. **Regressionen:** Keine neuen Fehlklassifikationen legitimer Fälle gefunden; der Aktivierungsfilter ist default-aktiviert-sicher. Einziges strukturelles Regressionsrisiko bleibt das (bereits im Erstreview benannte, nun gemilderte) Mehrinstanzen-Fehlpositiv in der Statusanzeige.

## Fazit

Die Iteration ist qualitativ hochwertig und behebt den größten Teil der Erstbefunde nachweisbar am Code. **Freigabe: nein — eine Entscheidung zu N1 ist erforderlich.** Zwei vertretbare Wege: (a) die Owner-Mengen-Dämpfung serverseitig nachziehen (empfohlen, kleine Migration, der Mechanismus steht schon), oder (b) N1 ausdrücklich als dokumentierte, akzeptierte Grenze in Plan/Serverdoku festhalten — dann aber mit ehrlicher Einschätzung, dass die „faire Zustellchance" im Mehrinstanzen-Normalfall vom Pull-Takt und nicht von der Dämpfung getragen wird. Danach ist der Schritt aus Sicht dieses Reviews abschlussfähig; N4 kann als Folgeaufgabe ausgelagert werden.
