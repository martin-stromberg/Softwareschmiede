# Anforderungsaufbereitung: Strategiewechsel – Verarbeitungsmodus für KI-Orchestrierung (GitHub-Issue #549)

Quelle: GitHub-Issue #549 in `martin-stromberg/Softwareschmiede` (vollständige Issue-Beschreibung aus der SCM-Event-Anfrage). Alle als „Vorgabe" gekennzeichneten Punkte sind der Issue-Beschreibung unmittelbar entnommen. Annahmen und Interpretationen sind ausdrücklich als solche markiert.

## 1. Ziel

Die Softwareschmiede soll zwei getrennt wählbare **Verarbeitungsmodi** für SCM-Ereignisse anbieten:

1. **Klassische Überwachung:** das bestehende, regelbasierte Verhalten – bleibt unverändert erhalten.
2. **Smarte Orchestrierung (neu):** Ereignisse aus der GitHub-App-Anbindung werden einer projektbezogenen KI-Orchestrierungs-Session übergeben. Diese bewertet das Ereignis und entscheidet innerhalb eines eng begrenzten Aktionsrahmens selbst, welche der ausdrücklich freigegebenen Aktionen über eine kontrollierte interne Schnittstelle ausgeführt werden.

Die smarte Orchestrierung erlaubt ausschließlich die Nutzung der GitHub-App; der bisherige Pull-/Inbox-Beobachtungsweg steht für diesen Modus nicht zur Verfügung. In den Einstellungen kann jeweils genau einer der beiden Modi aktiviert werden; die Einstellungen zeigen nur die zum aktiven Modus passenden Optionen.

**Begriffsklärung (Vorgabe):** Der neue Umschalter betrifft die fachliche Verarbeitung eingegangener Ereignisse und ist zu unterscheiden von:

- **Beobachtungsweg:** wie Ereignisse technisch eintreffen (Inbox-/Pull-Abruf oder GitHub-App),
- **Kontomodus:** unter welchem Konto die klassische Überwachung und Antworten laufen (Benutzerkonto oder separates Konto),
- **Verarbeitungsmodus:** wie angenommene Ereignisse interpretiert und in Aktionen überführt werden (klassisch-regelbasiert oder KI-orchestriert) – diese Dimension wird mit diesem Issue neu eingeführt.

Die genaue Benennung und das Zusammenspiel dieser Einstellungen sind vor der Implementierung verbindlich zu klären.

## 2. Fachliche Anforderungen

### 2.1 Ist-Zustand und Ausgangslage (Vorgaben)

- Die klassische Verarbeitung nutzt heute die repository-basierte Überwachung mit den Kontomodi Benutzerkonto und separates Konto sowie Trigger- und Verzögerungs-Keywords.
- Über die GitHub-App-Anbindung werden derzeit nur die serverseitig freigegebenen Ereigniskombinationen `issues.opened`, `issue_comment.created` und `pull_request.opened` in generische Arbeitsaufträge übersetzt; diese folgen einem festen, regelbasierten Ausführungspfad.
- Es existiert bereits ein lokales, credentialfreies Informationsaustauschprotokoll zwischen Anwendung und CLI-Sessions.

### 2.2 Modus 1: Klassische Überwachung (Vorgaben)

- Bleibt erhalten und darf sich durch dieses Issue **nicht funktional verändern**, insbesondere:
  - bisherige Beobachtungs- und Kontoeinstellungen,
  - bisherige Keyword-/Trigger-Auswertung,
  - bestehende Ereignisvalidierung, Deduplizierung und Aufgabenzuordnung,
  - vorhandene manuelle Klärungs- und Eingriffsmöglichkeiten.
- Die heutigen Einstellungen des klassischen Modus bleiben sichtbar, solange dieser Modus aktiv ist. Im smarten Modus werden nur diejenigen klassischen Einstellungen weiter angezeigt oder ausgewertet, die dort ausdrücklich noch eine Rolle spielen.

