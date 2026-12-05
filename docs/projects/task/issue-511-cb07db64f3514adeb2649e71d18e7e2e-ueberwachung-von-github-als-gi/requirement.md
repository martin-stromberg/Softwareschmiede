# Anforderung – Überwachung von GitHub als GitHub-App

Quelle: GitHub-Issue #511 („Anforderungsbeschreibung: SCM-Ereignisbasierte Auslösung über GitHub Apps") inkl. Analyse-Kommentar des Collaborators und Antwortkommentar des Repository-Eigentümers.

## Ziel

Die Softwareschmiede soll um einen weiteren Auslösemechanismus ergänzt werden, der auf SCM-Ereignissen basiert.

Neben den bestehenden Auslösemechanismen

- Keyword im Beschreibungstext,
- Erwähnung eines überwachten Kontos mit anschließendem Inbox-Abruf,

soll die Auslösung durch Ereignisse einer GitHub App unterstützt werden.

Die Lösung muss sich in die bestehende SCM-Architektur integrieren — insbesondere in den vorhandenen generischen Ereigniskern der Softwareschmiede (persistente SCM-Ereignisse, Aufgaben-Leases, Ereignisvalidierung) — und so gestaltet sein, dass zukünftig weitere SCM-Systeme denselben Mechanismus verwenden können.

Ergänzend aus dem Kommentar des Repository-Eigentümers: Die Aufgabe ist zusammen mit Issue #495 zu erledigen — am Ende sollen **alle Repositories ihre Ereignisse melden**.

## Fachliche Anforderungen

### GitHub-App-Verwaltung (StatusServer)

1. Die GitHub-Integration basiert auf GitHub Apps. Eine GitHub App wird in GitHub registriert und auf ausgewählten Repositories installiert.
2. Die Statuswebanwendung übernimmt die zentrale Verwaltung der GitHub-App-Anbindungen. „Verwaltung" bedeutet hier die Ablage der Konfigurations- und Zugangsdaten von extern in GitHub registrierten Apps — nicht das Anlegen oder Verändern der App-Objekte bei GitHub selbst.
3. Die Statuswebanwendung muss GitHub-App-Authentifizierungen durchführen können (App-JWT sowie Installations-Zugriffstoken), um auf GitHub-Ressourcen im Kontext einer App-Installation zuzugreifen.
4. Die Verwaltung mehrerer GitHub Apps muss grundsätzlich möglich sein — einschließlich mehrerer Installationen derselben App mit überlappenden Repositories. Die Meldungsverteilung muss pro App-Instanz bestätigt sein (Antwort des Eigentümers).

### Installationserkennung (StatusServer)

5. Die Statuswebanwendung muss erkennen können, auf welchen Repositories eine konfigurierte GitHub App installiert wurde.
6. Die Zuordnung zwischen GitHub-App-Installation und Repository muss gespeichert werden.
7. Die Repository-Zuordnung muss für spätere Bearbeitungsvorgänge abrufbar sein.

### Ereignisempfang (StatusServer)

8. Die Statuswebanwendung stellt einen öffentlich erreichbaren Webhook-Endpunkt zur Verfügung.
9. Eingehende GitHub-Webhooks müssen anhand des konfigurierten Webhook-Secrets validiert werden (HMAC-Signaturprüfung des Payloads, `X-Hub-Signature-256`).
10. Ungültige oder nicht authentifizierte Webhooks dürfen nicht verarbeitet werden.

### Unterstützte Ereignisse

11. Mindestens folgende GitHub-Ereignisse müssen verarbeitet werden können:
    - Issue erstellt (`issues`, Aktion `opened`)
    - Kommentar erstellt (`issue_comment`, Aktion `created`) — auf Issues und Pull Requests
    - Pull Request erstellt (`pull_request`, Aktion `opened`)
12. Umfang laut Antwort des Eigentümers: **nur `opened`/`created`** sowie Kommentare auf Issues und PRs (kein `edited`/`reopened`/`synchronize`).
13. Die Architektur muss die spätere Unterstützung weiterer GitHub-Ereignisse ohne grundlegende Umstrukturierung ermöglichen.

### Generisches SCM-Ereignismodell

14. Zur Entkopplung von GitHub und der eigentlichen Verarbeitungslogik ist ein generisches SCM-Ereignismodell einzuführen — sofern fachlich deckungsgleich, ist dabei das bereits vorhandene generische Ereignismodell der Softwareschmiede wiederzuverwenden statt ein paralleles Modell zu schaffen.
15. GitHub-spezifische Ereignisse werden innerhalb der GitHub-Anbindung in das generische Ereignismodell transformiert.
16. Die Softwareschmiede darf keine GitHub-spezifischen Webhook-Payloads direkt verarbeiten.

