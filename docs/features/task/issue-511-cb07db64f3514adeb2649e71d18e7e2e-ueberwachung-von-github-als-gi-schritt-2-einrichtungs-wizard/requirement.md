# Übersetzte Kundenanforderung

Quelle: `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/project-plan.md`, Abschnitt „Schritt 2: Wizard zur GitHub-App-Einrichtung in den Einstellungen der WPF-Anwendung“ (unverändert übernommen).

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