### 2.3 Modus 2: Smarte Orchestrierung – Ereignisumfang (Vorgaben)

Mindestens folgende Ereignisse müssen verarbeitet werden können:

- Issue erstellt
- Issue-Kommentar hinzugefügt
- Pull Request erstellt
- Pull-Request-Kommentar hinzugefügt
- Issue-Assignee-Zuweisung
- Pull-Request-Assignee-Zuweisung
- Pull-Request-Reviewer-Zuweisung
- Issue geschlossen
- Pull Request geschlossen, jeweils mit und ohne Merge
- Issue wiedereröffnet
- Security-Vulnerability erstellt
- Security-Vulnerability geschlossen
- Action fehlgeschlagen

Die Ereignisse sind normalisiert und mit den erforderlichen Rohdaten so bereitzustellen, dass die KI alle nötigen Informationen erhält, um ein Backlog nacheinander abzuarbeiten und die Ergebnisse in einem Staging-Branch als Pre-Releases bereitzustellen.

### 2.4 Erlaubte Aktionen (Vorgaben)

Die Orchestrierung darf ausschließlich Aktionen auslösen, die deckungsgleich mit den heute manuell möglichen Aktionen sind:

- Aufgabe zu einem Issue starten
- Aufgabe zu einem Security-Issue starten
- Aufgabe zu einem Pull Request starten
- Status und Ausführungsstatus der Aufgaben des Projekts abfragen
- CLI starten
- CLI beenden
- Aufgabe beenden
- Pause einstellen
- Prompt an eine laufende Aufgabe senden

Für jede Aktion müssen Schnittstelle, Parameter, Ergebnis, Fehlerbild und Idempotenzverhalten eindeutig definiert werden. Die Aktionen werden über die Anwendung ausgeführt, sodass vorhandene fachliche Prüfungen, Sperren und Statusübergänge wirksam bleiben.

### 2.5 Sicherheitsmodell für eingehende Ereignisse (Vorgaben)

- Nur Ereignisse vom Repository-Owner, von der GitHub-App oder von anderen GitHub-Automatisierungskonten werden verarbeitet; Ereignisse anderer Absender werden nicht an die Orchestrierung weitergegeben.
- Die Prüfung muss anhand verifizierbarer GitHub-Identitäten erfolgen und darf sich nicht allein auf frei wählbare Anzeigenamen oder Ereignistexte verlassen.

### 2.6 Dedup- und Nebenläufigkeitsschutz (Vorgaben)

- Keine doppelte Aufgabe für dasselbe Issue (wie bei manuell gestarteten Aufgaben).
- Dedup-Regeln sind auch für Pull Requests und Security-Issues verbindlich zu definieren, soweit heute nicht eindeutig bestehend.
- Gleichzeitig eintreffende Ereignisse desselben Projekts dürfen nicht zu widersprüchlichen oder doppelten Aktionen führen.
- Die Orchestrierung muss erkennen können, ob eine Aktion bereits angefordert, gestartet oder abgeschlossen wurde.

### 2.7 Sicherheitsschranke bei laufender KI-Ausführung (Vorgaben)

Löst die Orchestrierung eine der folgenden Aktionen aus, während bei der betroffenen Aufgabe gerade eine KI-Ausführung läuft, gilt eine zusätzliche Sicherheitsschranke:

- Prompt an eine laufende Aufgabe senden
- Aufgabe beenden
- CLI beenden

Die Aktion wird zunächst **nicht** ausgeführt; die Schnittstelle liefert einen eindeutigen Warnhinweis bzw. Konfliktstatus zurück. Erst eine erneute Anforderung mit explizitem Bestätigungs-Flag führt die Aktion aus. Das Bestätigungs-Flag muss protokolliert werden und darf nicht implizit oder dauerhaft gelten.

### 2.8 Nachvollziehbarkeit und Audit (Vorgaben)

Alle Entscheidungen und Fernwirkungen der Orchestrierung müssen an der kontrollierten Schnittstelle nachvollziehbar protokolliert werden, mindestens:

- eingehendes Ereignis inklusive Korrelation zu Repository und Projekt,
- Start, Wiederverwendung, Neustart und Ende der Orchestrierungs-Session,
- angeforderte Aktion samt wesentlichen Parametern,
- vorhandene oder fehlende Bestätigungs-Flags,
- Ergebnis oder Fehler der Aktion,
- Zeitpunkt und technische Korrelationskennung.

Die Protokollierung darf keine Geheimnisse oder temporären Zugangsdaten enthalten. Aufbewahrungsdauer und Darstellung in der Benutzeroberfläche sind offene Punkte (siehe Abschnitt 8).

### 2.9 Beobachtbarkeit und Benutzerinteraktion (Vorgaben)

- Die Orchestrierungs-Session muss beim Projekt einsehbar sein, vergleichbar mit der heutigen Chat-Ansicht bei Aufgaben.
- Der Anwender kann Zwischendurch-Prompts an die Orchestrierung senden.
- Der Systemprompt muss weiterhin ausdrücklich melden, dass keine unmittelbare interaktive Benutzerantwort verfügbar ist; Benutzer-Prompts erreichen die Session asynchron über die Anwendung.

## 3. Betroffene Bereiche (Vorgaben, soweit im Issue benannt)

- **Einstellungen:** globaler Verarbeitungsmodus-Schalter, modusabhängige Optionsanzeige, Auswahl eines KI-Plugins für die Orchestrierung im smarten Modus.
- **GitHub-App-Anbindung / Ereigniseingang:** Erweiterung des verarbeiteten Ereignisumfangs, Normalisierung und Rohdatenbereitstellung.
- **Projekt-/Repository-Zuordnung:** technische Erzwingung der Eindeutigkeit (ein Repository nur einem Projekt).
- **Session-Verwaltung:** langlebige, projektbezogene Orchestrierungs-Sessions inkl. Persistierung der SessionId am Projekt.
- **Interne Kommunikationsschnittstelle:** neuer interner MCP-Server (siehe Abschnitt 5).
- **Projektbezogene Pause:** manuell und durch die Orchestrierung steuerbar.
- **Audit/Protokollierung** an der kontrollierten Schnittstelle.
- **Benutzeroberfläche:** Einsicht der Orchestrierungs-Session beim Projekt, Zwischendurch-Prompts.

*Annahme (keine ausdrückliche Vorgabe):* Die konkrete Code-Aufteilung (welche Projekte/Assemblies betroffen sind) ist im Issue nicht benannt und bei der Implementierung zu ermitteln.

## 4. Abläufe

### 4.1 Grundablauf der smarten Orchestrierung (Vorgaben)

1. In den Einstellungen wird für den smarten Modus ein KI-Plugin für die Orchestrierung ausgewählt.
2. Trifft ein Ereignis aus der GitHub-App-Anbindung ein, wird das zugehörige Projekt anhand des Repositories bestimmt.
3. Für dieses Projekt wird genau eine langlebige Orchestrierungs-Session gestartet bzw. wiederverwendet; pro Projekt läuft zu einem Zeitpunkt höchstens eine solche Session.
4. An die Orchestrierungs-Session werden übergeben:
   - die strukturierten Ereignisinformationen,
   - der globale Orchestrierungs-Prompt,
   - der projektbezogene Orchestrierungs-Prompt,
   - ein von der Anwendung vorgegebener Systemprompt.
5. Der Systemprompt erklärt der KI mindestens:
   - dass keine direkte Benutzerinteraktion möglich ist,
   - dass ihre Aufgabe die Auswertung des Ereignisses und die Entscheidung über den nächsten Schritt ist,
   - welche Informationen und Aktionen ihr zur Verfügung stehen,
   - dass sie ausschließlich die projektbezogene, kontrollierte Schnittstelle verwenden darf,
   - wie sie mit Unsicherheit, fehlenden Informationen und sicherheitsrelevanten Eingriffen umgehen soll.