### SCM-Arbeitsaufträge (StatusServer)

17. Aus eingehenden SCM-Ereignissen werden persistente SCM-Arbeitsaufträge erzeugt.
18. Arbeitsaufträge sind Transport-Puffer der Statuswebanwendung und von den Aufgaben (WorkItems) der Softwareschmiede begrifflich zu trennen: Aus einem Arbeitsauftrag entsteht erst innerhalb der Softwareschmiede eine tatsächliche Bearbeitung.
19. Ein Arbeitsauftrag enthält mindestens:
    - eindeutige Identifikation
    - SCM-Typ
    - Repository-Identifikation
    - Ereignistyp
    - Referenz auf das Ursprungselement
    - Zeitstempel des Ereignisses
    - Bearbeitungsstatus
    - Ereignisdaten (generisches Modell; Roh-Payload optional zu Diagnosezwecken)
20. Der Bearbeitungsstatus muss mindestens die Zustände `Pending`, `Running`, `Completed`, `Failed` unterstützen.

### Auftragsabholung (Softwareschmiede)

21. Die Softwareschmiede muss offene SCM-Arbeitsaufträge abrufen können.
22. Die Übernahme eines Arbeitsauftrags muss gegen parallele Bearbeitung abgesichert werden (atomare Reservierung bzw. Lease, auch über mehrere Softwareschmiede-Instanzen hinweg).
23. Nach Abschluss der Verarbeitung muss die Softwareschmiede den Bearbeitungsstatus aktualisieren können.
24. Die eigentliche Analyse und Bearbeitung erfolgt weiterhin ausschließlich innerhalb der Softwareschmiede.

### Ausfallsicherheit

