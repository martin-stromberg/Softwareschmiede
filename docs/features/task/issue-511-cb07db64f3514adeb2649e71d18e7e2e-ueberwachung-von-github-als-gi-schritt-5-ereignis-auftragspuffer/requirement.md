# Anforderung – Schritt 5: Transformation in das generische SCM-Ereignismodell und persistenter SCM-Arbeitsauftrags-Puffer

## Verbindliche Kundenanforderung (unverändert aus `project-plan.md`)

### Schritt 5: Transformation in das generische SCM-Ereignismodell und persistenter SCM-Arbeitsauftrags-Puffer

**Beschreibung:**
Validierte GitHub-Webhooks (aus Schritt 3) sollen in ein generisches, SCM-neutrales Ereignismodell transformiert und als persistente SCM-Arbeitsaufträge in der Statuswebanwendung abgelegt werden. Mindestens zu verarbeiten sind die Ereignisse: Issue erstellt (`issues`, Aktion `opened`), Kommentar erstellt (`issue_comment`, Aktion `created` — auf Issues und Pull Requests) sowie Pull Request erstellt (`pull_request`, Aktion `opened`); andere Aktionen (`edited`, `reopened`, `synchronize` u. a.) sind ausdrücklich nicht im Umfang. Das generische Modell soll — sofern fachlich deckungsgleich — das bereits vorhandene provider-neutrale SCM-Wertobjektmodell der Softwareschmiede wiederverwenden, statt ein paralleles Modell zu schaffen; dazu ist das Modell ggf. so zu verorten, dass beide Anwendungen es nutzen können. Die Transformation erfolgt vollständig innerhalb der GitHub-Anbindung auf dem Server: Die Softwareschmiede darf zu keinem Zeitpunkt GitHub-spezifische Webhook-Payloads verarbeiten. Die Transformation muss Ereignisse so abbilden, dass ihre Identität mit der bisherigen pull-basierten Beobachtung desselben Inhalts konsistent ist (inhaltsbasiert, versionsbewusst) — das ist die Grundlage für die Deduplizierung in Schritt 9. Ein SCM-Arbeitsauftrag ist ein Transport-Puffer der Statuswebanwendung und begrifflich strikt von den Aufgaben (WorkItems) der Softwareschmiede zu trennen: Aus einem Arbeitsauftrag entsteht erst innerhalb der Softwareschmiede eine tatsächliche Bearbeitung. Jeder Arbeitsauftrag enthält mindestens: eindeutige Identifikation, SCM-Typ, Repository-Identifikation (unter Nutzung der Zuordnung aus Schritt 4, inkl. Unterscheidung der App-Instanz), Ereignistyp, Referenz auf das Ursprungselement, Zeitstempel des Ereignisses, Bearbeitungsstatus sowie die Ereignisdaten im generischen Modell (Roh-Payload optional zu Diagnosezwecken). Die zugehörige App-Installation ist Teil der Auftragsidentifikation — die Meldungsverteilung muss je App-Instanz nachvollziehbar und bestätigbar sein; Aufträge werden nicht instanzübergreifend zusammengefasst. Der Bearbeitungsstatus unterstützt mindestens `Pending`, `Running`, `Completed`, `Failed`; das Statusmodell-Mapping ist bestätigt und verbindlich: Das grobe Modell ist reine Transport-/Puffersemantik (`Pending` = frei, `Running` = reserviert/in Bearbeitung, `Completed`/`Failed` = Endmeldung der App); die feineren app-internen Zustände werden nicht auf den Server gespiegelt, die App bildet beim Abschluss auf den groben Endstatus ab. Retry und Retention sind bestätigt und verbindlich: gestufte Retry-Staffel analog der App (30 s/2 min/10 min/30 min + Jitter) mit begrenzter Maximalversuchszahl, danach dauerhaft `Failed` mit Diagnose; abgeschlossene Aufträge werden nach 30 Tagen aufgeräumt. Arbeitsaufträge werden dauerhaft gespeichert, bis sie erfolgreich verarbeitet wurden — der Empfang und die Pufferung hängen in keiner Weise davon ab, ob eine Softwareschmiede gerade läuft: Eingehende Ereignisse dürfen nicht verloren gehen, wenn keine App verfügbar ist. Das Modell und der Eingangsweg sind SCM-neutral zu gestalten: Ein künftiges weiteres SCM-System muss denselben Verarbeitungsweg nutzen können, indem es ausschließlich Authentifizierung, Ereignisempfang/-abruf und Transformation bereitstellt, ohne dass die zentrale Arbeitsauftragsverwaltung angepasst werden muss. Die Architektur muss außerdem die spätere Unterstützung weiterer GitHub-Ereignisse ohne grundlegende Umstrukturierung ermöglichen. Als dokumentierte Annahme (vom Anwender bestätigt) gilt: Die Webhook-Payloads der drei im Umfang befindlichen Ereignisse enthalten ausreichende Informationen (Titel, Text, Autor, Repository-/Referenzdaten) — es wird zunächst kein serverseitiges Nachladen von GitHub-Ressourcen umgesetzt; die in Schritt 1 geschaffene Installationstoken-Fähigkeit erlaubt eine spätere Ergänzung ohne Architekturänderung.