6. Die Orchestrierung führt ihre Entscheidungen nicht direkt im SCM und nicht durch Manipulation interner Datenbestände aus, sondern ausschließlich über die dafür vorgesehene Schnittstelle der Anwendung.

### 4.2 Ereignisreihenfolge und Batch-Verarbeitung (Vorgaben)

Liegen mehrere Ereignisse für eine Aufgabe vor, werden sie nicht einzeln als unabhängige Prompts zugestellt, sondern gemeinsam als **ein** Prompt an die Orchestrierung übergeben. Die KI entscheidet im Projektkontext über Reihenfolge der Verarbeitung und darüber, welche Ereignisse durch spätere bereits überholt oder nicht mehr relevant sind.

### 4.3 Session-Lebenszyklus (Vorgaben)

- Orchestrierungs-Sessions laufen pro Projekt grundsätzlich dauerhaft und werden fortlaufend mit den Ereignissen der zugehörigen Repositories versorgt.
- Bei fehlerhafter Kommunikation mit einer Session wird die Session neu gestartet.
- Der Neustart darf nicht zum Verlust unverarbeiteter Ereignisse führen: Ereignisse müssen entweder vor der Zustellung dauerhaft vorgehalten oder nach einem Neustart eindeutig erneut zugestellt werden.
- Nach einem Neustart muss die Orchestrierung ausreichend Kontext erhalten, um keine bereits ausgeführte Aktion irrtümlich zu wiederholen.
- Für den Sitzungskontext wird zunächst auf die automatisierte Komprimierung durch den jeweiligen KI-Anbieter vertraut; eine anwendungseigene Langzeitkomprimierung ist **nicht** Teil der ersten Umsetzung.
- Bei Neustart der Anwendung müssen zuvor aktive Orchestrierungs-Sessions erneut gestartet werden; die vorherige Session wird geladen, ihre SessionId ist beim Projekt persistiert.
- Als Initialprompt wird der Neustart der Anwendung gemeldet, mit der Aufforderung, eventuelle vorherige Arbeiten fortzusetzen, falls es welche gab.
- Die Ereignisse des Projekts können über die Kommunikationsschnittstelle abgerufen werden, damit die Session ihren Verarbeitungsstand wiederherstellen und offene Ereignisse erkennen kann.
- Update, Absturz, sehr langer Ereignisrückstau und unzustellbare Sessions müssen denselben Wiederherstellungsmechanismus nutzen.

### 4.4 Verhalten bei Moduswechsel (Vorgaben)

- Wird während einer laufenden Verarbeitung vom smarten Modus weggeschaltet, erhält die betroffene Orchestrierungs-Session den Status „Abschluss findet statt".
- Die Session wird erst beendet, sobald die bereits laufende Ereignisverarbeitung abgeschlossen ist; neue Ereignisse werden ihr danach nicht mehr zugestellt.
- Die Aufgaben selbst (z. B. laufende CLI-Vorgänge) bleiben von der Umschaltung unberührt und verharren in ihrem aktuellen Status.
- Ein Wechsel zurück zum klassischen Modus darf nicht dazu führen, dass Ereignisse aus der Zeit im smarten Modus klassisch erneut verarbeitet werden.
- Beim Zurückschalten wird der Verarbeitungsstand des klassischen Modus so gesetzt, dass dieser nur Ereignisse nach dem Umschaltzeitpunkt sucht. Der Zeitstempelansatz ist Ausgangspunkt; für Webhook- oder Work-Order-basierte Eingänge ist zusätzlich zu prüfen, ob eine eindeutige Event-, Delivery- oder Sequenzmarke erforderlich ist, da dort kein reiner Pull-Zeitstempel existiert.

### 4.5 Fallback und Fehlerbehandlung (Vorgaben)

