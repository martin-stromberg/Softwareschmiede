# Abgleichspezifikation: Verarbeitung gegen die GitHub-Wahrheit

Verbindliche Spezifikation nach Neuorientierungsplan Schritt 0c (Nachplanung L5/N2-Operationalisierung). Ohne diese Spezifikation ist das a-Gatter nicht entscheidbar.

## 1. Zweck und ehrliche Grenze

Der Abgleich beantwortet genau eine Frage: **Hat die neue Anwendung jedes bei GitHub eingetretene Ereignis der überwachten Art gesehen — und kein Phantom zusätzlich?** Er ist ein Vollständigkeits- und Identitätsnachweis, kein Inhaltsnachweis.

**Grenze der Methode (ausdrücklich dokumentiert):** Editierte und nachträglich gelöschte Kommentare sind in der GitHub-Sicht verändert oder unsichtbar, obwohl ihr Webhook korrekt zugestellt und verarbeitet wurde. Solche Fälle sind **begründete Abweichungen, keine Fehler**. Der Abgleich kann daher nicht mehr leisten als:

- kein in der Wahrheit sichtbares Ereignis fehlt in der Verarbeitung (Vollständigkeit)
- kein verarbeitetes Ereignis ist ohne begründete Abweichung (Tombstone/Edit) zusätzlich vorhanden (Kein-Phantom)

Jede Implementierung, die mehr behauptet (Inhaltstreue, exakte Reihenfolge), übersteigt die Methode und ist als Spezifikationsverstoß zu behandeln.

## 2. Wahrheitsquelle je Ereignisart

| Ereignisart | GitHub-Referenz | Identitätsschlüssel |
|---|---|---|
| Issue erstellt/zugewiesen/gelabelt/geschlossen | `GET /repos/{owner}/{repo}/issues` + `since`-Filter bzw. Timeline-API `GET /repos/{owner}/{repo}/issues/{nr}/timeline` | `(repo, issue_number, event_art, akteur, zeitpunkt-toleranz)` |
| Issue-/PR-Kommentar | `GET /repos/{owner}/{repo}/issues/comments?since=…` bzw. `…/issues/{nr}/comments` | `(repo, comment_id)` — die Kommentar-ID ist stabil und im Webhook enthalten |
| Pull-Request-Ereignisse | `GET /repos/{owner}/{repo}/pulls` + zugehörige Timeline | analog Issues |
| Workflow-/Check-Ereignisse | Actions-API `GET /repos/{owner}/{repo}/actions/runs` | `(repo, run_id, status/ereignis)` |

Wahl der Endpunkte bei Implementierung begründen; REST reicht für den Identitätsabgleich, GraphQL ist nicht erforderlich.

## 3. Toleranzen

1. **Zeitversatz:** Ein Ereignis wird frühestens **24 h** nach seinem GitHub-Zeitpunkt abgeglichen (Annahme, an den serverseitigen Reconciliation-Takt angelehnt). Grund: Webhook-Zustellung, serverseitige Verarbeitung und API-Sichtbarkeit sind zeitversetzt; ein früherer Abgleich erzeugt nur Scheinabweichungen. Der Kanarien-Pfad (kurze Toleranz) ist davon ausdrücklich getrennt — er misst die frische Kette, dieser Abgleich die vollständige.
2. **Zeitstempel-Toleranz** je Ereignis bei der Identitätszuordnung: ± 5 Minuten (GitHub liefert Sekundenauflösung, Server-Zeit kann leicht driften).
3. **Tombstone-Toleranz:** Ein verarbeitetes Ereignis, dessen Kommentar bei GitHub nicht mehr existiert oder dessen Inhalt geändert wurde, ist eine begründete Abweichung, wenn seine Kommentar-ID in der Webhook-Historie belegt ist. Zählweise: `erwartet + tombstone-begründet = verarbeitet`.

## 4. Verfahren

1. Zeitfenster bestimmen (rolling, typisch: die letzten 24–48 h des Gatter-Betriebs, abzüglich der 24-h-Toleranz am Ende).
2. Wahrheitsseite: Alle Ereignisse der überwachten Arten im Fenster über die Endpunkte aus Abschnitt 2 erheben, in eine normalisierte Identitätsliste überführen (rate-limit-schonend, GitHub-Token des Nutzers).
3. Verarbeitungsseite: Dieselbe Identitätsliste aus dem eigenen durable gesicherten Bestand der neuen Anwendung (nicht aus Logs!) erheben.
4. Abgleich: Links-/Rechts-Differenz bilden. Jede Differenz ist entweder eine Tombstone-begründete Abweichung oder ein **Befund** (fehlendes Ereignis = Vollständigkeitsbruch = Gatter nicht bestanden; Phantom = Verarbeitungsfehler = Gatter nicht bestanden).
5. Ergebnis maschinell im Betriebstagebuch belegen: Zeitpunkt, Fenster, Zähler (erwartet/verarbeitet/tombstone/befund), Identitäten der Befunde.

## 5. Verhältnis zur serverseitigen Reconciliation

Der clientseitige Abgleich ist **komplementär** zum serverseitigen `GitHubWorkOrderReconciliationService`: Der Server gleicht seinen Auftragsbestand gegen GitHub ab (serverseitige Wahrheit), die neue Anwendung gleicht ihre **eigene Verarbeitung** gegen GitHub ab (Ende-zu-Ende-Sicht). Beide laufen unabhängig. Divergenzen zwischen beiden sind selbst ein Befund: Dann stimmt entweder die Server-Annahme über die Welt nicht, oder die Verarbeitungskette dazwischen verliert — beides ist wertvolle Diagnoseinformation, keine Redundanz.

## 6. Was dieser Abgleich NICHT ersetzt

- den Kanarien-Sondenpfad (kurzfristige Totalebenen-Überwachung, Stunden-Toleranz)
- die Dedupe-/Batching-Fachprüfungen der späteren Schichten (hier geht es nur um „gesehen oder nicht")
- Inhaltsprüfungen (ausdrücklich ausgeschlossen, siehe Abschnitt 1)
