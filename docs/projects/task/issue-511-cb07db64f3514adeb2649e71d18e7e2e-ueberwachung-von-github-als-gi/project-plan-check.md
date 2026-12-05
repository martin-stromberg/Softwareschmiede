# Projektplan-Prüfung

## Ergebnis

**Status:** Projektplan vollständig

## Abgleich Anforderung ↔ Entwicklungsschritte

| # | Anforderung (Kurzform) | Schritt | Abgedeckt | Kurzbegründung |
|---|------------------------|---------|-----------|----------------|
| 1 | GitHub-Integration basiert auf GitHub Apps (registriert/installiert in GitHub) | 1 | ja | Rahmenbedingung in Schritt 1 explizit beschrieben („extern in GitHub registrierte Apps"); die externe Registrierung selbst ist kein Entwicklungsgegenstand |
| 2 | Zentrale Verwaltung der App-Anbindungen im StatusServer (nur Ablage) | 1 | ja | Admin-API zum Anlegen/Aktualisieren/Entfernen, explizit ohne Anlegen/Verändern bei GitHub; Akzeptanzkriterien decken es ab |
| 3 | GitHub-App-Authentifizierung (App-JWT, Installations-Zugriffstoken) | 1 | ja | Explizit in Beschreibung und zwei eigenen Akzeptanzkriterien |
| 4 | Mehrere Apps/Installationen, überlappende Repos, Meldungsverteilung pro App-Instanz | 1, 4, 5 | ja | Verwaltbarkeit in Schritt 1, getrennte Zuordnung in Schritt 4, App-Instanz als Teil der Auftragsidentifikation in Schritt 5 |
| 5 | Erkennen, auf welchen Repos eine App installiert ist | 4 | ja | Kerninhalt von Schritt 4 inkl. Akzeptanzkriterium |
| 6 | Installation↔Repository-Zuordnung speichern | 4 | ja | „persistent gespeichert", eigenes Akzeptanzkriterium |
| 7 | Zuordnung für Bearbeitungsvorgänge abrufbar | 4 | ja | Eigenes Akzeptanzkriterium („für nachgelagerte Verarbeitungsschritte abrufbar") |
| 8 | Öffentlich erreichbarer Webhook-Endpunkt | 3 | ja | Inkl. Reverse-Proxy/PathBase-Anforderung als Akzeptanzkriterium |
| 9 | HMAC-Validierung (`X-Hub-Signature-256`) | 3 | ja | Zentraler Inhalt von Schritt 3 |
| 10 | Ungültige/nicht authentifizierte Webhooks werden nicht verarbeitet | 3 | ja | Akzeptanzkriterium „keinerlei Verarbeitungswirkung" |
| 11 | Ereignisse `issues.opened`, `issue_comment.created` (Issues+PRs), `pull_request.opened` | 5 | ja | Wörtlich in Beschreibung und Akzeptanzkriterien |
| 12 | Nur `opened`/`created`, kein `edited`/`reopened`/`synchronize` | 5 | ja | „ausdrücklich nicht im Umfang" in der Beschreibung |
| 13 | Erweiterbarkeit für weitere GitHub-Ereignisse ohne Umstrukturierung | 5 | ja | Explizite Anforderung in der Beschreibung von Schritt 5 |
| 14 | Generisches SCM-Ereignismodell, Wiederverwendung statt Parallelmodell | 5 | ja | Inkl. Verortungsvorgabe für gemeinsame Nutzung durch beide Anwendungen |
| 15 | Transformation innerhalb der GitHub-Anbindung | 5 | ja | „vollständig innerhalb der GitHub-Anbindung auf dem Server" |
| 16 | Softwareschmiede verarbeitet keine GitHub-Payloads | 5, 7 | ja | In Schritt 5 als Vorgabe, in Schritt 7 als Akzeptanzkriterium nachgewiesen |
| 17 | Persistente SCM-Arbeitsaufträge aus Ereignissen | 5 | ja | Akzeptanzkriterium „genau ein persistenter SCM-Arbeitsauftrag im Status `Pending`" |
| 18 | Begriffliche Trennung Arbeitsauftrag vs. WorkItem | 5 | ja | Explizit als „strikt zu trennen" beschrieben |
| 19 | Mindestfelder des Arbeitsauftrags | 5 | ja | Alle acht Felder aus der Anforderung wörtlich übernommen |
| 20 | Status `Pending/Running/Completed/Failed` | 5 | ja | Inkl. bestätigtem Statusmodell-Mapping als Puffersemantik |
| 21 | Abholung offener Arbeitsaufträge durch die Softwareschmiede | 6, 7 | ja | Serverseitige Schnittstelle in Schritt 6, Abruf in der App in Schritt 7 |
| 22 | Atomare Reservierung/Lease, auch instanzübergreifend | 6, 7 | ja | Akzeptanzkriterien mit Konkurrenztest und Lease-Ablauf |
| 23 | Statusaktualisierung nach Abschluss | 6, 7 | ja | Rückmeldung `Completed`/`Failed` auf beiden Seiten |
| 24 | Analyse/Bearbeitung ausschließlich in der Softwareschmiede | 7 | ja | Explizit in Beschreibung von Schritt 7 |
| 25 | Kein Ereignisverlust, wenn die Softwareschmiede nicht läuft | 5 | ja | Akzeptanzkriterium: Pufferung funktioniert auch ohne je verbundene App |
| 26 | Dauerhafte Speicherung bis erfolgreiche Verarbeitung | 5 | ja | „überleben einen Neustart … bis sie erfolgreich verarbeitet wurden" |
| 27 | Empfang unabhängig von Verfügbarkeit der Softwareschmiede | 5 | ja | „hängen in keiner Weise davon ab, ob eine Softwareschmiede gerade läuft" |
| 28 | Start-/periodischer Abgleich gepufferter Ereignisse | 8 | ja | Kerninhalt von Schritt 8 mit zwei eigenen Akzeptanzkriterien |
| 29 | Weitere SCM-Systeme nutzen denselben Verarbeitungsweg | 5 | ja | SCM-Neutralität als Entwurfsvorgabe und Akzeptanzkriterium |
| 30 | Neue Anbindungen liefern nur Authentifizierung, Empfang, Transformation | 5 | ja | Wörtlich im Akzeptanzkriterium („gedankliches zweites SCM-System") |
| 31 | Zentrale Auftragsverwaltung ohne Anpassung | 5 | ja | „kein GitHub-Bezug in der zentralen Auftragsverwaltung" |
| 32 | Keine Doppelbearbeitung; konsistente Ereignisidentifikation über beide Wege | 5, 9 | ja | Identitätsgrundlage in Schritt 5 (inhaltsbasiert, versionsbewusst), End-to-End-Nachweis und Dedup-Regel in Schritt 9 |
| 33 | Ablösung des Inbox-Abrufs, Modusauswahl in den Einstellungen | 9 | ja | Inkl. Übergangsregel (Abschaltung erst nach bestätigter App-Einrichtung) |

## Abhängigkeitsprüfung

- **Zyklenfreiheit:** gegeben. Vergebene Kanten: 2→1, 3→1, 4→1, 5→{3,4}, 6→5, 7→6, 8→7, 9→7 — der Graph ist ein DAG (Schritt 1 ist einzige Wurzel).
- **Nur Verweise auf frühere Schritte:** erfüllt; jede Abhängigkeit zeigt auf eine kleinere Schrittnummer.
- **Konsistenz Übersichtstabelle ↔ Schrittdetails:** vollständig konsistent; alle neun Zeilen der Tabelle stimmen in Titel, Abhängigkeiten und Bereichen mit den Schrittdetails überein.
- **Transitive Vollständigkeit:** Schritt 8 nutzt den API-Abgleich aus Schritt 4 und die Antwortsemantik aus Schritt 3 — beide sind über 7→6→5→{3,4} transitiv gesichert, kein direkter Verweis nötig. Schritt 9 nutzt den Status-Endpunkt aus Schritt 1/2 — ebenfalls transitiv abgedeckt (auch wenn Schritt 2 als paralleler Zweig keine Pflichtvoraussetzung von 9 ist; der Status-Endpunkt selbst stammt aus Schritt 1, der über 7 transitiv Vorfahre ist).

## Fehlende oder unvollständige Punkte

Keine. Alle 33 fachlichen Anforderungen sind eindeutig mindestens einem Entwicklungsschritt zugeordnet und durch Beschreibung/Akzeptanzkriterien abgedeckt. Kein Nicht-Ziel wird als Arbeit eingeplant — im Gegenteil: Schritte 1, 2 und 9 benennen die Nicht-Ziele (keine Server-Admin-UI, keine GitHub-App-Objektveränderung, Keyword-Auslösung unberührt, keine SCM-spezifische Bearbeitungslogik) explizit als Ausschluss. Bereiche, Abläufe (Webhook-Empfang → Validierung → Transformation → Puffer → Pull → Reservierung → Verarbeitung → Rückmeldung → Abgleich) und Konfigurationspunkte (App-ID, Private Key, Webhook Secret, Name, Modusauswahl) der Anforderung sind vollständig abgebildet. Alle sechs geprüften Nutzerentscheidungen sind eingearbeitet: Admin-API + SecretStorage + Status-Endpunkt (Schritt 1), WPF-Wizard mit Ausrufezeichen-Hinweis (Schritt 2), HTTP-Pull mit Relay-Token (Schritt 6) und 30–60-s-Intervall (Schritt 7), Dedup „zuerst gewinnt" plus Modusauswahl-Übergang mit Einrichtungsbestätigung (Schritt 9).

## Hinweise

1. **Lifecycle-Tauglichkeit:** Alle neun Schritte enthalten eine ausführliche, in sich verständliche Beschreibung und messbare Akzeptanzkriterien und sind grundsätzlich eigenständig als Lifecycle-Eingabe verwendbar. Die Beschreibungen verweisen stellenweise auf andere Schritte („aus Schritt 3", „die in Schritt 1 geschaffene Admin-API") — die referenzierte Substanz ist jeweils im selben Text knapp mitbeschrieben, sodass die Schritte auch ohne Projektkontext verständlich bleiben; beim Versand als Lifecycle-Eingabe empfiehlt sich dennoch, die Abhängigkeitskette als Kontext mitzugeben (was der Lifecycle ohnehin tut).
2. **Anforderung 1** beschreibt eine externe Rahmenbedingung (Registrierung/Installation der App erfolgt bei GitHub durch den Anwender), nicht gelieferte Software — die Zuordnung zu Schritt 1 ist dokumentarischer Natur, eine Lücke besteht nicht.
3. **Issue-#495-Kopplung** („alle Repositories melden ihre Ereignisse") ist kein eigenständig lieferbarer Schritt dieses Plans, wird aber im Gesamtziel und in Schritt 9 als Zielbild/Vorbereitung korrekt verortet — angemessen, da #495 ein separates Issue ist.
4. **Offene Fragen der Anforderung:** Alle 13 offenen Fragen sind im Abschnitt „Offene Punkte" des Plans als entschieden dokumentiert und den verbindlichen Schritten zugeordnet — inkl. der dokumentierten Annahme zum Verzicht auf serverseitiges Nachladen von GitHub-Ressourcen (Frage 11) in Schritt 5.