- Es gibt **keinen** automatischen Fallback in den klassischen Modus.
- Nicht behandelbare Fehler bleiben offen und müssen für den Anwender sichtbar sein.
- Ein manuelles Zurückschalten in den klassischen Modus ist jederzeit möglich; danach werden neue Ereignisse nicht mehr an die Orchestrierung weitergegeben, die kontrollierte Beendigung bereits laufender Verarbeitung (Abschnitt 4.4) bleibt bestehen.

### 4.6 Fehlerkorrektur und manueller Eingriff (Vorgaben)

- Der Verarbeitungsmodus ist ein global gültiger Schalter.
- Die projektbezogene Pause kann manuell und von der Orchestrierung über die kontrollierte Schnittstelle gesteuert werden; sie ist damit Teil der Automatisierung.
- Pausierte Aufgaben können keine Prompts empfangen; die Schnittstelle muss entsprechende Versuche mit einer eindeutigen Fehlerrückmeldung ablehnen.
- Der Anwender kann jederzeit manuell eingreifen, insbesondere Aufgaben beenden oder löschen und Pull Requests im SCM ablehnen.
- Die manuelle Pause oder Deaktivierung darf bereits laufende Aufgaben nicht unbeabsichtigt zerstören; sie verhindert nur die durch die Pause oder Deaktivierung definierten neuen Orchestrierungsschritte.
- Das Verhalten bei bereits zugestellten, aber noch nicht verarbeiteten Ereignissen während einer Pause ist ein offener Punkt (siehe Abschnitt 8).

### 4.7 Informationszugriff und Aktionsraum (Vorgaben)

- Ein Repository darf stets nur einem Projekt zugewiesen sein; diese Eindeutigkeit ist technisch sicherzustellen. Mehrfachzuordnungen müssen bei Einrichtung und Import verhindert werden; bestehende Konflikte sind eindeutig aufzulösen, bevor die smarte Orchestrierung für das Repository aktiv werden kann.
- Die Orchestrierung benötigt Zugriff auf die Aufgaben des betroffenen Projekts. Der Zugriff ist strikt projektbezogen:
  - Aufgaben, Ereignisse und Stati anderer Projekte werden nicht bereitgestellt.
  - Es werden keine zusätzlichen Berechtigungen geschaffen, die der Anwender nicht bereits manuell besitzt.
  - Die Schnittstelle muss jeden Zugriff eindeutig dem Projekt, der Orchestrierungs-Session und dem auslösenden Ereignis zuordnen können.

## 5. Konfiguration

### 5.1 Entschiedene Schnittstellenwahl (Vorgabe, bereits entschieden)

Die Kommunikation zwischen Anwendung und Orchestrierungs-LLM erfolgt über einen **internen, nicht öffentlich erreichbaren MCP-Server** mit **temporären, projekt- und sessionbezogenen Zugangsdaten**. Diese Entscheidung ist im Issue bereits getroffen:

- Als professionellster, stabilsten und sicherster Kommunikationsweg wird ein interner MCP-Server gewählt. Die Anwendung stellt dadurch eine typisierte, kontrollierte Werkzeugschnittstelle bereit, statt ein individuelles Austauschprotokoll weiter auszubauen.
- Der MCP-Server ist nicht öffentlich erreichbar.
- Seine Zugangsdaten werden temporär und ausschließlich für die jeweilige Orchestrierungs-Session erzeugt, sind projektbezogen begrenzt und werden beim Session-Ende widerrufen.
- Transport, Authentifizierung und Autorisierung müssen vor der Implementierung so konkretisiert werden, dass keine anderen Prozesse oder Projekte die Schnittstelle nutzen können (Details dazu sind offener Punkt 5 in Abschnitt 8).

### 5.2 Einstellungen (Vorgaben)

- In den Einstellungen kann jeweils genau einer der beiden Verarbeitungsmodi aktiviert werden (global gültiger Schalter).
- Die Einstellungen zeigen nur die zum aktiven Modus passenden Optionen.
- Für den smarten Modus wird ein KI-Plugin für die Orchestrierung ausgewählt.
- Es gibt einen globalen Orchestrierungs-Prompt und einen projektbezogenen Orchestrierungs-Prompt.

