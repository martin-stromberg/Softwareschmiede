# Entwicklungsschritte – Projekt Überwachung von GitHub als GitHub-App

Branch: `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi`

| # | Titel | Abhängigkeiten | Branch | Status |
|---|-------|----------------|--------|--------|
| 1 | Serverseitige Verwaltung der GitHub-App-Anbindungen — Admin-API, SecretStorage und App-Authentifizierung | Keine | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-1-app-anbindungen-admin-api` | Fertig |
| 2 | Wizard zur GitHub-App-Einrichtung in den Einstellungen der WPF-Anwendung | 1 | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-2-einrichtungs-wizard` | Fertig |
| 3 | Öffentlich erreichbarer Webhook-Endpunkt mit HMAC-Signaturvalidierung | 1 | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-3-webhook-endpunkt` | Fertig |
| 4 | Installationserkennung und Speicherung der Repository-Zuordnung | 1 | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-4-installationserkennung` | Fertig |
| 5 | Transformation in das generische SCM-Ereignismodell und persistenter SCM-Arbeitsauftrags-Puffer | 3, 4 | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-5-ereignis-auftragspuffer` | Fertig |
| 6 | HTTP-Pull-Abholschnittstelle des StatusServers — atomare Reservierung und Statusrückmeldung | 5 | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-6-abholschnittstelle` | Fertig |
| 7 | Abholung der Arbeitsaufträge in der Softwareschmiede und Integration in den generischen Ereigniskern | 6 | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-7-auftragsabholung-ereigniskern` | Fertig |
| 8 | Start- und periodischer Abgleich sowie Reconciliation bei Serverausfall | 7 | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-8-abgleich-reconciliation` | Fertig |
| 9 | Koexistenz, Deduplizierung und Modusauswahl (Ablösung des Inbox-Abrufs) | 7 | `task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi-schritt-9-koexistenz-modusauswahl` | In Arbeit |
