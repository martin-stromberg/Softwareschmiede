# Code-Review — Schritt 3: Serverseitiger Ereignisausbau II

## Review-Schwerpunkte

- Webhook-Äquivalenz und Dedup-Sicherheit der rekonstruierten Reconciliation-Payloads
- Vollständigkeit der Zustandsübergänge je Ressourcenart
- Atomarität und Neustartfestigkeit der SQLite-Sequenzvergabe
- Authoritative Token-/Consumer-Trennung und informationsarme Behandlung fremder Aufträge
- Mischstand alter Apps und alter Server-Antworten
- Schutz von Tokens, GitHub-App-Credentials und Installations-Zugriffstokens
- Pagination-, Rate-Limit- und Checkpoint-Verhalten bei Teilfehlern

## Gefundene und vor Abschluss behobene Punkte

1. **Reale Pull-Request-Review-Payloads ohne `created_at`/`updated_at`:** Der gemeinsame Texttransformator verlangte bisher immer beide Zeitfelder. Der GitHub-Vertrag von Reviews trägt dagegen verlässlich `submitted_at`; ohne Korrektur wären echte Review-Webhooks und ihre API-Rekonstruktionen an derselben Stelle fehlgeschlagen. `GitHubWebhookEventTransformer` nutzt jetzt `created_at`, falls vorhanden, sonst `submitted_at` als Erstellungszeitpunkt und `updated_at`, falls vorhanden, sonst denselben Zeitpunkt als Revision (Zeilen 425–429). Der bestehende Vertragsdatensatz wurde entsprechend realistisch ohne die beiden nicht vertraglichen Felder angepasst.
2. **Fehlende direkte Webhook/Reconciliation-Dedup-Probe für Zustandsübergänge:** Die Erstellungsereignis-Dedup war bereits belegt, ein bereits webhookseitig verarbeiteter `issues.closed`-Übergang aber nicht explizit. `WebhookDeliveredStateTransitionIsNotDuplicatedByReconciliation` wurde ergänzt und belegt, dass die API-Rekonstruktion denselben EventKey trifft und der Webhook-Auftrag die einzige Verarbeitungseinheit bleibt.
3. **Review-Kommentarformen in der Reconciliation nicht ausreichend nachgewiesen:** Der Testbestand deckte Conversation-Kommentare, aber nicht die beiden anderen verbindlichen Pull-Request-Kommentarformen ab. Der hermetische API-Test erzeugt jetzt zusätzlich einen Inline-Review-Kommentar und ein eingereichtes Review mit Body und prüft `reviewComment`/`review`, Inhaltsart, Referenz und Review-Zeitpunkt.
4. **Fehlender Nachweis der Sequenzspiegelung im normalisierten Ereignis:** Die Endpointtests prüfen jetzt sowohl positive Work-Order-Sequenzen als auch die Identität von `ScmWorkOrderDto.ServerSequence` und `NormalizedEvent.ServerSequence` für reale Webhook-Aufträge.
5. **Dokumentationsinkonsistenzen:** Der Plan enthielt zunächst noch den verworfenen Endpunkt `/issues/events` und einen abweichenden HTTP-Status 403 für Token-Mismatch; die Admin-API-Tabelle nannte `consumerKind` nicht. Plan und Hilfe wurden auf die tatsächlich umgesetzte Timeline-/400er-Semantik sowie das Formularfeld präzisiert.
6. **Endzustands-Kontamination wiederholter Schließübergänge:** Bei close/reopen/close-Verläufen hätte die ursprüngliche Normierung nur des `updated_at`-Feldes frühere Schließübergänge mit dem späteren Endzustand der API-Ressource verschnitten. Dadurch wären frühere ungemergte PR-Closes kollidiert beziehungsweise bei einem späteren Merge falsch als merged interpretiert worden; bei Issues hätte der aktuelle `state_reason` frühere Übergänge umgedeutet. `GitHubReconciliationApiClient` normiert für `closed`-Kandidaten jetzt auch `state`, `closed_at`, die PR-Merge-Diskriminatoren (`merged`, `merged_at`, `merge_commit_sha`) und den Issue-`state_reason` übergangsspezifisch aus der Timeline. Die Regressionstests `RepeatedUnmergedPullRequestClosesKeepTheirOwnTimelineOccurrence` und `RepeatedIssueClosesKeepTheirOwnStateReason` schlugen vor der Korrektur rot fehl und sind jetzt grün.