*Annahme (keine ausdrückliche Vorgabe):* Wo genau die Prompts in der Oberfläche gepflegt werden, ist im Issue nicht spezifiziert.

## 6. Akzeptanzkriterien (Vorgaben, aus dem Issue übernommen)

- Der klassische Modus bleibt unverändert auswählbar und funktional rückwärtskompatibel.
- Der Verarbeitungsmodus ist ein global gültiger Schalter; die Einstellungen zeigen nur die jeweils zum aktiven Modus passenden Optionen.
- Die smarte Orchestrierung ist ausschließlich mit der GitHub-App-Anbindung verfügbar.
- Der geforderte Ereignisumfang einschließlich Issue-, Kommentar-, Pull-Request-, Assignee-, Reviewer-, Schließ-, Wiedereröffnungs-, Security-Vulnerability- und Action-Fehlerereignissen ist vollständig normalisiert verfügbar.
- Im smarten Modus wird pro Projekt höchstens eine Orchestrierungs-Session verwendet; neue Ereignisse werden derselben Session zugeführt.
- Globaler Orchestrierungs-Prompt, projektbezogener Orchestrierungs-Prompt, Ereignisinformationen und Systemprompt erreichen die Session nachvollziehbar.
- Die Kommunikation zwischen Anwendung und Orchestrierungs-LLM erfolgt über einen internen, nicht öffentlich erreichbaren MCP-Server mit temporären, projekt- und sessionbezogenen Zugangsdaten.
- Die Orchestrierung kann nur die ausdrücklich freigegebenen, projektbezogenen Informationen lesen und nur die ausdrücklich freigegebenen Aktionen auslösen; Zugriffe auf andere Projekte sind technisch ausgeschlossen.
- Ein Repository kann technisch nicht mehreren Projekten zugewiesen sein.
- Liegen mehrere Ereignisse für eine Aufgabe vor, werden sie als ein gemeinsamer Prompt übergeben, damit die KI Reihenfolge und Relevanz bewerten kann.
- Die SessionId einer Orchestrierungs-Session ist beim Projekt persistiert; nach einem Anwendungsneustart wird die vorherige Session geladen und erhält den Neustart als Initialprompt mit der Aufforderung, vorherige Arbeiten fortzusetzen.
- Die Ereignisse des Projekts können über die Kommunikationsschnittstelle abgerufen werden.
- Die projektbezogene Pause kann manuell und durch die Orchestrierung gesteuert werden; pausierte Aufgaben können keine Prompts empfangen und liefern bei entsprechenden Versuchen eine eindeutige Fehlerrückmeldung.
- Nur Ereignisse vom Repository-Owner, von der GitHub-App oder von anderen GitHub-Automatisierungskonten werden verarbeitet.
- Die Dedup-Regeln verhindern doppelte Aufgaben für dasselbe Issue auch dann, wenn mehrere Ereignisse nahezu gleichzeitig eintreffen.
- Die Sicherheitsschranke bei laufender KI-Ausführung blockiert zunächst und führt erst mit explizitem Bestätigungs-Flag aus.
- Alle ausgelösten oder abgelehnten Aktionen sind an der Schnittstelle nachvollziehbar protokolliert, ohne Geheimnisse oder temporäre Zugangsdaten zu enthalten.
- Die Orchestrierungs-Session kann beim Projekt eingesehen werden; Zwischendurch-Prompts des Anwenders sind möglich, und der Systemprompt meldet weiterhin die fehlende unmittelbare Benutzerinteraktion.
- Es gibt keinen automatischen Fallback in den klassischen Modus; nicht behandelbare Fehler bleiben sichtbar offen. Ein manuelles Zurückschalten ist jederzeit möglich, und neue Ereignisse werden danach nicht mehr an die Orchestrierung weitergegeben.
- Beim Weggeschalten vom smarten Modus wird eine aktive Verarbeitung kontrolliert abgeschlossen; beim Zurückschalten werden keine während des smarten Modus verarbeiteten Ereignisse klassisch erneut verarbeitet.
- Kommunikationsfehler und Neustarts der Orchestrierungs-Session führen weder zu verlorenen Ereignissen noch zu ungewollt doppelten Aktionen.

