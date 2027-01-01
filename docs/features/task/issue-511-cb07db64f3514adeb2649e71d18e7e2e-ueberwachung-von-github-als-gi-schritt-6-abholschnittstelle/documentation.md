# Dokumentationsnachweis – Schritt 6

Erstellt am: 2026-12-05

## Aktualisierte Dokumentation

- `docs/help/status-webseite/beschreibung.md` — fachliche Beschreibung der versionierten HTTP-Pull-API, Lease-Abholung und Statusrückmeldung
- `docs/help/status-webseite/api.md` — Authentifizierung, alle vier Endpunkte, Request-/Response-Formen, Statuscodes, Atomarität und Leerabruf
- `docs/help/status-webseite/ablauf-technisch.md` — technischer Ablauf der Pull-Abholung von Tokenprüfung über Fälligkeitsabfrage bis Claim/Release/Completion
- `docs/help/status-webseite/architektur.md` — Endpunkt-/Store-Zuschnitt, Vertragsbeziehung und aktualisierter Datenfluss inklusive Diagramm
- `docs/help/status-webseite/business-rules.md` — fachliche Regeln der Pull-Lease, Owner-Bindung, Lease-Ablauf, Release, Retry und generischer Übertragung
- `docs/help/status-webseite/datenmodell.md` — Lease-Felder jetzt als aktive HTTP-Pull-Reservierung statt nur vorbereiteter Semantik beschrieben
- `server/README.md` — Endpunktübersicht, ausführliche Betriebsdoku der Pull-API und präzisierte Store-Operationen
- `README.md` — kurze Projektsicht auf die SCM-Arbeitsauftrags-Pull-API und die erweiterten geteilten Verträge
- `docs/RELEASE_NOTES.md` — zweisprachiger Release-Note-Eintrag; die Schritt-5-Notiz wurde von „bereitet Abholung vor" auf den jetzt verfügbaren Stand präzisiert
- `changes.log` — Eintrag vom 2026-12-05 mit Implementierungs-, Test- und Dokumentationsnachweis

## Dokumentierte Betriebs- und Designentscheidungen

- Die Richtung ist ausschließlich Pull durch die Softwareschmiede; der Server initiiert keine Verbindung zur App.
- Die Maschinenschnittstelle nutzt das bestehende Relay-Token-Verfahren und weder Identity-Cookies noch ein neues Auth-Schema.
- Ein gelisteter Auftrag ist noch nicht reserviert; erst der atomare Claim entscheidet. Verlierer erhalten 409 ohne Auftragsdaten.
- Lease-Verlängerung erfolgt über denselben Claim-Endpunkt durch denselben Owner; explizites Release erhöht den Versuchszähler nicht.
- `Failed` benötigt eine Diagnose. Der Server entscheidet anhand der Retry-Staffel, ob der Auftrag erneut fällig wird oder endgültig fehlschlägt.
- Das spätere Client-Pollintervall von 30–60 Sekunden ist dokumentiert, wird aber nicht serverseitig erzwungen.
- Übertragen wird ausschließlich das versionierte generische SCM-Vertragsmodell; GitHub-Rohpayloads bleiben serverinterne Eingangsbelege.
