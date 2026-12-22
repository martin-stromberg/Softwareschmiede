# Plan-Review (Advocatus Diaboli): Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Geprüfter Plan: `project-plan.md` (Stand 2026-12-21)
Review-Datum: 2026-12-21, Branch `projekt-ereignisverarbeitung`
Methode: Kreuzverhör nach plan-review-Skill; alle behaupteten Schwächen wurden vor Erhebung gegen den Code in `src/` und `server/` geprüft.

---

## 1. Kontextverständnis

Der Plan gliedert sieben Schritte entlang der Pipeline Server (1) → Pull/Aktivierung (2) → Host-Kontinuität (3) → Projektzuordnung/Schalter/Plugins (4) → Prompt/Skill-Vertrag (5) → Batching (6) → End-to-End-Nachweis (7). Die Bestandsaufnahme ist überwiegend sauber belegt; zentrale Befunde (Fanout-Verwaising, Zertifizierungslücke, Catch-Block-Escape, Plugin-Blindheit) habe ich stichprobenartig im Code verifiziert — sie stimmen. Eine inventory-Behauptung ist dagegen **faktisch falsch** (siehe 2.1). Der Plan hat genau einen systematischen blinden Fleck, der zwei Schritte betrifft und die Schutzmaßnahme FA-7 unterläuft, bevor sie existiert — das ist der kritische Befund dieses Reviews.

---

## 2. Annahmen-Verhör

### 2.1 Die Behauptung „Ergänzungsprompt geht bei Wiederaufnahme verloren" ist widerlegt — die Begründung von Schritt 5 ist teilweise falsch