25. Eingehende SCM-Ereignisse dürfen nicht verloren gehen, wenn die Softwareschmiede nicht läuft.
26. Die Statuswebanwendung muss SCM-Arbeitsaufträge dauerhaft speichern, bis diese erfolgreich verarbeitet wurden.
27. Die Verfügbarkeit der Softwareschmiede darf keinen Einfluss auf den erfolgreichen Empfang von GitHub-Ereignissen haben.
28. Die Softwareschmiede soll beim Start bzw. periodisch einen Abgleich fahren, falls der Statusserver zwischenzeitlich Ereignisse gepuffert hat (Antwort des Eigentümers: „ja soll sie").

### Erweiterbarkeit

29. Die Architektur muss so gestaltet werden, dass weitere SCM-Systeme denselben Verarbeitungsweg nutzen können.
30. Neue SCM-Anbindungen sollen ausschließlich folgende Komponenten bereitstellen müssen:
    - Authentifizierung gegenüber dem SCM-System
    - Empfang bzw. Abruf von Ereignissen
    - Transformation in das generische SCM-Ereignismodell
31. Die zentrale Arbeitsauftragsverwaltung und Auftragsverarbeitung darf hierfür nicht angepasst werden müssen.

### Koexistenz / Ablösung des Inbox-Abrufs

32. Der GitHub-App-Weg und der bestehende Plugin-/Inbox-Abruf können für dasselbe fachliche Ereignis beide eine Beobachtung liefern. Eine doppelte Bearbeitung muss ausgeschlossen werden; die eindeutige Ereignisidentifikation muss daher über beide Eingangswege hinweg konsistent vergeben werden.
33. Klärung durch den Eigentümer: Die neue Lösung soll die alten Inbox-Abrufe **ablösen**; in den Einstellungen soll es eine **Modusauswahl** geben.

## Betroffene Bereiche

### StatusServer (Statuswebanwendung)

- Zentrale Verwaltung/Ablage der GitHub-App-Anbindungen (App-ID, Private Key, Webhook Secret, Name)
- GitHub-App-Authentifizierung (App-JWT, Installations-Zugriffstoken)
- Installationserkennung und Speicherung der Installation↔Repository-Zuordnung
- Öffentlich erreichbarer Webhook-Endpunkt mit HMAC-Signaturvalidierung
- Persistenter Arbeitsauftrags-Puffer (Erzeugung, Speicherung, Statusverwaltung `Pending/Running/Completed/Failed`)
- Bereitstellung der Auftragsabholung inkl. atomarer Reservierung/Lease und Statusrückmeldung
- Transformation GitHub-spezifischer Ereignisse in das generische SCM-Ereignismodell (Ablageort der Transformationslogik offen — siehe Offene Fragen)

### Softwareschmiede (Desktop-App)

- Abholung offener SCM-Arbeitsaufträge vom StatusServer
- Absicherung der Übernahme gegen parallele Bearbeitung (auch instanzübergreifend)
- Rückmeldung des Bearbeitungsstatus nach Abschluss
- Ausschließliche Durchführung der eigentlichen Analyse und Bearbeitung
- Start-/periodischer Abgleich gepufferter Ereignisse
- Integration in den vorhandenen generischen Ereigniskern (persistente SCM-Ereignisse, Aufgaben-Leases, Ereignisvalidierung) — Wiederverwendung statt parallelmodell
- Modusauswahl in den Einstellungen (Ablösung der alten Inbox-Abrufe)

## Abläufe

1. Eine GitHub App wird extern in GitHub registriert und auf ausgewählten Repositories installiert; ihre Anbindungsdaten werden in der Statuswebanwendung konfiguriert.
2. Ereignisse installierter Repositories werden per Webhook an den öffentlichen Endpunkt der Statuswebanwendung übertragen.
3. Die Statuswebanwendung validiert den Webhook (HMAC, `X-Hub-Signature-256`); ungültige/nicht authentifizierte Webhooks werden nicht verarbeitet.
4. Gültige Ereignisse werden in das generische SCM-Ereignismodell transformiert und als persistente SCM-Arbeitsaufträge (Status `Pending`) abgelegt — auch wenn die Softwareschmiede nicht läuft.
5. Die Softwareschmiede ruft offene Arbeitsaufträge ab, reserviert sie atomar (Lease) und verarbeitet sie intern zu tatsächlichen Bearbeitungen.
6. Nach Abschluss aktualisiert die Softwareschmiede den Bearbeitungsstatus (`Completed`/`Failed`).
7. Beim Start und periodisch fährt die Softwareschmiede einen Abgleich, um zwischenzeitlich gepufferte Ereignisse zu übernehmen.

## Konfiguration

Pro GitHub-App-Anbindung müssen konfigurierbar sein:

- App-ID
- Private Key
- Webhook Secret
- Name der GitHub App

Zusätzlich: Modusauswahl in den Einstellungen der Softwareschmiede (neuer GitHub-App-Weg vs. bisheriger Inbox-Abruf; Ziel ist die Ablösung der alten Abrufe).

Eine Benutzeroberfläche zur GitHub-App-Konfiguration ist ausdrücklich Nichtziel; der konkrete Verwaltungsweg (Konfigurationsdatei, Datenbank oder Admin-API) ist offen.

## Akzeptanzkriterien

Aus dem Issue abgeleitet (das Issue enthält keine explizite Akzeptanzkriterien-Liste — Annahme: folgende Kriterien sind aus den Anforderungen ableitbar):

1. Webhook-Ereignisse der Typen `issues.opened`, `issue_comment.created` (Issues und PRs) und `pull_request.opened` werden vom StatusServer validiert entgegengenommen; ungültige Signaturen werden verworfen.
2. Aus jedem validen Ereignis entsteht ein persistenter SCM-Arbeitsauftrag im generischen Modell mit allen geforderten Mindestfeldern.
3. Die Softwareschmiede holt offene Aufträge abgesichert gegen Parallelbearbeitung ab und meldet den Endstatus zurück.
4. Ereignisse gehen nicht verloren, wenn die Softwareschmiede zum Empfangszeitpunkt nicht läuft.
5. Keine doppelte Bearbeitung desselben fachlichen Ereignisses über GitHub-App-Weg und Inbox-Abruf (konsistente Ereignisidentifikation).
6. Die Softwareschmiede verarbeitet keine GitHub-spezifischen Webhook-Payloads direkt.
7. Mehrere GitHub Apps bzw. mehrere Installationen derselben App werden unterstützt; Meldungsverteilung ist pro App-Instanz bestätigt.
8. Neue SCM-Systeme können durch reine Bereitstellung von Authentifizierung, Ereignisempfang und Transformation angebunden werden, ohne die zentrale Auftragsverwaltung anzupassen.
9. In den Einstellungen existiert eine Modusauswahl; der neue Weg löst die alten Inbox-Abrufe ab.
10. Zusammen mit Issue #495: Alle Repositories melden am Ende ihre Ereignisse.

## Nicht-Ziele

Explizit im Issue ausgeschlossen:

- die bestehende Keyword-basierte Auslösung
- die bestehende Inbox-basierte Auslösung
- die konkrete Benutzeroberfläche zur GitHub-App-Konfiguration
- die automatische Installation einer GitHub App auf Repositories
- SCM-spezifische Bearbeitungslogik innerhalb der Softwareschmiede
- das Anlegen oder Verändern der GitHub-App-Objekte bei GitHub selbst (aus der Präzisierung des „Verwaltung"-Begriffs)

## Offene Fragen

Aus dem Issue explizit als „Offen" markiert bzw. im Analyse-Kommentar als ungeklärt benannt. Bereits vom Eigentümer beantwortete Punkte sind entsprechend gekennzeichnet und bei den Fachlichen Anforderungen berücksichtigt, hier aber der Vollständigkeit halber weitergeführt.

1. **Schutz des Private Key** im Ruhezustand: Ablageort, Verschlüsselung, Rotationsverfahren — sowie der Verwaltungszugang zur Konfiguration (Konfigurationsdatei, Datenbank oder Admin-API). *(ungeklärt)*
2. **Installations-Synchronisation:** Aktualisierungsweg der Installation↔Repository-Zuordnung — Auswertung der Webhook-Ereignisse `installation`/`installation_repositories` (dann zusätzlich zu abonnieren) und/oder periodischer Abgleich über die GitHub-App-API. Diese Entscheidung beeinflusst die Liste der zu abonnierenden Ereignisse. *(ungeklärt)*
3. **Webhook-Idempotenz:** Behandlung doppelt zugestellter Webhooks über `X-GitHub-Delivery`, sowie die HTTP-Antwortsemantik (welche Statuscodes eine GitHub-Neuzustellung auslösen bzw. verhindern). *(ungeklärt)*
4. **Statusmodell-Mapping:** Abbildung des Auftragsstatus `Pending/Running/Completed/Failed` auf das feinere, bereits vorhandene Ereignisstatusmodell der Softwareschmiede. *(ungeklärt)*
5. **Retry/Cleanup:** Retry-Strategie und maximale Versuchszahl für Aufträge in `Failed`; Aufbewahrungs- und Aufräumregeln (Retention) für abgeschlossene Aufträge. *(ungeklärt)*
6. **Transportrichtung StatusServer↔Softwareschmiede:** Pull-Abruf per API oder Nutzung der bestehenden Relay-Verbindung; Abrufintervall und resultierende Ereignislatenz. *(ungeklärt)*
7. **Authentifizierung auf dem Kanal** StatusServer↔Softwareschmiede (z. B. Wiederverwendung des vorhandenen Relay-Token-Verfahrens). *(ungeklärt)*
8. **Reconciliation bei Ausfall der Statuswebanwendung selbst:** Nutzung der GitHub-Wiederzustellung zugestellter/verworfener Deliveries und/oder Abgleichsabruf über die App-API. *(ungeklärt)*
9. **Führung bei Doppellieferung:** Ersetzt der GitHub-App-Weg den Inbox-Abruf schrittweise oder dauerhaft parallel; wer ist bei Doppellieferung führend? — *Beantwortet vom Eigentümer: Die Inbox-/Neulösung soll die alten Abrufe ablösen; Modusauswahl in den Einstellungen.* (Detail offen: konkrete Ausgestaltung des Übergangs/der Führung während der Koexistenz)
10. **Umfang der Ereignisaktionen:** nur `opened`/`created` oder auch `edited`/`reopened`/`synchronize`; PR-Diff-Kommentare (`pull_request_review_comment`) vs. Issue-Kommentare? — *Beantwortet vom Eigentümer: nur `opened`/`created` + Kommentare auf Issues und PRs.*
11. **Nachladen von GitHub-Ressourcen:** Muss die Statuswebanwendung aus Ereignissen heraus GitHub-Ressourcen nachladen (wofür Installations-Token nötig wären), oder genügt die Webhook-Payload? — *Teilbeantwortet vom Eigentümer: abhängig davon, ob die Payload alles für einen ausreichend informativen Prompt enthält.* (Konkrete Entscheidung weiterhin offen, da payloadabhängig)
12. **Start-/periodischer Abgleich gepufferter Ereignisse** durch die Softwareschmiede? — *Beantwortet vom Eigentümer: ja.*
13. **Mehrere Apps/Installationen mit überlappenden Repositories?** — *Beantwortet vom Eigentümer: ja; Meldungsverteilung muss pro App-Instanz bestätigt sein.* (Technische Konkretisierung der „Bestätigung pro App-Instanz" ggf. noch zu klären)

## Quellen

- GitHub-Issue #511: „Überwachung von GitHub als GitHub-App" — https://github.com/martin-stromberg/Softwareschmiede/issues/511
- Analyse-Kommentar von `softwarewerkstatt` (Schwachstellen, Alternativen, Risiken) im selben Issue
- Antwortkommentar von `martin-stromberg` (Repository-Eigentümer) mit Bezug auf Issue #495 und Antworten auf offene Fragen
