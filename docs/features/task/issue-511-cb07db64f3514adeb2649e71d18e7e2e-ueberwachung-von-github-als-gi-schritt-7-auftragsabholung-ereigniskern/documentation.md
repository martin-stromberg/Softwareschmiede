# Dokumentationsnachweis – Schritt 7

Erstellt am: 2026-12-06

## Aktualisierte Dokumentation

- `docs/help/einstellungen/remote-uebersicht.md` — beschreibt, dass dieselbe Remote-Übersichts-Konfiguration (Server-URL, Relay-Token, Instanz-ID) auch die SCM-Arbeitsauftragsabholung aktiviert und welche Voraussetzungen dafür gelten.
- `docs/help/status-webseite/beschreibung.md` — ersetzt den früheren Vermerk „Client ist ein späterer Ausbauschritt“ durch den implementierten clientseitigen Hintergrunddienst und die gemeinsame Ereigniskern-Pipeline.
- `docs/help/status-webseite/api.md` — präzisiert das jetzt implementierte 60-Sekunden-Clientintervall im bestätigten 30–60-Sekunden-Bereich.
- `docs/help/status-webseite/ablauf-technisch.md` — neuer Abschnitt zur clientseitigen Abholung: Konfigurationsvoraussetzungen, atomarer Claim, Lease-Nachführung, Rebasierung, Ereigniskern, Completion/Failure-Mapping, Release und Absturzverhalten.
- `docs/help/status-webseite/architektur.md` — ergänzt den Datenfluss um den `ScmWorkOrderPullService` und die Rückmeldung des terminalen Kernausgangs.
- `docs/help/status-webseite/business-rules.md` — neue fachliche Regeln zur clientseitigen Auftragsverarbeitung ohne Schattenpipeline, inklusive Node-ID-Zuständigkeit, Filter-/Failure-Unterscheidung und Lease-Ablauf.
- `docs/help/plugins/github-ereignisse/beschreibung.md` — erklärt den optionalen serverseitigen Webhook-Eingang und seine einheitliche Bedienung in der SCM-Ereignisübersicht aus Anwendersicht.
- `docs/help/plugins/github-ereignisse/ablauf-anwender.md` — ergänzt Voraussetzungen und Eingangsprüfung für den optionalen Push-Weg über die Remote-Übersicht.
- `docs/help/plugins/github-ereignisse/ablauf-technisch.md` — beschreibt den serverseitigen Push-Eingang als zusätzliche Quelle des bestehenden SCM-Ereigniskerns, inklusive Deduplizierung, Aufgabenzuordnung und Endstatusrückmeldung; Ablaufnummern und Diagramm wurden angepasst.
- `docs/help/plugins/github-ereignisse/architektur.md` — ergänzt Komponenten und Datenfluss des Pull-Dienstes.
- `docs/help/plugins/github-ereignisse/business-rules.md` — ergänzt die fachlichen Regeln serverseitig gepufferter Arbeitsaufträge.
- `README.md` — Projektsicht der Remote-Übersicht ergänzt den neuen Pull-Client und dessen Verhalten.
- `docs/RELEASE_NOTES.md` — zweisprachiger neuer Release-Note-Eintrag zur clientseitigen Abholung.
- `changes.log` — neuer Eintrag vom 2026-12-06 mit Implementierungs-, Test- und Dokumentationsnachweis.

## Dokumentierte Betriebs- und Designentscheidungen

- Die Abholung ist an die vorhandene SCM-Ereignisüberwachung und eine vollständig konfigurierte Remote-Übersicht gebunden; es gibt keine neue Benutzeraktion und kein zusätzliches Credential.
- Der Server bleibt die einzige instanzübergreifende Transportwahrheit. Der Client speichert Claims bewusst nur flüchtig; Absturz und Kommunikationsverlust werden über den Lease-Ablauf aufgelöst.
- Der atomare Server-Claim entscheidet über den Gewinner konkurrierender Instanzen. Ein verlorener Claim oder eine verlorene Lease erzeugt keine lokale Zweitverarbeitung.
- Die Ingestion verarbeitet ausschließlich die generische `ScmEventObservation`; GitHub-spezifische Payloads erreichen die App nicht.
- Trigger-Validierung, Aufgabenzuordnung, Deduplizierung, Zustellung, Outbox und manuelle Warteschlangenaktionen bleiben die bereits bestehenden Mechanismen des generischen Ereigniskerns.
- Eine triggerlose Beobachtung ist eine erfolgreiche Filterung (`Completed`); ein auslösender Auftrag ohne eindeutig zuordenbare lokale Aufgabe wird als `Failed` gemeldet, damit er nicht als vermeintlich abgeschlossener Transport verloren geht.
- Lokale Zuständigkeit verlangt neben dem normalisierten Alias auch Host und stabile Repository-Node-ID; reine owner/name-Gleichheit genügt bei wiederverwendeten Repository-Namen nicht.