Inventory (`prompts-plugins-worker.md:44`) und Plan (Schritt 5, „Zweitens") behaupten, der Ergänzungsprompt wirke nur im Initialprompt und verliere „bei Session-Wiederaufnahme und Batching" seine Wirkung. **Code-Prüfung** (`ProjectOrchestrationSessionHost.cs:913-918`): Der Initialprompt — inklusive der geladenen globalen und projektbezogenen Ergänzungsprompts (`globalPrompt`, `projectPrompt`, Zeilen 776-777) — wird **bei jedem** `EnsureSessionAsync` zugestellt, also auch nach erfolgreichem `session/load` (`restarted = true`) und nach Neuaufbau. Die Zustellung ist nicht an `restarted || rebuilt` gekoppelt; sie steht unbedingt am Ende des Startpfads. Der Wiederaufnahme-Teil der Behauptung ist damit falsch.

**Was trotzdem stimmt:** Batch-Prompts (`OrchestrationPromptComposer.BuildBatchPrompt`, verifiziert Z. 165-235) enthalten den Ergänzungsprompt nicht, und er steht weder im Systemprompt noch in AGENTS.md — er ist eine einmalige User-Turn-Nachricht, deren Steuerungswirkung über langlebige Sessions und viele Turns abnimmt. Das Ziel von Schritt 5 AK2 bleibt berechtigt, aber die diagnostische Grundlage ist zum Teil falsch. **Konsequenz:** Wer auf Basis der falschen Diagnose baut, riskiert eine Lösung am falschen Hebel (Zustellhäufigkeit statt Verankerung im Systemprompt/AGENTS.md-Profil). Der Plan hätte die Diagnose vor Übernahme aus der Inventory verifizieren müssen — er hat sie ungeprüft verschärft („faktisch wirkungslos bzw. brüchig").

### 2.2 Ist das clientseitige Batching so robust wie behauptet? — Ja, aber die Leerstelle liegt woanders als der Plan suggeriert

`CreateDeliveryBatchAsync` (≤32 Ereignisse/≤1 MiB, sequenzgetreu, transaktional) und Boundary-Schutz sind wie beschrieben implementiert. Die Inventory ist hier ehrlich: Batchbildung ist **verfügbarkeits-, nicht zeitgetrieben** (inventory Z. 127). Da der Pull jede Minute einzeln ingestiert und die Ingestion sofort `NotifyEventIngestedAsync` auslöst, wird das erste Ereignis typischerweise zugestellt, bevor das zweite überhaupt eingetroffen ist — das „Batching" ist im Normalbetrieb ein Batch der Größe 1. Schritt 6 erkennt das korrekt als Kandidatenursache. Keine unbelegte Annahme, aber: Die geforderte „Ursachenanalyse" (Schritt 6 AK1) ist größtenteils schon durch die Inventory beantwortet — der Schritt ist kleiner als er aussieht. Kein Mangel, aber auch kein Eigenwert; er hätte als Teil von Schritt 4/5 geplant werden können.

### 2.3 Lease-Retry-Staffel serverseitig ausreichend? — Für Abstürze ja, für Dauerversagen nein, und der Plan ignoriert das Endstatus-Loch

Verifiziert: `MaxAttempts = 8` (`ScmWorkOrderStore.cs:17`), danach Endstatus `Failed` ohne weiteren Versuch; `Failed`-Zeilen werden nach 30 Tagen vollständig gelöscht (Z. 516). Ein Auftrag, der achtmal scheitert (z. B. wegen eines dauerhaft unauflösbaren Mehrfachzuordnungs-Konflikts, den der Anwender nicht behebt, weil er ihn nie sieht), verschwindet nach spätestens 30 Tagen **spurlos**. Das verletzt die projekteigene Regel „kein lautloser Verlust" — und kein Akzeptanzkriterium der Schritte 1-4 verlangt eine anwenderseitige Sichtbarkeit serverseitig endgültig fehlgeschlagener Aufträge. Schritt 4 AK6 streift das Thema („statt nur serverseitig freigegeben/fehlgeschlagen zu sein"), aber nur clientseitig für Zuordnungsfehler, nicht den serverseitigen Endstatus nach Retry-Erschöpfung. **Unbelegte Annahme des Plans:** dass das Lease-Protokoll als „tragfähiges Fundament" unverändert bleiben kann — für den Dauerversagensfall ist es das nicht.

### 2.4 `NotApplicable`-Release ist ein Endlos-Loop für nie zuständige Ereignisse

Verifiziert an `SmartOrchestrationIngestionService` (inventory Z. 78-80): Kein lokaler Kandidat → `NotApplicable` → **Release** an den Server. Ein freigegebener Auftrag geht zurück auf `Pending` und wird beim nächsten Pull erneut geliefert — und erneut freigegeben, minütlich, unbegrenzt, denn für ein Repository ohne lokales Projekt wird *niemals* eine Instanz zuständig sein (Einzelplatz-Installation!). Die Inventory-Formulierung „wird serverseitig anderweitig zustellbar" unterstellt eine Multi-Instanz-Realität, die es beim Nutzer nicht gibt. Folge: Dauer-Loop ohne Verarbeitung, ohne Sichtbarkeit, ohne Ende. Schritt 4 AK6 fordert Sichtbarkeit, aber kein Kriterium beendet den Loop (z. B. clientseitiges `Failed`/`Completed` mit Begründung nach N Zustellungen oder serverseitiges NotApplicable-Ack). **Der Plan baut die Sichtbarkeit, aber nicht das Verhalten.**

---

## 3. Entscheidungs-Verhör

### 3.1 KRITISCH: Die Platzierung des per-Projekt-Schalters in Schritt 4 kommt zu spät — die eigenen Schritte 1 und 2 unterlaufen FA-7, bevor der Schalter existiert

Die Planbegründung (Abschnitt 5): „alle Schritte, die kontrollierte Tests brauchen (5, 6, 7), liegen ohnehin nach Schritt 4". **Das ist nachweislich falsch.** Zwei frühere Schritte verarbeiten reale Ereignisse in der produktiven Testinstallation, bevor irgendein Projekt-Schalter existiert:

1. **Schritt 1, AK6** verlangt das Deployment des nachrüstenden Servers auf `mstromberg.ddns.net`. Sobald die Fanout-Nachrüstung/Reconciliation-Nachrüstung live ist, werden Smart-Aufträge erzeugt. Der Nutzer besitzt bereits ein Smart-Token (Workaround aus #586 wurde in der Erprobung angewandt — Positivbefund: „Die Grundkette funktionierte nach dem Token-Fix erstmals End-to-End"). Die Nachrüstung beginnt also sofort, nicht erst bei einer zukünftigen Token-Registrierung.
2. **Schritt 2, AK6** verlangt die externe Verifikation: Aktivierung und Pull gegen den produktiven Server in der Testinstallation des Nutzers. Zu diesem Zeitpunkt existiert **kein** Projekt-Schalter (Schritt 4), **kein** korrigierter Plugin-Resolver (#587 — Copilot-Fallback wählt aktivierungs- und projektblind!) und **kein** reparierter Host/keine SQLite-Resilienz (Schritt 3). Die Ingestion ordnet Ereignisse **aller** aktiven lokalen Repositories zu — FinanceManager eingeschlossen. Jedes in diesem Zeitraum eintreffende oder nachgerüstete Issue-/Kommentar-/PR-Ereignis wird orchestriert, startet Aufgaben mit dem falschen Plugin und kann Branches/PRs in produktiven Repos erzeugen.

Der eigenen Logik des Plans („ein toter Host macht jede Korrektheit wirkungslos" — Schritt 3 vor 4) folgend hätte umgekehrt gelten müssen: **Ein fehlender Verarbeitungsausschluss macht jede frühe externe Verifikation unkontrollierbar.** Der per-Projekt-Schalter ist nicht fachlich an die Ingestion gekoppelt — als simpler persistierter Flag mit Abfrage in der Ingestion wäre er in wenigen Stunden als eigener Vorlauf-Schritt (oder als Teil von Schritt 1/2) baubar, genau wie es FA-7 intendiert („so dass bei den Tests nur dieses Repo verarbeitet wird"). Die Begründung „künstlich klein und ohne Zuordnungslogik nicht testbar" greift nicht: Die Zuordnungslogik existiert bereits vollständig; der Schalter ist ein zusätzlicher Filter an einer existierenden, getesteten Stelle.

### 3.2 KRITISCH: Kein Backfill-Horizont — die Nachrüstung kann die gesamte Repository-Historie in den Smart-Stream kippen

Schritt 1 AK2 verlangt: „Die Reconciliation stellt verpasste Ereignisse auch für Consumer-Arten nach, die zum ursprünglichen Ereigniszeitpunkt nicht existierten." Verifiziert am Ist-Stand: Das Scanfenster startet bei `RepositoryLinkedUtc` (`GitHubWorkOrderReconciliationService.cs:71-73`). Wenn die Nachrüstung pro Consumer-Art ein eigenes Fenster oder eine Zurücksetzung des Fensters implementiert — der naheliegende Weg —, dann beginnt der Scan für `SmartOrchestration` bei der Verknüpfung der Repositories, also **Monate in der Vergangenheit**. Die Dedupe ist consumer-spezifisch (`consumer/{kind}/…`, `ScmWorkOrderStore.cs:47-58`) — die klassische Verarbeitung der gleichen Ereignisse schützt **nicht** vor Smart-Nachrüstung. Ergebnis: Jede historische Issue-Neuanlage, jeder Kommentar, jeder PR aller Repositories des Nutzers wird als neuer Smart-Arbeitsauftrag erzeugt — hunderte bis tausende Aufträge — und bei aktiviertem Smart-Modus dem Orchestrierer zugestellt, der sie mit einem dafür nie gedachten Regelwerk „bewertet" und mutierende Aktionen (Aufgabenstarts!) auslöst. Kombiniert mit 3.1 ist das der worst case des Projekts: massenhafte ungewollte Aufgaben in produktiven Repos, ausgelöst durch den allerersten Schritt.

Der Plan benennt keine der naheliegenden Begrenzungen: kein Start-Watermark („nur Ereignisse nach Bereitstellungszeitpunkt"), keine Begrenzung des Nachrüstungsfensters, keine Härtung der Reconciliation gegen Massenanlage, keine Überlegung, ob verwaiste Altereignisse überhaupt fachlich gewollt sind (ein drei Monate alter Kommentar ist keine zu verarbeitende Aufgabe mehr). Das ist keine Implementierungsdetail-Frage — es entscheidet, ob Schritt 1 gefahrlos deploybar ist.

### 3.3 Umgang mit den bereits verwaisten Bestandsereignissen der Erprobung — ungeklärt

Das ursprünglich verwaiste Assignment-Ereignis vom 2026-12-20 liegt hinter dem fortgeschrittenen Scanfenster; der Smart-Token existiert bereits, sodass auch der Registrierungs-Trigger aus AK1 nicht mehr feuert. Ob AK2 es heilt, hängt am (undefinierten, siehe 3.2) Nachrüstungshorizont. Der Plan sagt dazu nichts. Fachlich ist die Heilung vermutlich nicht einmal wünschenswert (die Erprobung ist manuell abgeschlossen) — aber dann muss der Plan genau das festlegen statt es dem Zufall der Implementierung zu überlassen.

### 3.4 „Server zuerst" ignoriert die Auto-Update-Realität des produktiven Servers

Verifiziert: Der Status-Server besitzt eine Auto-Update-Infrastruktur (`server/Softwareschmiede.StatusServer/Update/StatusServerUpdateService.cs`, `AutoUpdateApplicationExtensions.cs` — tägliches Prüffenster, `PreserveFile("data/*")`, systemd-Unit). Der Plan verlangt externe Verifikation „Deployment-Zugang zum produktiven Status-Server", sagt aber **nichts** darüber, wie der neue Serverstand den produktiven Server überhaupt erreicht: Welche Update-Quelle/Kanal ist konfiguriert? Zieht der produktive Server automatisch Pre-Releases aus dem Staging-Workflow — dann deployt sich jeder Merge nach staging von selbst innerhalb von 24 h, und das „Deployment" von Schritt 1 ist gar nicht steuerbar, sondern passiert zwangsläufig inklusive aller späteren Serveränderungen? Oder ist die Quelle ein manueller LocalFolder — dann braucht es tatsächlich manuellen Zugang? Das ist keine Kleinigkeit: Es entscheidet, ob die externe Verifikation planbar ist und ob ein fehlerhafter Serverstand unkontrolliert ausgerollt wird. Der Plan behandelt den wichtigsten externen Abhängigkeitspunkt des gesamten Projekts als Schwarze Box.

### 3.5 Fehlendes Rollback für die Server-Datenbank-Migration

`StatusServerDatabaseInitializer` führt `MigrateAsync` beim Start aus (verifiziert Z. 21) — Migrationen laufen auf der produktiven SQLite-DB automatisch beim ersten Start des neuen Stands. Ein fehlerhafter oder nicht rückwärtskompatibler Migrationspfad (z. B. Schemaänderung an `ScmWorkOrders`/Token-Tabelle für die Consumer-Art-Änderbarkeit aus AK4) lässt sich nicht zurückrollen: Der Auto-Updater sichert zwar `data/*` vor dem Update, aber ein *Rollback auf die alte Version mit bereits migrierter DB* scheitert typischerweise an der neueren Schemaversion. Kein Akzeptanzkriterium verlangt Abwärtskompatibilität der Migration oder ein getestetes Backup/Restore vor dem produktiven Deployment. Zusätzliches Risiko: Ein fehlerhafter Serverstand gefährdet nicht nur den Smart-Pfad, sondern die **produktive klassische Nutzung** (Remote-Status, klassische Pulls) — der Plan benennt dieses Risiko für die produktive Verifikation nirgends; Schritt 1 AK5 (Tests grün) ist lokale Absicherung, keine Deployment-Absicherung.

---

## 4. Risiko-Verhör

### 4.1 Produktive Repositories während des Umbaus — das Risiko ist real und unadressiert

Zusammenfassend aus 3.1/3.2: Der Plan erzeugt selbst das Schadenszenario, das FA-7 verhindern soll, und zwar in den Schritten 1-3 — lange bevor der Schalter existiert. Selbst wenn der Smart-Modus in der Testinstallation aktuell deaktiviert ist (offene Frage, siehe unten), verlangt Schritt 2 AK6 ausdrücklich die Aktivierung. Die Schutzlücke ist keine Hypothese, sondern im Plan textuell angelegt.

### 4.2 Hängender Turn ist nicht abgedeckt — Schritt 3 rettet nur tote Hosts, keine lebendig-blockierten

Inventory-Befund (verifiziert): Es gibt **kein Turn-Timeout** im Host; `SendPromptAndWaitTurnEndAsync` blockiert bis zum quittierten Turn-Ende — ein hängender ACP-Turn blockiert alle Folgezustellungen des Projekts unbegrenzt, bei vollständig lebendem Host. Das war exakt der Erprobungsbefund („Worker-ACP-Session erhielt über 19 Minuten keinen einzigen Prompt" — mit lebendem, blockiertem Host). Schritt 3 AK3 verlangt einen Watchdog für „verstorbene Hosts" und „liegengebliebene durable Arbeit" — ob ein lebender, aber turn-blockierter Host als „liegengeblieben" erkannt wird, ist bestenfalls implizit. Die Akzeptanzkriterien nennen Turn-Timeout/Turn-Überwachung nicht. **Der 19-Minuten-Befund — einer der sichtbarsten Schäden der Erprobung — ist im Plan nicht eindeutig adressiert.**

### 4.3 Externe Abhängigkeiten: ungeprüfte Annahmen über Devin-ACP

Die gesamte Nachweisführung hängt an Devin über ACP. Der Nutzer selbst: „Dass Devin den Start wegen eines falschen Protokolls nicht hinbekommen hat, hat von Anfang an einen Schatten auf die smarte Orchestrierung geworfen." Weder Plan noch Inventory klären, ob dieser Erstbefund (Protokollproblem beim Devin-Start) behoben, ein externes Devin-CLI-Problem oder ein Host-Fehler ist. Issue #584 dokumentiert zusätzlich den Protokoll-Bypass (Agent schreibt per `gh` selbst) als Folge des imperativen klassischen Aufbereitungs-Prompts — im smarten Pfad formuliert der Orchestrierer die Prompts selbst; ob das Regelwerk des Nutzers den Bypass verhindert, ist ungeprüft. Der Plan verlässt sich auf „externe Verifikation wird es schon zeigen" — ohne Fallback-Strategie, wenn Devin-ACP sich als instabil erweist (Copilot als Orchestrierer? `SupportsSessionContinuation() => false` bei Copilot verifiziert — Langläufer-Orchestrierung über Copilot ist fraglich).

### 4.4 SignalR-Reconnect-Flut: bewusst ausgelassen — aber mit unbenanntem Nebenrisiko

Der Plan grenzt den Befund explizit aus (Nicht-Ziele). Das ist dokumentiert und damit beantwortet: **bewusst ausgelassen, nicht vergessen.** Aber: ca. 100 MB Logvolumen/Tag und Sekundentakt-Rauschen in derselben produktiven Testinstallation, auf der die gesamte externe Verifikation und die „Zuverlässigkeitsbeobachtung" (Schritt 7 AK4: „kein lautloser Ereignisverlust, Störungen mit verwertbarer Meldung") stattfinden soll. Das Rauschen maskiert genau die Signale, die der Nachweis auswerten muss. Die Aussparung ist vertretbar, die Wechselwirkung mit der Nachweisführung wird aber nicht benannt.

---

## 5. Komplexitäts-Verhör

### 5.1 Die Worker-Skill-Brücke ist unbegründeter Scope

Schritt 5 AK3 verlangt die Skill-Entdeckbarkeit für „Orchestrierer- **und** Worker-Sessions". Der Skill erklärt laut Nutzervorgabe „den Umgang mit den Events" — das ist ausschließlich Orchestrierer-Geschäft. Worker erhalten ihre Anweisungen als konkrete, vom Orchestrierer formulierte `send_prompt`-Aufträge; sie sehen nie ein Ereignis. Der Plan begründet nirgends, warum Worker-Sessions den Skill entdecken müssen. Das treibt die Komplexität spürbar: Die Brücke muss dann nicht nur in die beiden isolierten Orchestrierungs-Homes, sondern zusätzlich in jedes plugin-spezifische Worker-Umfeld (Aufgaben-Klone, unterschiedliche Konfigurationsverzeichnisse je Plugin) — unter der Fail-closed-Namenskollisions-Randbedingung. Eine 80/20-Alternative (nur Orchestrierer-Brücke; Worker erhalten skill-relevante Inhalte über den Orchestrierer-Prompt) wird nicht einmal erwogen. Entweder ist das Scope inflation oder es fehlt die Begründung.

### 5.2 Schritt 4 ist ein Dreier-Pack — gegen die eigene Kleinschritt-Logik

Der Plan verwirft einen eigenen frühen Schalter-Schritt als „künstlich klein", bündelt dann aber drei heterogene Ergebnisse (Projekt-Schalter, Plugin-Auflösung #587, Zuordnungs-Sichtbarkeit) in einem Schritt mit sieben Akzeptanzkriterien. Das erhöht die Merge-Latenz genau des Schrittes, der die Schutzfunktion für alles weitere enthält. Die kohärentere Zerlegung — Schalter als kleiner Vorlauf (vor Schritt 2 extern), Rest als Schritt 4 — wurde nicht betrachtet.

### 5.3 Positivbefund (mit Beleg)

Wo der Plan schlank bleibt, ist er richtig: Schritt 6 ist explizit als Prüf-/Lückenschluss-Schritt statt Neubau deklariert, die bausteinbasierte Strategie (Abschnitt 1) ist durch die verifizierte Inventory gedeckt — durable Ingestion, Lease, Dedupe, Zuordnung sind real so gut wie behauptet (stichprobenverifiziert an `GitHubWebhookIngestionService.cs`, `ScmWorkOrderStore.cs`, `ProjectOrchestrationEventStore`). Kein Neubau-Irrweg erkennbar.

---

## 6. Abhängigkeits-Verhör

- **GitHub-Webhook-Zustellung:** `401`/`400`/`413` am Eingang sind endgültig verlustig (kein GitHub-Retry bei 4xx, inventory verifiziert). Kein Schritt prüft Signatur-/Secret-Fehlschläge als anwendersichtbaren Zustand — ein rotiertes/ungültiges Webhook-Secret produziert lautlosen Totalverlust am allerersten Glied der Kette, während alle sieben Schritte davon ausgehen, dass der Eingang funktioniert. Der Reconciliation-Pfad (6-h-Takt) mildert das ab, fängt es aber nicht zeitnah. Nicht im Scope jeglicher Akzeptanzkriterien.
- **Auto-Update des produktiven Servers:** siehe 3.4 — der wichtigste externe Mechanismus ist unadressiert.
- **Devin-CLI-Updates extern:** Der Session-Modus `smart`, das ACP-Verhalten und das Skill-Format von Devin/Copilot sind externe, sich bewegende Ziele; die Layout-Brücke (Schritt 5) baut auf undokumentierten Ablagekonventionen der Plugins auf. Kein Kontingenzplan.

---

## 7. Vollständigkeits-Verhör

| Thema | Befund |
|---|---|
| Migration/Rollback Server-DB | **fehlt** (3.5) |
| Verwaiste Bestandsereignisse der Erprobung | **ungeklärt** (3.3) |
| SignalR-Reconnect | bewusst ausgelassen, Nebenrisiko unbenannt (4.4) |
| Klassischer Pfad parallel | teilweise abgedeckt: Schritt 5 AK6 verlangt Regressionsschutz, Schritt 1 AK5 serverseitig grüne Tests. **Lücke:** Kein Kriterium prüft die *Koexistenz* im Mischbetrieb (Token-Doppelnutzung ist als Entscheidung in Schritt 2 verortet, aber kein AK verlangt den Nachweis, dass klassischer Push und smarter Pull mit der gewählten Token-Lösung gleichzeitig funktionieren — genau die ursprüngliche Falle). |
| Server-Eingang 4xx-Verlust (Secret-Rotation) | **fehlt** (6) |
| Turn-Hänger | **nicht eindeutig adressiert** (4.2) |
| `NotApplicable`-Dauerloop | **fehlt** (2.4) |
| Server-Endstatus `Failed` nach MaxAttempts | **fehlt** (2.3) |
| Protokoll-Bypass-Befund (#584) | **nicht adressiert** — zwar klassischer Pfad, aber im smarten Pfad ungeprüft (4.3) |

---

## 8. Urteil

### 8.1 Kritische Probleme (Blocker) — 2

**K1 — FA-7-Schutz kommt zu spät; die Schritte 1 und 2 unterlaufen ihn nachweislich selbst.** Die Planbegründung für die Platzierung in Schritt 4 beruht auf einer falschen Tatsachenbehauptung („alle Schritte, die kontrollierte Tests brauchen, liegen nach Schritt 4"). Schritt 1 AK6 (produktives Server-Deployment mit Nachrüstung) und Schritt 2 AK6 (Aktivierung in der produktiven Testinstallation) verarbeiten reale Ereignisse aller Repositories des Nutzers mit dem noch defekten Plugin-Resolver, bevor irgendein Verarbeitungsausschluss existiert. Der Schalter ist technisch nicht an Schritt 4 gekoppelt und als Vorlauf billig zu haben. Der Plan gefährdet in der jetzigen Reihenfolge die produktiven Repositories (FinanceManager u. a.) — genau das, was er verhindern soll. (Belege: Schritt 2 AK6; `SmartOrchestrationIngestionService` ordnet alle aktiven lokalen Repos zu, inventory Z. 78-94; `GetAiFallbackSortKey` Copilot-Bevorzugung `PluginSelectionService.cs:410-419`.)

**K2 — Kein Backfill-Horizont für die Fanout-/Reconciliation-Nachrüstung.** Schritt 1 AK1/AK2 verlangen Nachrüstung ohne jede zeitliche Begrenzung; die consumer-spezifische Dedupe schützt nicht vor erneuter Smart-Anlage klassisch verarbeiteter historischer Ereignisse; der Scanstart liegt bei `RepositoryLinkedUtc`. Ohne definierten Cutoff droht die Massenanlage der gesamten Repository-Historie als Smart-Arbeitsaufträge — im Zusammenspiel mit K1 unmittelbar verarbeitungswirksam. Der Plan muss vor Umsetzungsbeginn von Schritt 1 festlegen, ab wann Ereignisse als nachrüstungswürdig gelten (z. B. nur Ereignisse nach Smart-Token-Registrierung bzw. nach Bereitstellung) und was mit den verwaisten Erprobungsereignissen konkret geschieht. (Belege: `GitHubWorkOrderReconciliationService.cs:71-73`; `ScmWorkOrderStore.cs:47-58`; Schritt 1 AK1/AK2.)

### 8.2 Wesentliche Schwächen (Major) — 6

1. **M1:** Deployment-Weg zum produktiven Server unadressiert (Auto-Update-Realität: wer/was/wann/rollback-fähig?) inkl. fehlender DB-Migrations-Rollback-Betrachtung und fehlendem Schutz der produktiven klassischen Nutzung beim Server-Rollout (3.4, 3.5).
2. **M2:** Falsche Teildiagnose zum Ergänzungsprompt-Verlust bei Wiederaufnahme (2.1) — Lösungshebel von Schritt 5 muss auf Systemprompt/AGENTS.md-Verankerung statt Zustellhäufigkeit ausgerichtet werden.
3. **M3:** Turn-Hänger ohne Timeout nicht eindeutig in Schritt 3 abgedeckt — der 19-Minuten-Erprobungsschaden ist nicht nachweislich adressiert (4.2).
4. **M4:** Serverseitige Endverluste ohne Sichtbarkeit: `Failed` nach `MaxAttempts = 8` inkl. 30-Tage-Löschung sowie der `NotApplicable`-Endlos-Release-Loop bei nie zuständigen Ereignissen (2.3, 2.4) — beides verletzt die projekteigene Kernregel „kein lautloser Verlust".
5. **M5:** Worker-Skill-Brücke unbegründeter Scope; 80/20-Alternative (nur Orchestrierer) nicht erwogen (5.1).
6. **M6:** Devin-ACP-Stabilität und der Protokoll-Erstbefund („falsches Protokoll", Bypass #584) sind unaufgeklärte externe Abhängigkeiten ohne Kontingenzplan, obwohl der gesamte End-to-End-Nachweis darauf ruht (4.3).

### 8.3 Offene Fragen an den Anwender

1. **Ist die smarte Orchestrierung in deiner produktiven Testinstallation aktuell aktiviert oder deaktiviert?** (Bestimmt die Schärfe von K1: Bei aktiviertem Modus beginnt die unkontrollierte Verarbeitung bereits mit dem Deployment aus Schritt 1.)
2. **Wie erreicht ein neuer Serverstand `mstromberg.ddns.net`?** Zieht der produktive Server automatisch (Pre-)Releases über die Auto-Update-Funktion — und wenn ja, aus welchem Kanal — oder erfolgt das Deployment manuell? Hängt vermutlich von deiner Server-Konfiguration ab, nicht aus dem Repo ableitbar.
3. **Sollen historische (vor der Smart-Aktivierung eingegangene) Ereignisse überhaupt orchestriert werden**, oder gilt fachlich „nur Ereignisse ab jetzt"? Das ist eine fachliche Entscheidung, die den Backfill-Horizont (K2) festlegt und nicht aus dem Code ableitbar ist.
4. **Brauchen Worker-Sessions den Skill wirklich**, oder genügt die Orchestrierer-Brücke (Worker erhalten ihre Anweisungen ohnehin als konkrete Prompts vom Orchestrierer)? Die Nutzervorgabe („Skill erklärt den Umgang mit den Events") spricht für Letzteres — die Entscheidung treibt den Aufwand von Schritt 5 erheblich.

---

*Review-Methode: Behauptungen von Plan und Inventory wurden stichprobenartig im Code verifiziert (Fundstellen inline). Die Inventory ist im Übrigen von hoher Qualität — alle geprüften Kernbefunde außer 2.1 ließen sich exakt bestätigen.*
