# Dokumentationsnachweis – Schritt 8

## Anwender-/Betreiberdokumentation

- `docs/help/status-webseite/beschreibung.md` — zweigleisige Reconciliation, Startabgleich und vollständige Pufferübernahme beschrieben.
- `docs/help/status-webseite/ablauf-technisch.md` — technischer Ablauf von GitHub-Redelivery, API-Scan, Checkpoints, `EventVersionKey`-Deduplizierung und clientseitiger Drain-Schleife.
- `docs/help/status-webseite/architektur.md` — neue Reconciliation-Komponenten, Checkpoint-Persistenz und Zusammenwirken mit Transformer/Store beschrieben.
- `docs/help/status-webseite/business-rules.md` — Regeln der primären Wiederzustellung, ergänzenden API-Reconciliation und vollständigen Client-Übernahme dokumentiert.
- `docs/help/plugins/github-ereignisse/beschreibung.md`, `ablauf-technisch.md`, `business-rules.md` — serverseitige GitHub-App-Reconciliation und Bezug zum gemeinsamen SCM-Ereigniskern ergänzt.
- `docs/help/einstellungen/remote-uebersicht.md` wurde nicht erneut erweitert, weil der Pull-Client dort bereits aus Schritt 7 beschrieben ist; die neuen Schritt-8-Details stehen in den genannten Status-/Plugin-Seiten.

## Projekt-/Betriebsdokumentation

- `README.md` — App- und Server-Fähigkeiten um Startabgleich, vollständige Pufferübernahme und Reconciliation ergänzt.
- `server/README.md` — Betreiberhinweis zur Aktivitäts-Reconciliation und zum Verhältnis von GitHub-Wiederzustellung/API-Korrektiv ergänzt.
- `docs/RELEASE_NOTES.md` — englische und deutsche Neuerung ergänzt.
- `changes.log` — Feature-Eintrag für Schritt 8 vorangestellt.

## Konsistenzprüfung

Die dokumentierten Begriffe entsprechen der Implementierung: `GitHubWorkOrderReconciliationService`, `GitHubReconciliationApiClient`, `GitHubReconciliationCheckpointStore`, `GitHubReconciliationCheckpoints`, `EventVersionKey`, `TryAddPendingIfAbsentAsync` und `ScmWorkOrderPullService`. Es wurde bewusst keine neue Benutzeraktion oder Modusauswahl dokumentiert, weil Schritt 8 ohne UI-Erweiterung automatisch wirkt.
