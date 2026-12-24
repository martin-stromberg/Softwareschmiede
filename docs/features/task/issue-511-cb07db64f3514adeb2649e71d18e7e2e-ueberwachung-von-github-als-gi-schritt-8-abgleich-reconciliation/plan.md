# Umsetzungsplan – Start- und periodischer Abgleich sowie Reconciliation

## Zielbild

1. **Clientseitiger Pufferabgleich:** Der bereits implementierte `ScmWorkOrderPullService` bleibt der einzige clientseitige Abholweg. Seine Startausführung nach dem Startup-Gate, der 60-s-Periodikabruf und die Wiederaufnahme abgelaufener Server-Leases werden durch gezielte Tests/Abnahme explizit abgesichert; keine zweite Pipeline und keine Modusauswahl.
2. **Primärer Server-Reconciliation-Weg:** Die vorhandene 5xx-Antwortsemantik bei unterstützten, aber nicht durable verarbeitbaren Deliveries bleibt unverändert. GitHub-Wiederzustellungen treffen nach Installationssynchronisation erneut ein und werden über Delivery- und Auftragsdeduplizierung idempotent verarbeitet. Dieser Weg wird dokumentiert und durch Tests der vorhandenen Semantik abgesichert.
3. **Ergänzender API-Abgleich:** Der periodische Installationsabgleich wird um eine Aktivitäts-Reconciliation erweitert. Pro vollständig synchronisierter Installation/Repository werden `issues.opened`, `pull_request.opened` und `issue_comment.created` über die GitHub-App-API gelesen, als webhook-äquivalente Rohpayloads durch denselben `GitHubWebhookEventTransformer` geführt und als deduplizierte `ScmWorkOrder` eingestellt.
4. **Persistenter Fortschritt:** Ein eigener Reconciliation-Checkpoint je Anbindung/Installation/Repository verhindert sowohl Vollscans der Historie als auch dauerhafte Lücken. Der erste Scan startet konservativ am serverseitigen Erkennungszeitpunkt der Repository-Zuordnung; der Fortschritt wird erst nach vollständig erfolgreichem Repository-Scan vorgesetzt. Ein kleiner Überlappungspuffer plus eindeutiger `DeduplicationKey` fängt Renngrenzen ab.
5. **Fehlerisolierung:** Fehler eines Repositories oder einer Anbindung werden protokolliert und verhindern weder andere Repositories noch den normalen Installationsabgleich. Der betroffene Checkpoint bleibt zurück, sodass der nächste Zyklus dieselbe Aktivität erneut prüft.

## Geplante Änderungen

- StatusServer: Aktivitätsabrufe im GitHub-API-Client, webhook-äquivalente Payloadkonstruktion, Reconciliation-Service, persistente Checkpoints, idempotente Auftragsablage im `ScmWorkOrderStore`, Integration in den vorhandenen 6h-Hintergrunddienst.
- Softwareschmiede: keine produktive Parallelimplementierung; nur Tests/Dokumentation des bestehenden Start-/Periodikverhaltens, sofern Lücken sichtbar werden.
- Dokumentation der zweigleisigen Reconciliation und ihrer Grenzen (At-least-once-Transport, deduplizierte Auftrags-/Ereignisidentität).

## Nutzervorbehalte / konservative Annahmen

- Keine neue Nutzerentscheidung wird getroffen. Die im Projektplan bereits bestätigte zweigleisige Reconciliation wird umgesetzt.
- Konservative Annahme: Der API-Ergänzungsabgleich arbeitet im vorhandenen 6h-Korrektivrhythmus; ein kürzerer separater Rhythmus ist nicht gefordert und würde die GitHub-API zusätzlich belasten.
- Konservative Annahme: Für die erste Reconciliation einer bestehenden Repository-Zuordnung gilt deren serverseitiger Erkennungszeitpunkt als fachlich relevanter Startpunkt; ältere Aktivität gehört nicht zum Ausfallzeitraum dieses Systems.
- Die GitHub-REST-API liefert bei nachträglich bearbeiteten Texten den aktuellen Text. Der Primärweg bleibt deshalb die originalgetreue GitHub-Wiederzustellung; der API-Abgleich ist das ergänzende Korrektiv. Die Dedup-Garantie gilt für identische beobachtete Versionen über denselben EventKey.
