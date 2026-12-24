# Anforderung – HTTP-Pull-Abholschnittstelle des StatusServers

Die folgende Kundenanforderung wurde unverändert aus dem verbindlichen Projektplan übernommen:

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

