# Plan-Review — Schritt 9: Koexistenz & Modusauswahl

## Prüfung des Plans gegen requirement.md

| Anforderung | Planabdeckung | Umsetzung |
|---|---|---|
| Einmal-Verarbeitung doppelt eingehender Ereignisse („zuerst gewinnt", ohne Führungsweg) | EventKey über Beobachtungsinhalt, Unique-Index, Rennfall-Behandlung in `ScmEventStore` | Erfüllt — `AcceptPushedObservationAsync` fängt SQLite-Constraint-Verletzung (Fehler 19) ab und löst das bestehende Ereignis auf; Tests belegen Gleichwertigkeit beider Einfügereihenfolgen und den Rennfall. |
| Persistente Moduswahl in den Einstellungen | `ScmObservationMode`-Enum + `AppSettingService` int-enum-Pattern + UI-Auswahl | Erfüllt — Auswahl in Einstellungen → Automatisierung → Remote-Übersicht, gespeichert als int, Standard „Bisheriger Abruf". |
| Inbox-Polling nur bei bestätigt vollständigem Setup abschalten | `ScmObservationModeService.IsInboxPullReplacedAsync` prüft Modus UND `GitHubAppAdminConnectionsStatus.IsComplete` je Zyklus frisch | Erfüllt — bei Fehlschlag/Nicht-erreichbarkeit/unvollständig bleibt der Abruf aktiv (konservativ). |
| Kein Ereignisverlust | Konservative Fallback-Entscheidung je Zyklus; Pufferung serverseitig; Dedup ohne Führungsweg | Erfüllt. |
| Keyword-Auslösung unverändert in beiden Modi | Beide Wege speisen denselben `ScmEventStore`/Orchestrator; Trigger-Prüfung liegt nach der Aufnahme | Erfüllt — kein Eingriff in die Triggerlogik. |
| Dokumentierte Übergangsregel | Hilfetexte + Doku-Abschnitte | Erfüllt (ablauf-anwender.md, ablauf-technisch.md, remote-uebersicht.md). |

## Abweichungen vom Plan

- SQLite-Fehlercode wird als Literal `19` statt einer nicht existierenden Konstante geprüft (Korrektur während Implementierung).
- `db.ChangeTracker.Clear()` vor der Auflösung des bestehenden Ereignisses, damit der hängende fehlgeschlagene Insert die zweite Abfrage nicht verfälscht.

## Bewertung

Plan ist vollständig und korrekt umgesetzt; keine offenen Planlücken.
