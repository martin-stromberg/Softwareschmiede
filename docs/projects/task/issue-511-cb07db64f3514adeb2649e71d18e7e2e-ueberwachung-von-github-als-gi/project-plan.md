# Projektplan – Überwachung von GitHub als GitHub-App

## Übersicht

**Projekttitel:** Überwachung von GitHub als GitHub-App (Issue #511)

**Gesamtziel:** Die Softwareschmiede erhält einen dritten, ereignisbasierten Auslösemechanismus: GitHub-Ereignisse (Issue erstellt, Kommentar erstellt auf Issues/PRs, Pull Request erstellt) werden über eine in GitHub registrierte GitHub App per Webhook an die Statuswebanwendung (StatusServer) geliefert, dort validiert, in ein generisches SCM-Ereignismodell transformiert und als persistente SCM-Arbeitsaufträge gepuffert. Die Softwareschmiede holt diese Aufträge abgesichert gegen Parallelbearbeitung ab, verarbeitet sie über ihren vorhandenen generischen Ereigniskern und meldet den Bearbeitungsstatus zurück. Der neue Weg löst den bisherigen Inbox-Abruf ab (Modusauswahl in den Einstellungen), und die Architektur ist so gestaltet, dass zukünftig weitere SCM-Systeme denselben Verarbeitungsweg nutzen können. Am Ende — zusammen mit Issue #495 — sollen alle Repositories ihre Ereignisse melden.

**Betroffene Bereiche:**

- **StatusServer** (`server/Softwareschmiede.StatusServer`): Verwaltung der GitHub-App-Anbindungen über eine schlanke Admin-API mit geschütztem SecretStorage und Status-Endpunkt, GitHub-App-Authentifizierung (App-JWT, Installations-Zugriffstoken), Installationserkennung, öffentlicher Webhook-Endpunkt mit HMAC-Validierung, Transformation in das generische SCM-Ereignismodell, persistenter Arbeitsauftrags-Puffer inkl. Statusverwaltung und HTTP-Pull-Abholschnittstelle mit atomarer Reservierung.
- **Geteilte Verträge** (`src/Softwareschmiede.StatusContracts` bzw. `src/Softwareschmiede.Plugin.Contracts`): Wiederverwendung/Erweiterung des provider-neutralen SCM-Wertobjektmodells und der Transport-DTOs.
- **Softwareschmiede** (`src/Softwareschmiede`, `src/Softwareschmiede.App`): Wizard zur GitHub-App-Einrichtung in den Einstellungen inkl. Vollständigkeits-Hinweis, Abholung und Reservierung offener Arbeitsaufträge per HTTP-Pull, Integration in den generischen Ereigniskern, Statusrückmeldung, Start-/periodischer Abgleich, Modusauswahl in den Einstellungen und Ablösung des Inbox-Abrufs.

## Grobe Vorgehensentscheidungen

1. **Server vor App.** Die gesamte GitHub-App-spezifische Welt (App-Verwaltung, Authentifizierung, Webhook-Empfang, HMAC, Transformation, Pufferung) liegt im StatusServer. Das ist fachlich zwingend: Der Webhook-Endpunkt muss öffentlich erreichbar und dauerhaft verfügbar sein, damit Ereignisse auch dann nicht verloren gehen, wenn die Softwareschmiede nicht läuft. Die Softwareschmiede darf zudem keine GitHub-spezifischen Webhook-Payloads verarbeiten — die Transformation muss also vor der App liegen. Konsequenz für die Reihenfolge: Zuerst wird der StatusServer befähigt (Verwaltung → Empfang → Puffer), erst danach die App angebunden. Jeder serverseitige Schritt ist für sich testbar (WebApplicationFactory-basierte Tests existieren als Muster), ohne dass die App schon etwas abholt.

2. **Secret-Verwaltung über Admin-API plus Wizard in der WPF-App (vom Anwender entschieden).** Die Anbindungsdaten (App-ID, Private Key, Webhook Secret) werden nicht über eine Konfigurationsdatei oder eine Server-UI gepflegt, sondern über eine schlanke Admin-API des StatusServers, die die Werte in einem geschützten SecretStorage ablegt (kein Klartext in normaler Datenbank/Backups). Die Eingabe erfolgt durch den Anwender über einen Wizard in den Einstellungen der WPF-Anwendung — angesiedelt bei den bestehenden Einstellungen für die Status-Webseite. Eine allgemeine Admin-UI des Servers bleibt Nicht-Ziel; der Wizard in der WPF-App ist ausdrücklich genehmigter Scope und ein eigener Entwicklungsschritt, weil er eine eigenständig lieferbare und testbare Kundenanforderung darstellt.

3. **Wiederverwendung des vorhandenen generischen Ereigniskerns statt Parallelmodell.** Der Ereigniskern der App (persistente `ScmIncomingEvent`-Pipeline, Aufgaben-Leases, Validierung, Outbox) ist ausgebaut und provider-neutral; das generische SCM-Wertobjektmodell existiert bereits und wird von GitHub- und BitBucket-Plugin gemeinsam genutzt. Der neue Push-Weg muss daher so in den Kern einmünden, dass ab der Aufnahme alles beim Bestehenden bleibt — die eigentliche Analyse und Bearbeitung bleibt unverändert ausschließlich in der Softwareschmiede. Der Kern ist heute auf Pull/Watermark zugeschnitten (Batch + Checkpoint in einer Transaktion); die Push-Aufnahme wird als zusätzlicher Eingangsweg in denselben Kern gestaltet, nicht als parallele Pipeline.

4. **Koexistenz und Ablösung des Inbox-Abrufs über konsistente Ereignisidentifikation (vom Anwender bestätigt).** Weil der bestehende Pull-Weg und der neue App-Weg dasselbe fachliche Ereignis beide beobachten können, muss die Ereignisidentität über beide Wege hinweg konsistent sein. Der vorhandene `EventKey`/`ContentKey`-Mechanismus ist provider-neutral und inhaltsbasiert aufgebaut — er ist der natürliche Anker: Die serverseitige Transformation muss Ereignisse so abbilden, dass sie im Kern dieselbe Identität erhalten wie die bisherigen Pull-Beobachtungen. Während der Koexistenz ist der Ereigniskern die Führungsinstanz (die zuerst eintreffende Beobachtung gewinnt, die zweite wird dedupliziert); die Modusauswahl in den Einstellungen schaltet den Inbox-Abruf ab, sobald die App-Einrichtung bestätigt ist. Die Koexistenzfragen liegen bewusst in einem späten Schritt, weil sie beide funktionierende Wege voraussetzen.

5. **Transport = HTTP-Pull mit Relay-Token-Authentifizierung (vom Anwender entschieden).** Die Softwareschmiede ruft offene Arbeitsaufträge über einen HTTP-Pull-Endpunkt des StatusServers ab, authentifiziert über das vorhandene Relay-Token-Verfahren (maschinen-tauglich, widerrufbar, sicher gehasht auf dem Server). Das Abrufintervall liegt bei 30–60 Sekunden. Begründung: Der Relay-Kanal existiert nur in Richtung App→Server; die App ist zeitweise offline und nicht eingehend erreichbar — Pull ist die belastbare Richtung, und ein einfacher HTTP-Endpunkt ist unabhängig vom Relay-Verbindungszustand und leicht testbar.

6. **Erweiterbarkeit als Entwurfsbedingung, nicht als eigener Schritt.** Die Anforderungen an SCM-Neutralität (keine Anpassung der zentralen Auftragsverwaltung für neue SCM-Systeme; neue Anbindungen liefern nur Authentifizierung, Empfang/Abruf und Transformation) werden bei der Gestaltung des Arbeitsauftragsmodells und des Eingangswegs eingehalten und dort abgesichert — sie erzeugen keine eigene Lieferung, sondern Akzeptanzkriterien der betreffenden Schritte.

7. **Keine Arbeit an Nicht-Zielen.** Keine allgemeine Benutzeroberfläche/Admin-UI des Servers zur GitHub-App-Konfiguration (der Wizard läuft in der WPF-App), kein Anlegen/Verändern von GitHub-App-Objekten bei GitHub, keine automatische Installation der App auf Repositories, keine Veränderung der bestehenden Keyword-basierten Auslösung, keine SCM-spezifische Bearbeitungslogik in der Softwareschmiede.

## Entwicklungsschritte

### Schritt 1: Serverseitige Verwaltung der GitHub-App-Anbindungen — Admin-API, SecretStorage und App-Authentifizierung

**Beschreibung:**
Die Statuswebanwendung (StatusServer unter `server/`) soll die zentrale Verwaltung der Konfigurations- und Zugangsdaten von extern in GitHub registrierten GitHub Apps übernehmen. „Verwaltung" bedeutet ausschließlich die Ablage der Anbindungsdaten — nicht das Anlegen oder Verändern der App-Objekte bei GitHub selbst. Vom Anwender entschiedener Verwaltungsweg: eine **schlanke Admin-API** des StatusServers (keine Server-UI — eine allgemeine Admin-UI bleibt Nicht-Ziel), über die die Anbindungsdaten App-ID, Private Key, Webhook Secret und Name der GitHub App entgegengenommen, aktualisiert und entfernt werden können. Die Admin-API ist maschinen-authentifiziert (Wiederverwendung des vorhandenen Relay-Token-Verfahrens), damit die WPF-Anwendung sie später aus dem Wizard heraus nutzen kann. Die Geheimnisse werden in einem **geschützten SecretStorage** abgelegt: kein Klartext in der normalen Datenbank und nicht in deren Backups — Private Key und Webhook Secret sind so zu speichern, dass sie weder in DB-Auszügen noch in Sicherungen im Klartext auftauchen (z. B. verschlüsselte oder separat geschützte Ablage außerhalb der regulären Tabellen; die konkrete Schutzform ist im Schritt zu wählen und zu dokumentieren). Zusätzlich stellt die Admin-API einen **Status-Endpunkt** bereit, der angibt, ob die Anbindungsdaten vollständig vorliegen (pro Anbindung bzw. gesamt) — ohne die Geheimnisse selbst preiszugeben. Die Verwaltung muss mehrere GitHub Apps gleichzeitig unterstützen — einschließlich des Falls, dass dieselbe App mehrfach installiert ist und sich Repositories der Installationen überlappen. Unabhängig vom Eingabeweg muss die Statuswebanwendung GitHub-App-Authentifizierungen durchführen können: Erzeugung eines App-JWT aus App-ID und Private Key sowie der Bezug von Installations-Zugriffstoken, um bei GitHub im Kontext einer App-Installation zugreifen zu können. Die heutige reine PAT-Anbindung des StatusServers (read-only Statusaggregation) bleibt davon unberührt.

**Akzeptanzkriterien:**

- Über die Admin-API können GitHub-App-Anbindungen (App-ID, Private Key, Webhook Secret, Name) angelegt, aktualisiert und entfernt werden; die Ablage ist persistent.
- Die Admin-API ist maschinen-authentifiziert (Relay-Token-Verfahren); unauthentifizierte Zugriffe werden abgelehnt.
- Private Key und Webhook Secret liegen im Ruhezustand geschützt im SecretStorage — nicht im Klartext in der normalen Datenbank oder deren Backups; Geheimnisse werden über keinen Endpunkt wieder ausgelesen.
- Der Status-Endpunkt meldet zuverlässig, ob die Anbindungsdaten vollständig vorliegen, ohne Geheimnisinhalte preiszugeben.
- Die Statuswebanwendung kann ein gültiges App-JWT erzeugen und damit gegen die GitHub-API authentifizieren (nachweisbar an einem erfolgreichen App-Endpunkt-Aufruf, z. B. in einem Test mit abgesichertem Gegenstück).
- Die Statuswebanwendung kann für eine Installation ein Installations-Zugriffstoken beziehen.
- Mehrere Anbindungen — auch mehrere Installationen derselben App mit überlappenden Repositories — sind gleichzeitig verwaltbar und eindeutig unterscheidbar.
- Es wird keine Server-UI zur App-Konfiguration gebaut und es werden keine GitHub-App-Objekte bei GitHub angelegt oder verändert.

**Abhängigkeiten:** keine

**Betroffene Bereiche:** StatusServer (Admin-API, SecretStorage, Persistenz, GitHub-Anbindung)

### Schritt 2: Wizard zur GitHub-App-Einrichtung in den Einstellungen der WPF-Anwendung

**Beschreibung:**
Der Anwender soll die GitHub-App-Anbindung komfortabel aus der Softwareschmiede heraus einrichten können. In den Einstellungen der WPF-Anwendung — angesiedelt bei den bestehenden Einstellungen für die Status-Webseite (Remote-Status-Verbindung) — startet der Anwender einen geführten Wizard, der ihn durch die Eingabe der Anbindungsdaten führt: App-ID, Private Key, Webhook Secret und Name der GitHub App. Der Wizard übermittelt diese Daten an die in Schritt 1 geschaffene Admin-API des StatusServers; die Verbindung nutzt die bereits konfigurierte Status-Server-Verbindung inklusive des vorhandenen Relay-Tokens. Voraussetzung ist also eine eingerichtete Remote-Status-Verbindung — der Wizard behandelt den Fall, dass diese fehlt, mit einer verständlichen Führung (Hinweis statt Fehler). Zusätzlich fragt die WPF-Anwendung den Status-Endpunkt der Admin-API ab: Liegen die Anbindungsdaten nicht (vollständig) vor, zeigt die Einstellungsoberfläche ein Ausrufezeichen-Symbol als Hinweis an; bei vollständiger Einrichtung entfällt der Hinweis. Der Wizard ist die einzige Konfigurationsoberfläche für die GitHub-App-Anbindung — eine Admin-UI auf dem Server wird nicht gebaut (Nicht-Ziel). Die eingegebenen Geheimnisse werden ausschließlich zum Server übertragen und nicht zusätzlich dauerhaft in der App vorgehalten (höchstens flüchtig während des Wizard-Verlaufs).

**Akzeptanzkriterien:**

- In den Einstellungen der WPF-Anwendung (bei den Status-Webseiten-Einstellungen) kann der Anwender einen Wizard starten, der App-ID, Private Key, Webhook Secret und Name erfragt und an den StatusServer übermittelt.
- Nach erfolgreicher Übermittlung meldet der Status-Endpunkt des Servers vollständige Anbindungsdaten; die Werte sind serverseitig im SecretStorage abgelegt (durch Schritt 1 sichergestellt, hier End-to-End nachgewiesen).
- Fehlen Anbindungsdaten ganz oder teilweise, zeigt die Einstellungsoberfläche ein Ausrufezeichen-Symbol als Hinweis; nach Vervollständigung verschwindet der Hinweis.
- Fehlt die Remote-Status-Verbindung, führt der Wizard den Anwender verständlich auf diesen Umstand hin statt mit einem technischen Fehler abzubrechen.
- Die übermittelten Geheimnisse werden nicht dauerhaft in der App gespeichert.
- Fehlerfälle (Server nicht erreichbar, ungültige Eingaben, Ablehnung durch die API) werden dem Anwender verständlich angezeigt.

**Abhängigkeiten:** 1

**Betroffene Bereiche:** Softwareschmiede.App (Einstellungen/Wizard), Softwareschmiede (Verbindung zum StatusServer), StatusServer (nur Nutzung der Admin-API aus Schritt 1)

### Schritt 3: Öffentlich erreichbarer Webhook-Endpunkt mit HMAC-Signaturvalidierung

**Beschreibung:**
Die Statuswebanwendung soll einen öffentlich erreichbaren Webhook-Endpunkt bereitstellen, über den GitHub Ereignisse installierter Repositories anliefert. Der Server unterstützt bereits Reverse-Proxy-Betrieb mit URL-Unterpfad — der Endpunkt muss in diesem Hosting-Modell korrekt erreichbar sein. Jeder eingehende Webhook muss anhand des konfigurierten Webhook-Secrets der zugehörigen GitHub App validiert werden: HMAC-Signaturprüfung des rohen Payloads über den Header `X-Hub-Signature-256`. Ungültige oder nicht authentifizierte Webhooks dürfen nicht verarbeitet werden — sie werden verworfen, ohne dass irgendeine Verarbeitungswirkung eintritt. Da mehrere Apps mit unterschiedlichen Secrets verwaltet werden können, muss die Zuordnung eingehender Webhooks zur richtigen App-Anbindung (und damit zum richtigen Secret) gelöst werden. Im gesamten Repository existiert heute keinerlei HMAC-/Webhook-Infrastruktur; vorhandene zeitkonstante Vergleichs- und Hashing-Muster der Server-Security-Bausteine sind wiederzuverwenden. Die Idempotenz- und Antwortsemantik ist vom Anwender bestätigt und verbindlich: Erfolgreich validierte Ereignisse werden zügig mit 2xx quittiert (die eigentliche Verarbeitung darf die Antwort nicht blockieren); Mehrfachzustellungen werden über die GitHub-Delivery-Kennung (`X-GitHub-Delivery`) dedupliziert — dieselbe Kennung erzeugt keine zweite Verarbeitungswirkung; Fehlerfälle, bei denen keine dauerhafte Speicherung erfolgte, werden mit 5xx beantwortet, damit GitHub erneut zustellt. In diesem Schritt muss der Endpunkt noch nichts weiter mit gültigen Ereignissen tun, als sie als authentisch zu akzeptieren — die inhaltliche Verarbeitung folgt in Schritt 5. (Hinweis: Damit der Schritt isoliert testbar bleibt, genügt eine protokollierbare/diagnostisch nachweisbare Annahme.)

**Akzeptanzkriterien:**

- Ein öffentlich erreichbarer Endpunkt nimmt GitHub-Webhooks entgegen, auch im Reverse-Proxy-Betrieb mit PathBase.
- Webhooks mit gültiger `X-Hub-Signature-256`-Signatur (HMAC über den rohen Payload mit dem Secret der zugeordneten App) werden akzeptiert und zügig mit 2xx quittiert.
- Webhooks mit ungültiger oder fehlender Signatur werden verworfen und erzeugen keinerlei Verarbeitungswirkung.
- Mehrfachzustellungen derselben `X-GitHub-Delivery`-Kennung werden dedupliziert (keine doppelte Verarbeitungswirkung).
- Fehler ohne dauerhafte Speicherung werden mit 5xx beantwortet, sodass GitHub erneut zustellt.
- Bei mehreren konfigurierten Apps wird das korrekte Secret je eingehendem Webhook verwendet.
- Der Empfang hängt nicht an der menschlichen Cookie-Anmeldung, sondern ausschließlich an der Signaturvalidierung.

**Abhängigkeiten:** 1

**Betroffene Bereiche:** StatusServer (Endpunkte, Security)

### Schritt 4: Installationserkennung und Speicherung der Repository-Zuordnung

**Beschreibung:**
Die Statuswebanwendung muss erkennen können, auf welchen Repositories eine konfigurierte GitHub App installiert ist. Dazu nutzt sie die in Schritt 1 geschaffene App-Authentifizierung (App-JWT und Installations-Zugriffstoken) gegen die GitHub-API. Die Zuordnung zwischen GitHub-App-Installation und Repository muss dauerhaft gespeichert werden — so, dass mehrere Apps und mehrere Installationen derselben App mit überlappenden Repositories eindeutig und getrennt geführt sind. Die Zuordnung muss für spätere Bearbeitungsvorgänge abrufbar sein (sie wird in Schritt 5 benötigt, um eingehende Ereignisse ihrer Installation zuzuordnen und die Meldungsverteilung pro App-Instanz zu bestätigen). Der Aktualisierungsweg ist vom Anwender bestätigt und verbindlich zweigleisig: Auswertung der GitHub-Webhooks `installation`/`installation_repositories` als reaktiver Primärweg (diese Ereignisse sind zusätzlich zu abonnieren) **plus** ein seltener periodischer Abgleich über die GitHub-App-API als Korrektiv gegen verpasste Webhooks und Serverausfälle. Unabhängig vom Weg muss ein initialer wie aktualisierter Bestand der Zuordnung zuverlässig entstehen.

**Akzeptanzkriterien:**

- Für jede konfigurierte GitHub App kann die Statuswebanwendung ermitteln, auf welchen Repositories sie installiert ist.
- Die Installation↔Repository-Zuordnung ist persistent gespeichert und pro App-Installation getrennt abrufbar.
- Eingehende `installation`/`installation_repositories`-Webhooks aktualisieren die Zuordnung zeitnah.
- Ein periodischer Abgleich über die GitHub-App-API korrigiert verpasste oder veraltete Zuordnungen.
- Überlappende Repositories mehrerer Installationen (derselben oder verschiedener Apps) führen zu getrennten, eindeutigen Zuordnungen — keine Vermischung.
- Die gespeicherte Zuordnung ist für nachgelagerte Verarbeitungsschritte abrufbar.

**Abhängigkeiten:** 1

**Betroffene Bereiche:** StatusServer (Persistenz, GitHub-Anbindung, Hintergrundabgleich)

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

### Schritt 6: HTTP-Pull-Abholschnittstelle des StatusServers — atomare Reservierung und Statusrückmeldung

**Beschreibung:**
Die Statuswebanwendung soll eine HTTP-Pull-Schnittstelle bereitstellen, über die Softwareschmiede-Instanzen offene SCM-Arbeitsaufträge abrufen, für sich reservieren und den Bearbeitungsstatus nach Abschluss zurückmelden können (Transportentscheidung vom Anwender bestätigt: HTTP-Pull-Endpunkt, keine Erweiterung der SignalR-Relay-Verbindung). Die Authentifizierung erfolgt über das vorhandene Relay-Token-Verfahren (bestätigt) — es ist kein neues Auth-Schema einzuführen. Die Reservierung muss atomar und gegen parallele Bearbeitung abgesichert sein — auch über mehrere Softwareschmiede-Instanzen hinweg (Lease-Prinzip mit Ablauf, damit abgestürzte Instanzen Aufträge nicht dauerhaft blockieren). Die Richtung ist Pull durch die App: Der Server muss die App nie aktiv erreichen können. Die Schnittstelle umfasst drei Operationen: Auflistung/Übergabe offener Aufträge an eine authentifizierte Instanz, atomare Reservierung (Claim/Lease inkl. Verlängerung bzw. Freigabe) und Rückmeldung des Endstatus (`Completed`/`Failed` mit Fehlerangabe). Die Auftragsinhalte werden ausschließlich im generischen SCM-Modell übertragen. Die geteilten Vertrags-DTOs zwischen den Anwendungen sind entsprechend dem vorhandenen Muster versioniert zu führen. Die Schnittstelle muss einen häufigen, günstigen Leerabruf ermöglichen (die App ruft im 30–60-Sekunden-Takt ab). Der Schritt ist rein serverseitig lieferbar und testbar; die eigentliche Abholung durch die App folgt in Schritt 7.

**Akzeptanzkriterien:**

- Eine authentifizierte Softwareschmiede-Instanz (Relay-Token) kann offene SCM-Arbeitsaufträge per HTTP abrufen; unauthentifizierte Abrufe werden abgelehnt.
- Die Reservierung eines Auftrags ist atomar: Zwei konkurrierende Reservierungen desselben Auftrags (auch simuliert aus zwei Instanzen) führen zu genau einem Gewinner; der Verlierer erhält den Auftrag nicht.
- Reservierungen laufen zeitlich ab; nach Ablauf kann ein Auftrag von einer anderen Instanz übernommen werden.
- Die Instanz kann nach Abschluss den Bearbeitungsstatus `Completed` bzw. `Failed` (mit Fehlerinformation) zurückmelden; erfolgreich abgeschlossene Aufträge werden nicht erneut als offen ausgeliefert.
- Die übertragenen Auftragsdaten enthalten ausschließlich das generische SCM-Modell, keine GitHub-spezifischen Payloads.
- Leerabrufe sind günstig (kein nennenswerter Ressourcenverbrauch bei häufigem Pollen ohne offene Aufträge).
- Die Verträge sind versioniert und beiden Anwendungen gemeinsam zugänglich.

**Abhängigkeiten:** 5

**Betroffene Bereiche:** StatusServer (HTTP-Endpunkte, Security, Auftragsverwaltung), geteilte Verträge (Transport-DTOs)

### Schritt 7: Abholung der Arbeitsaufträge in der Softwareschmiede und Integration in den generischen Ereigniskern

**Beschreibung:**
Die Softwareschmiede soll offene SCM-Arbeitsaufträge von der in Schritt 6 geschaffenen HTTP-Pull-Schnittstelle abrufen, atomar reservieren und in ihren vorhandenen generischen Ereigniskern überführen. Der Abruf erfolgt im 30–60-Sekunden-Intervall (bestätigt) als ergänzender Hintergrunddienst der App und nutzt das bereits in der App hinterlegte Relay-Token sowie die vorhandenen Verbindungs-/Backoff-Muster. Der Ereigniskern (persistente Eingangsereignisse, Aufgaben-Leases, Validierung, Zustellung, Outbox) bleibt die einzige Verarbeitungspipeline — es entsteht kein paralleler Verarbeitungsweg. Da der Kern heute auf Pull/Watermark zugeschnitten ist, ist der Push-Eingangsweg so anzubinden, dass ab der Aufnahme dieselben Mechanismen greifen: Ereignisvalidierung (Trigger/Keyword bzw. Erwähnung — die bestehenden Auslösemechanismen bleiben unverändert), Aufgabenzuordnung, instanzübergreifende Aufgabenleases und Zustellung an CLI-Sitzungen. Die eigentliche Analyse und Bearbeitung erfolgt weiterhin ausschließlich innerhalb der Softwareschmiede; sie verarbeitet ausschließlich das generische Modell und keine GitHub-Payloads. Nach Abschluss der Verarbeitung meldet die Softwareschmiede den Bearbeitungsstatus (`Completed`/`Failed`) an den StatusServer zurück; bei Scheitern vor Abschluss muss der Auftrag durch Lease-Ablauf wieder frei werden statt verloren zu gehen. In diesem Schritt ist die Integration noch nicht mit einer Modusumschaltung verbunden — beide Eingangswege können parallel laufen; Koexistenz, Deduplizierung und Modusauswahl folgen in Schritt 9.

**Akzeptanzkriterien:**

- Eine laufende Softwareschmiede holt offene SCM-Arbeitsaufträge im 30–60-Sekunden-Takt vom StatusServer ab und reserviert sie atomar; zwei parallel laufende App-Instanzen bearbeiten denselben Auftrag nicht doppelt.
- Abgeholte Aufträge werden als Ereignisse des generischen Ereigniskerns aufgenommen und durchlaufen die bestehende Validierung und Zustellung wie bisherige Ereignisse.
- Die Softwareschmiede verarbeitet keine GitHub-spezifischen Webhook-Payloads (nachgewiesen durch die ausschließliche Verwendung des generischen Modells am Eingangsweg).
- Nach Abschluss der Verarbeitung wird der Status `Completed` bzw. bei Fehlschlag `Failed` an den StatusServer zurückgemeldet; der Auftrag gilt dort als abgeschlossen.
- Stürzt die App während der Bearbeitung ab oder meldet sie nichts zurück, wird der Auftrag nach Lease-Ablauf erneut abholbar — er geht nicht verloren.
- Die bestehenden Auslösemechanismen (Keyword, Erwähnung/Inbox) funktionieren unverändert weiter.

**Abhängigkeiten:** 6

**Betroffene Bereiche:** Softwareschmiede (Ereigniskern, Hintergrunddienste, Verbindung zum StatusServer), geteilte Verträge

### Schritt 8: Start- und periodischer Abgleich sowie Reconciliation bei Serverausfall

**Beschreibung:**
Die Softwareschmiede soll beim Start sowie periodisch einen Abgleich fahren, der sicherstellt, dass zwischenzeitlich im StatusServer gepufferte SCM-Arbeitsaufträge vollständig übernommen werden — insbesondere solche, die eingegangen sind, während die Softwareschmiede nicht lief, oder die durch Lease-Ablauf, Absturz oder unterbrochene Verbindung wieder frei geworden sind. Damit wird die vom Eigentümer bestätigte Anforderung erfüllt, dass die Softwareschmiede „beim Start bzw. periodisch einen Abgleich fährt, falls der Statusserver zwischenzeitlich Ereignisse gepuffert hat". Ergänzend ist die Reconciliation für den Ausfall der Statuswebanwendung selbst umzusetzen — bestätigt und verbindlich zweigleisig: primär Nutzung der GitHub-Wiederzustellung verworfener/ausgefallener Deliveries (GitHub liefert bei Nicht-2xx erneut zu; die Antwortsemantik aus Schritt 3 trägt das bereits), ergänzt durch den in Schritt 4 geschaffenen periodischen Abgleich über die GitHub-App-API, der Aktivität auf den installierten Repositories mit dem Auftragsbestand abgleicht und fehlende Aufträge nachzieht. Das Zielbild ist verbindlich: Kein valides Ereignis eines installierten Repositories bleibt dauerhaft unbearbeitet, nur weil eine der beiden Anwendungen zeitweise ausgefallen war.

**Akzeptanzkriterien:**

- Eine Softwareschmiede, die erst nach dem Eingang von Ereignissen gestartet wird, übernimmt deren gepufferte Arbeitsaufträge vollständig beim Start.
- Ein periodischer Abgleich stellt sicher, dass während eines Verbindungsausfalls oder einer Lease-Freigabe liegen gebliebene Aufträge ohne manuellen Eingriff wieder aufgenommen werden.
- Der Abgleich erzeugt keine Doppelbearbeitung (Idempotenz über die konsistente Ereignis-/Auftragsidentifikation).
- Nach einem simulierten Serverausfall holt das System verpasste Ereignisse nach (Wiederzustellung und/oder API-Abgleich); der Reconciliation-Weg ist dokumentiert.

**Abhängigkeiten:** 7

**Betroffene Bereiche:** Softwareschmiede (Hintergrunddienste, Ereigniskern), StatusServer (Reconciliation, GitHub-Anbindung)

### Schritt 9: Koexistenz, Deduplizierung und Modusauswahl (Ablösung des Inbox-Abrufs)

**Beschreibung:**
Der neue GitHub-App-Weg und der bestehende Plugin-/Inbox-Abruf können für dasselbe fachliche Ereignis beide eine Beobachtung liefern. In diesem Schritt wird die Koexistenz abschließend geregelt — die Entscheidung des Anwenders ist verbindlich: Die Deduplizierung erfolgt über den Ereigniskern; während der Koexistenz ist der Kern die Führungsinstanz, d. h. die jeweils zuerst eintreffende Beobachtung (gleich welchen Eingangswegs) gewinnt, die zweite wird dank konsistenter Ereignisidentifikation dedupliziert — es gibt keinen fachlich „führenden" Eingangsweg. Voraussetzung dafür ist, dass die eindeutige Ereignisidentifikation über beide Eingangswege hinweg konsistent vergeben wird (Grundlage wurde in Schritt 5 gelegt, hier wird der Nachweis end-to-end erbracht und etwaige Restlücken geschlossen). Zusätzlich wird die Modusauswahl umgesetzt: In den Einstellungen der Softwareschmiede gibt es eine Auswahl zwischen dem neuen GitHub-App-Weg und dem bisherigen Inbox-Abruf; die Modusauswahl schaltet den Inbox-Abruf als Beobachtungsquelle ab, sobald die App-Einrichtung bestätigt ist — als Bestätigung dient der Status-Endpunkt aus Schritt 1 (vollständige Anbindungsdaten, abrufbar wie in Schritt 2 etabliert), damit der alte Weg nicht abgeschaltet wird, bevor der neue tatsächlich tragen kann. Ziel ist die Ablösung der alten Inbox-Abrufe. Die bestehende Keyword-basierte Auslösung ist explizites Nicht-Ziel und bleibt unberührt; abgelöst wird ausschließlich der Inbox-/Erwähnungs-Abruf als Beobachtungsquelle. Nach diesem Schritt gilt das Endbild des Issues: Repositories melden ihre Ereignisse über die GitHub App an den StatusServer, und die Softwareschmiede verarbeitet sie ereignisbasiert — als Vorbereitung des gemeinsamen Endzustands mit Issue #495 („alle Repositories melden ihre Ereignisse").