## 7. Explizite Nicht-Ziele (Vorgaben)

- Eine sessionübergreifende Direktkommunikation der Orchestrierung mit laufenden Aufgaben-Sessions wird bewusst zurückgestellt.
- Das erlaubte „Prompt an eine laufende Aufgabe senden" ist davon abzugrenzen: Es erfolgt nicht als direkter Session-zu-Session-Kanal, sondern ausschließlich als kontrollierte Aktion über die Anwendung.
- Keine Erweiterung der Orchestrierung um beliebige SCM-Schreiboperationen, die der Anwender heute nicht über dieselbe fachliche Aktion ausführen könnte.
- Keine projektübergreifende Orchestrierung und kein Zugriff auf Aufgaben anderer Projekte.
- Keine anwendungseigene Langzeitkomprimierung des Sitzungskontexts in der ersten Umsetzung (es wird auf die automatisierte Komprimierung des KI-Anbieters vertraut).
- Kein automatischer Fallback in den klassischen Modus.

## 8. Offene Fragen (Vorgaben, aus dem Issue übernommen – vor der Implementierung zu klären)

1. **Architekturbegriff und Einstellungsoberfläche:** Wie werden Verarbeitungsmodus, Beobachtungsweg und Kontomodus in der Oberfläche eindeutig benannt und voneinander getrennt? Wie werden ungültige oder abhängige Kombinationen verhindert?
2. **Repository-Sonderfälle:** Wie werden Repositories ohne Projekt, inaktive Repositories und historische Mehrfachzuordnungen bei Migration oder Bestandsdaten behandelt?
3. **Sicherheitsmodell gegen Prompt-Injection:** Issue- und Kommentartexte sind potenziell angreifbar. Welche technischen und promptbasierten Schutzmaßnahmen verhindern, dass Ereignistexte die Orchestrierung zu unerwünschten Aktionen veranlassen?
4. **Bestätigungs-Flag:** Wie lautet der genaue Konfliktstatus, wie wird die erneute Anforderung eindeutig korreliert, und verfällt eine Bestätigung nach einer Frist?
5. **Konkrete MCP-Absicherung:** Welche Transportform wird verwendet, wie werden temporäre Zugangsdaten erzeugt, befristet, rotiert und widerrufen, und wie wird die projektbezogene Autorisierung technisch erzwungen?
6. **Pause mit bereits zugestellten Ereignissen:** Wie wird mit bereits zugestellten, aber noch nicht verarbeiteten Ereignissen während einer Pause umgegangen?
7. **Abbildung des Ereignisumfangs:** Welche konkreten GitHub-Webhook-Ereignisse und Aktionswerte bilden insbesondere Security-Vulnerabilities und fehlgeschlagene Actions ab, und welche normalisierten beziehungsweise rohen Daten werden jeweils bereitgestellt?
8. **Migration:** Wie werden bestehende Installationen standardmäßig im klassischen Modus belassen und vorhandene Projekt-/Repository-Zuordnungen auf Eindeutigkeit geprüft?

Zusätzlich im Issue als offen benannt:

- Genaue Aufbewahrungsdauer und Darstellung der Audit-Protokollierung in der Benutzeroberfläche.
- Genaue Benennung und Zusammenspiel von Verarbeitungsmodus, Beobachtungsweg und Kontomodus (vor Implementierung verbindlich zu klären).
- Für Webhook-/Work-Order-basierte Eingänge: Prüfung, ob eine eindeutige Event-, Delivery- oder Sequenzmarke anstelle eines Pull-Zeitstempels erforderlich ist.