**Akzeptanzkriterien:**

- Aus jedem validen Ereignis der Typen `issues.opened`, `issue_comment.created` (Issues und PRs) und `pull_request.opened` entsteht genau ein persistenter SCM-Arbeitsauftrag im Status `Pending` mit allen geforderten Mindestfeldern.
- Die erzeugten Ereignisdaten liegen im generischen SCM-Modell vor; kein GitHub-spezifischer Payload ist für die Weiterverarbeitung erforderlich.
- Die erzeugte Ereignisidentifikation ist konsistent mit der Identifikation, die der bisherige Pull-Weg für denselben Inhalt erzeugen würde.
- Die zugehörige App-Installation ist Teil der Auftragsidentifikation; die Meldungsverteilung ist je App-Instanz nachvollziehbar.
- Arbeitsaufträge überleben einen Neustart der Statuswebanwendung und bleiben erhalten, bis sie erfolgreich verarbeitet wurden; deren Annahme und Speicherung funktioniert auch, wenn niemals eine Softwareschmiede verbunden ist.
- Der Bearbeitungsstatus umfasst mindestens `Pending`, `Running`, `Completed`, `Failed`; Retry-Staffel mit Maximalversuchszahl und 30-Tage-Retention sind umgesetzt.
- Das Auftragsmodell ist SCM-neutral (kein GitHub-Bezug in der zentralen Auftragsverwaltung); ein gedankliches zweites SCM-System müsste nur Authentifizierung, Empfang und Transformation ergänzen (nachgewiesen z. B. durch Architekturprüfung/Tests der Trennschichten).

**Abhängigkeiten:** 3, 4

**Betroffene Bereiche:** StatusServer (Persistenz, Transformation, Auftragsverwaltung), geteilte Verträge (generisches SCM-Modell)

## Fachliche Zusammenfassung

Der StatusServer wird so erweitert, dass signaturvalidierte GitHub-Webhooks der drei freigegebenen Ereignisarten vollständig serverseitig in das vorhandene provider-neutrale `ScmEventObservation`-Modell überführt und als persistente, SCM-neutrale Transport-Arbeitsaufträge gespeichert werden. Die Aufträge sind je App-Installation getrennt identifizierbar, überleben Server-Neustarts und bilden mit Status, Retry und Retention den späteren HTTP-Pull-Abholweg vor.

## Fachlicher Scope

