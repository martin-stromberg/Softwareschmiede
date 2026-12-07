# Dokumentationsnachweis – Schritt 5

Erstellt am: 2026-12-05

## Aktualisierte Dokumentation

- `docs/help/status-webseite/api.md` — Persistenz-/Wirkungsbeschreibung des Webhook-Endpunkts inklusive atomarer Auftragserzeugung, unterstützten Ereignissen und 5xx bei fehlender Zuordnung
- `docs/help/status-webseite/architektur.md` — SCM-neutraler Auftragsstore, GitHub-Transformer, Retention-Dienst und aktualisierter Webhook-Datenfluss
- `docs/help/status-webseite/ablauf-technisch.md` — technischer Ablauf von Signaturprüfung, Transformation, atomarer Ablage, Deduplizierung, Reservierung, Retry und Retention
- `docs/help/status-webseite/beschreibung.md` — fachliche Beschreibung der installationsbezogenen SCM-Auftragspufferung ohne verbundene App-Instanz
- `docs/help/status-webseite/business-rules.md` — Regeln zu installationsbezogener Auftragsidentität, atomarer Annahme, grobem Transportstatus, Retry und Retention
- `docs/help/status-webseite/datenmodell.md` — neue Tabelle `ScmWorkOrders`, Installations-/Repository-Zuordnung, Beziehungen und Diagramm
- `server/README.md` — ausführliche Betriebsdoku der Transformation, Schlüsselkonsistenz zum Pull-Weg, Dedup, Lease/Retry/Retention und Scope-Grenze ohne Abholschnittstelle
- `README.md` — kurze Projektsicht auf den persistenten SCM-Arbeitsauftrags-Puffer
- `docs/RELEASE_NOTES.md` — zweisprachiger Release-Note-Eintrag

## Dokumentierte Betriebs- und Designentscheidungen

- Es werden ausschließlich `issues.opened`, `issue_comment.created` (Issues und Pull Requests) und `pull_request.opened` transformiert; andere Aktionen bleiben durable Rohbelege ohne Auftrag.
- Der Server lädt keine GitHub-Ressourcen nach. Fehlt die Installation↔Repository-Zuordnung oder ein Pflichtfeld, wird nicht durable angenommen, damit GitHub nach dem Installationsabgleich erneut zustellen kann.
- Viewer-/Berechtigungsfelder der generischen Beobachtung enthalten konservative Platzhalter (`github-app`, `CanWrite=false`), weil der Webhook keine solche Auflösung enthält; sie beeinflussen `ContentKey`/`EventKey` nicht und werden später in der App erneut aufgelöst.
- Der Auftragspuffer ist SCM-neutral und kein App-WorkItem. Providerdetails sind opaque Zeichenfolgen bzw. Teil der generischen Beobachtung.
- Die Abhol- und Rückmeldeschnittstelle ist bewusst nicht enthalten; vorbereitet sind nur die atomaren speicherseitigen Lease-/Statusoperationen.