## Verbleibende, bewusst akzeptierte Entscheidungen

- Die Workflow-Run-Reconciliation paginiert bewusst vollständig statt nach `created_at` abzubrechen. Das ist teurer, aber erforderlich für die verlangte Verlustfreiheit bei beliebig spät fehlschlagenden Runs; Rate-Limits sind kontrollierte Scanfehler ohne Checkpoint-Fortschritt.
- Dependabot-Alerts werden vollständig gelesen und lokal nach ihren konkreten Zeitfeldern gefiltert. Die REST-API liefert keine vollständige Aktionshistorie; Wiedereröffnungen sind deshalb die dokumentierte konservative `auto_reopened`-Rekonstruktion.
- Reviews werden für im Scanfenster aktualisierte Pull Requests gelesen. Diese Annahme nutzt GitHubs updated-at-Sicht der Pull-Request-Ressource und ist in der Ressourcensemantik dokumentiert; ein vollständiger Review-Scan aller historischen PRs wäre unverhältnismäßig und ist nicht Teil von v1.
- Bei Kandidatenfehlern kann ein Repository-Scan bereits einzelne Aufträge durable erzeugt haben, ohne den Checkpoint fortzuschreiben. Das ist sicher: Der nächste Scan wiederholt den Bereich vollständig und Dedup-/Unique-Grenzen verhindern Doppelverarbeitung.
- Sequenzen können Lücken haben, wenn eine gleichzeitige Auftragsanlage an der Unique-Grenze verliert oder eine Transaktion abgebrochen wird. Die Anforderung verlangt Monotonie und Eindeutigkeit, keine lückenlose Zählung.
- `ServerSequence` ist im Pull-DTO als numerischer Wert mit additivem Standard `0` modelliert. Neue Server senden ausschließlich positive Werte; `0` kann daher bei Antworten alter Server als fehlende Fähigkeit gelesen werden, ohne die alte JSON-Form zu brechen.
- Die Sequenz wird in Schritt 3 noch nicht appseitig ausgewertet. Sie ist bewusst nur die serverseitige Transport-/Moduswechsel-Marke für die späteren Schritte 4 und 7.

## Sicherheitsbewertung

- Relay-Token werden weiterhin ausschließlich als SHA-256-Hash gespeichert; die neue Consumer-Art verändert weder Klartextspeicherung noch Einmalanzeige.
- Die clientseitige `consumerKind`-Deklaration ist nur eine Vertragsprüfung, niemals die Autorisierungsquelle. Die wirksame Art stammt ausschließlich aus dem persistenten Token; Token-Mismatch wird abgelehnt und fremde Auftrags-Ids bleiben als 404 unsichtbar.
- GitHub-Installations-Zugriffstokens werden nur im Authorization-Header verwendet und nicht persistiert oder in Fehlermeldungen ausgegeben. Fehler enthalten Pfade und HTTP-Status, aber keine Credentials.
- Reconciliation-Fehler werden repository-bezogen isoliert und credentialfrei protokolliert; ein Repository blockiert nicht den Checkpoint der übrigen Repositories.
- Die Admin-Auswahl akzeptiert ausschließlich definierte Enum-Werte; die HTML-Ausgabe nutzt die bestehende Escaping-Infrastruktur.

## Ergebnis

Bestanden ohne offene Code-Review-Mängel für den Umfang von Schritt 3.