- **Verarbeitungseinheit:** Genau ein validiertes GitHub-Webhook-Ereignis der Typen `issues.opened`, `issue_comment.created` (Issue oder Pull Request) oder `pull_request.opened`, jeweils bezogen auf genau eine zugeordnete GitHub-App-Installation und genau einen SCM-Arbeitsauftrag.
- **Auslösende Ereignisse:** Öffentlicher HTTP-POST des bereits bestehenden Webhook-Endpunkts mit gültiger HMAC-Signatur und passendem `X-GitHub-Event`/`action`.
- **Erwartete Wirkung:** Persistent sichtbarer SCM-Arbeitsauftrag im Status `Pending` mit generischem Ereignismodell, installationsspezifischer Identität, konsistentem `EventKey`/`ContentKey` sowie nachvollziehbarer Status-/Retry-/Retention-Semantik. Die Wirkung ist für nachgelagerte Systeme über die Persistenz und spätere Abholschnittstelle sichtbar; eine Abhol-API ist ausdrücklich nicht Teil dieses Schritts.
- **Umgang mit fehlenden Objekten:** Eine benötigte Installation↔Repository-Zuordnung aus Schritt 4 wird **wiederverwendet**; fehlt sie, wird die Zustellung nicht als erfolgreich verarbeitet quittiert (5xx bzw. keine fachliche Auftragsanlage), damit keine unvollständige Identität entsteht. Roh-Zustellbeleg und Auftrag entstehen atomar oder gar nicht. Bereits vorhandene Zustellungen bzw. fachlich identische Aufträge werden **wiederverwendet/dedupliziert**. Nicht unterstützte Aktionen werden nach durabler Rohablage **verworfen** (kein Auftrag).
- **Scope-Ausschlüsse:** Keine Abholschnittstelle/atomare HTTP-Reservierung (Schritt 6), keine App-Integration (Schritt 7), kein Nachladen von GitHub-Ressourcen, keine weiteren Aktionen wie `edited`/`reopened`/`synchronize`, keine UI.

## Betroffene Klassen und Komponenten

- `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs` (Wiederverwendung ohne Parallelmodell)
- `server/Softwareschmiede.StatusServer/Data/StatusServerDbContext.cs` (neues DbSet und Indizes)
- Neue serverseitige SCM-neutrale Entität/Status/Services für den Arbeitsauftrags-Puffer
- Neue GitHub-seitige Transformationskomponente im StatusServer
- `GitHubWebhookIngestionService` und `GitHubWebhookEndpoints` (Integration in den validierten Eingangsweg)
- Entity-Framework-Migration und StatusServer-Tests

## Implementierungsansatz

Der StatusServer referenziert die vorhandene Vertragsassembly `Softwareschmiede.Plugin.Contracts` direkt; das SCM-Wertobjektmodell wird nicht kopiert oder verschoben. Ein SCM-neutraler Auftragsspeicher verwaltet persistente Aufträge mit groben Transportstatuswerten `Pending`/`Running`/`Completed`/`Failed`, Lease-Feldern für die spätere atomare Reservierung, Retry-Feldern und 30-Tage-Aufräumlogik. Ein GitHub-spezifischer Transformer bildet ausschließlich die drei freigegebenen Webhook-Formen auf `ScmEventObservation` ab; die durable Webhook-Entgegennahme persistiert Rohbeleg und Auftrag in einer Transaktion.

## Konfiguration

Keine neue Benutzer- oder Administrationskonfiguration. Fachliche Konstanten (Retry-Staffel, Maximalversuche, Retention) liegen im SCM-neutralen Auftrags-Service. Der Retention-Hintergrunddienst läuft serverseitig automatisch.

## Offene Fragen

Keine fachlich blockierenden Fragen. Nicht vom Anwender konkret zahlenmäßig festgelegt ist nur die Maximalversuchszahl; implementiert wird eine konservative, dokumentierte Konstante von acht Verarbeitungsversuchen, weil die Anforderung ausdrücklich nur eine begrenzte Zahl verlangt.
