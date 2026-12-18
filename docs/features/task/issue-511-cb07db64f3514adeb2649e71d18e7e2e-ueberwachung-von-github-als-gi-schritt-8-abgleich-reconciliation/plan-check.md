# Planprüfung – Schritt 8

## Prüfung gegen die Kundenanforderung

| Anforderung | Umsetzung im Plan | Bewertung |
|---|---|---|
| Softwareschmiede übernimmt beim Start und periodisch alle gepufferten Aufträge | Der vorhandene `ScmWorkOrderPullService` bleibt der einzige Pull-Weg; Startlauf und Lease-Wiederaufnahme werden testnachgewiesen. Ergänzend wurde der Lauf so erweitert, dass er den sichtbaren Puffer batchweise vollständig leert statt nach einer zehnerseitigen Teilmenge zu stoppen. | erfüllt |
| Keine Doppelbearbeitung über mehrere Instanzen oder Wege | Server: atomare Claims/Leases, eindeutiger `DeduplicationKey`, neuer eindeutiger `EventVersionKey`, idempotentes `TryAddPendingIfAbsentAsync`; Client: EventKey-Deduplizierung im bestehenden Ereigniskern. | erfüllt |
| Nach einem Serverausfall werden verpasste Ereignisse über GitHub-Wiederzustellung nachgeholt | Die 5xx-Semantik aus Schritt 3 bleibt primärer Weg und wird dokumentiert; keine Quittierung vor durable Verarbeitung. | erfüllt |
| Ergänzende API-Reconciliation über die GitHub-App-API | Der periodische Installationsabgleich führt nach erfolgreicher Synchronisation die Aktivitäts-Reconciliation aus; API-Rohdaten werden webhook-äquivalent durch denselben Transformer geführt. | erfüllt |
| Der Reconciliation-Mechanismus ist dokumentiert | Status-Webseiten-, Plugin-, Server- und Release-Dokumentation werden angepasst. | erfüllt |

## Risiken und Abgrenzungen

- Der API-Abgleich kann nur den aktuellen Remote-Text liefern. Bei einem zwischenzeitlich bearbeiteten Text ist daher die originalgetreue GitHub-Wiederzustellung fachlich vorzuziehen; der API-Weg bleibt Korrektiv. Durch `LastEditedAt = null` des Creation-Event-Transformers ist die Revision der Erstellungszeitpunkt, während der neue body-unabhängige `EventVersionKey` dieselbe Erstellungsidentität trotz verändertem Text dedupliziert.
- Der erste Scan beginnt am serverseitigen Erkennungszeitpunkt der Repository-Zuordnung. Das vermeidet unbeschränkte Historienscans und entspricht der Zweckbestimmung „ab bekannter Installation". Bereits vorher verpasste historische Ereignisse sind nicht Ziel dieses Korrektivs.
- Scanfenster überlappen fünf Minuten; die dadurch entstehenden Wiederholungen sind bewusst und werden idempotent dedupliziert.
- Es werden nur die drei bereits freigegebenen Erstellungsereignisse reconciliiert. Bearbeitungen und sonstige GitHub-Ereignisse gehören nicht zum Projektumfang.

## Nutzerfragen

Keine offenen Nutzerfragen. Die im Projektplan als verbindlich beschriebenen Entscheidungen (GitHub-Wiederzustellung primär, API-Abgleich ergänzend, keine neue Modusauswahl) wurden ohne zusätzliche Rückfrage umgesetzt.

**Ergebnis:** Der Plan deckt die verbindliche Anforderung vollständig ab; keine Änderung am Zielbild erforderlich.