**Akzeptanzkriterien:**

- Dasselbe fachliche Ereignis, das über den GitHub-App-Weg und über den Inbox-/Pull-Weg beobachtet wird, führt zu genau einer Bearbeitung (konsistente Ereignisidentifikation über beide Eingangswege, nachweisbar im Test).
- In den Einstellungen der Softwareschmiede existiert eine Modusauswahl (neuer GitHub-App-Weg vs. bisheriger Inbox-Abruf); die Auswahl ist persistent und wirkt auf die aktiven Beobachtungswege.
- Der Inbox-Abruf wird im neuen Modus nur abgeschaltet, wenn die App-Einrichtung bestätigt ist (vollständige Anbindungsdaten laut Status-Endpunkt); andernfalls bleibt er aktiv bzw. der Anwender wird auf die fehlende Einrichtung hingewiesen.
- Im neuen Modus gehen keine Ereignisse verloren.
- Die Keyword-basierte Auslösung funktioniert in beiden Modi unverändert.
- Die Übergangs-/Führungsregel (Ereigniskern-Dedup, „zuerst gewinnt") ist dokumentiert.

**Abhängigkeiten:** 7

**Betroffene Bereiche:** Softwareschmiede (Einstellungen, Ereigniskern, Monitoring), StatusServer (nur Nutzung des Status-Endpunkts), geteilte Verträge

## Übersichtstabelle

| # | Titel | Abhängigkeiten | Betroffene Bereiche |
|---|-------|----------------|---------------------|
| 1 | Serverseitige Verwaltung der GitHub-App-Anbindungen — Admin-API, SecretStorage und App-Authentifizierung | – | StatusServer |
| 2 | Wizard zur GitHub-App-Einrichtung in den Einstellungen der WPF-Anwendung | 1 | Softwareschmiede.App, Softwareschmiede |
| 3 | Öffentlich erreichbarer Webhook-Endpunkt mit HMAC-Signaturvalidierung | 1 | StatusServer |
| 4 | Installationserkennung und Speicherung der Repository-Zuordnung | 1 | StatusServer |
| 5 | Transformation in das generische SCM-Ereignismodell und persistenter SCM-Arbeitsauftrags-Puffer | 3, 4 | StatusServer, geteilte Verträge |
| 6 | HTTP-Pull-Abholschnittstelle des StatusServers — atomare Reservierung und Statusrückmeldung | 5 | StatusServer, geteilte Verträge |
| 7 | Abholung der Arbeitsaufträge in der Softwareschmiede und Integration in den generischen Ereigniskern | 6 | Softwareschmiede, geteilte Verträge |
| 8 | Start- und periodischer Abgleich sowie Reconciliation bei Serverausfall | 7 | Softwareschmiede, StatusServer |
| 9 | Koexistenz, Deduplizierung und Modusauswahl (Ablösung des Inbox-Abrufs) | 7 | Softwareschmiede, StatusServer, geteilte Verträge |

## Offene Punkte

Alle Punkte sind vom Anwender entschieden; die dokumentierten Vorgaben sind verbindlich für die jeweiligen Entwicklungsschritte.

1. **Schutz des Private Key im Ruhezustand und Verwaltungsweg der Konfiguration.** Behandelt: Verwaltung über eine schlanke Admin-API des StatusServers plus Wizard in den Einstellungen der WPF-Anwendung (Eingabe von App-ID, Private Key, Webhook Secret); Speicherung in einem geschützten SecretStorage (kein Klartext in normaler Datenbank/Backups); Status-Endpunkt für Vollständigkeit mit Ausrufezeichen-Hinweis in der WPF-App. Eine allgemeine Server-Admin-UI bleibt Nicht-Ziel. Verbindliche Vorgabe für Schritt 1 (Admin-API, SecretStorage, Status-Endpunkt) und Schritt 2 (Wizard, Hinweissymbol).
2. **Aktualisierungsweg der Installation↔Repository-Zuordnung.** Behandelt: Zweigleisig — Auswertung der Webhooks `installation`/`installation_repositories` als reaktiver Primärweg (zusätzlich zu abonnieren) plus seltener periodischer Abgleich über die GitHub-App-API als Korrektiv. Verbindliche Vorgabe für Schritt 4.
3. **Webhook-Idempotenz und HTTP-Antwortsemantik.** Behandelt: Erfolgreich validierte Ereignisse zügig mit 2xx quittieren; Mehrfachzustellungen über `X-GitHub-Delivery` deduplizieren; Fehler ohne dauerhafte Speicherung mit 5xx beantworten (GitHub-Neuzustellung). Verbindliche Vorgabe für Schritt 3.
4. **Statusmodell-Mapping.** Behandelt: Das grobe Modell (`Pending/Running/Completed/Failed`) ist reine Transport-/Puffersemantik des StatusServers; die feineren app-internen Zustände werden nicht gespiegelt — die App bildet beim Abschluss auf den groben Endstatus ab. Verbindliche Vorgabe für Schritt 5.
5. **Retry-Strategie und Retention.** Behandelt: Gestufte Retry-Staffel (30 s/2 min/10 min/30 min + Jitter) mit begrenzter Maximalversuchszahl, danach dauerhaft `Failed` mit Diagnose; Aufbewahrung abgeschlossener Aufträge 30 Tage. Verbindliche Vorgabe für Schritt 5.
6. **Transportausgestaltung und Abrufintervall.** Behandelt: HTTP-Pull-Endpunkt des StatusServers, Abrufintervall 30–60 Sekunden. Verbindliche Vorgabe für Schritt 6 (Endpunkt) und Schritt 7 (Intervall).
7. **Authentifizierung auf dem Kanal StatusServer↔Softwareschmiede.** Behandelt: Wiederverwendung des vorhandenen Relay-Token-Verfahrens (gilt auch für die Admin-API und den Status-Endpunkt); kein neues Auth-Schema. Verbindliche Vorgabe für Schritte 1, 2 und 6.
8. **Reconciliation bei Ausfall der Statuswebanwendung selbst.** Behandelt: Zweigleisig — primär GitHub-Wiederzustellung verworfener/ausgefallener Deliveries, ergänzt durch den periodischen API-Abgleich (Aktivität der installierten Repositories vs. Auftragsbestand, fehlende Aufträge nachziehen). Verbindliche Vorgabe für Schritt 8 (baut auf Schritt 4 auf).
9. **Ausgestaltung von Übergang und Führung während der Koexistenz.** Behandelt: Deduplizierung über den Ereigniskern („zuerst gewinnt", kein führender Eingangsweg); Modusauswahl in den Einstellungen schaltet den Inbox-Abruf ab, sobald die App-Einrichtung bestätigt ist (Status-Endpunkt). Verbindliche Vorgabe für Schritt 9.
10. **Nachladen von GitHub-Ressourcen aus Ereignissen heraus.** Behandelt: Zunächst kein Nachladen — die Webhook-Payloads der drei im Umfang befindlichen Ereignisse gelten als ausreichend informativ (dokumentierte Annahme); die Installationstoken-Fähigkeit aus Schritt 1 erlaubt spätere Ergänzung ohne Architekturänderung. Verbindliche Vorgabe für Schritt 5.
11. **Konkretisierung der Bestätigung der Meldungsverteilung pro App-Instanz.** Behandelt: Die zugehörige App-Installation ist Teil der Auftragsidentifikation; Aufträge werden je App-Instanz getrennt geführt und bestätigt (keine instanzübergreifende Zusammenfassung). Verbindliche Vorgabe für Schritt 5.
