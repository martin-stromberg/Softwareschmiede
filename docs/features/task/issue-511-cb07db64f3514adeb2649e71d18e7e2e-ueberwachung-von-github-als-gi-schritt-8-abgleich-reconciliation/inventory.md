# Bestandsaufnahme – Start- und periodischer Abgleich sowie Reconciliation

Die Projektbestandsaufnahme unter `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/inventory.md` und die Abnahmen der Schritte 1–7 wurden berücksichtigt. Zentrale Ausgangslage:

- `ScmWorkOrderPullService` ist bereits ein `PeriodicBackgroundService`; dessen Schleife führt `RunOnceAsync` vor dem ersten Intervall-Delay aus. Nach der Migration öffnet `ScmEventStartupGate` den Startlauf. Damit existiert der clientseitige Start- und 60-s-Periodikabgleich des Auftragspuffers grundsätzlich bereits aus Schritt 7.
- Der Server puffert Aufträge persistent. `ScmWorkOrderStore.ListAvailableAsync` liefert sowohl fällige `Pending`-Aufträge als auch `Running`-Aufträge mit fehlender oder abgelaufener Lease; `TryReserveAsync` kann solche Leases atomar übernehmen.
- Der Server nimmt Webhooks durable entgegen und beantwortet Transformations-/Zuordnungsfehler bewusst mit 5xx. Nach der verbindlichen Projektvorgabe ist die GitHub-Wiederzustellung dieser Deliveries der primäre Reconciliation-Weg.
- Der 6-Stunden-Hintergrunddienst `GitHubAppInstallationSyncBackgroundService` ruft bereits den wiederverwendbaren `GitHubAppInstallationSyncService`. Dieser listet Installationen und Repositories über die GitHub-App-API und führt den persistenten Installationsbestand nach. Er erzeugt aber noch keine fehlenden SCM-Arbeitsaufträge aus repository-bezogener Aktivität.
- `GitHubWebhookEventTransformer` bildet die drei freigegebenen Ereignisse deterministisch auf `ScmEventObservation` ab. Die Webhook-/Auftrags-Deduplizierung nutzt `ProviderInstallationKey + EventKey` (`DeduplicationKey`); die App dedupliziert zusätzlich im Ereigniskern über `EventKey`.
- Für die API-Reconciliation ist entscheidend, exakt denselben Transformer und denselben Auftrags-Deduplizierungspfad wiederzuverwenden. Ein paralleles GitHub-spezifisches Verarbeitungsmodell oder direktes Auftragsmodell wäre eine Schattenpipeline.
- Der Installations-API-Client kann App-JWT und Installations-Token erzeugen und paginiert bereits. Er kennt aber bislang keine repository-bezogenen Aktivitätsabrufe.
- Es gibt noch keinen persistenten Reconciliation-Fortschritt je Installation/Repository. Ohne ihn müsste entweder unnötig die komplette Repository-Historie gelesen werden oder ein fester Lookback würde längere Serverausfälle verfehlen.
- Koexistenz und Modusauswahl sind ausdrücklich Schritt 9 und bleiben unangetastet.
