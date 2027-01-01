# Bestandsaufnahme – Abholung der Arbeitsaufträge und Integration in den Ereigniskern

Die Projektbestandsaufnahme liegt unter `docs/projects/task/issue-511-cb07db64f3514adeb2649e71d18e7e2e-ueberwachung-von-github-als-gi/inventory.md` und wurde vollständig berücksichtigt. Für diesen Schritt zentrale Befunde:

- Der generische Ereigniskern existiert in `src/Softwareschmiede/Application/Services/ScmEventStore.cs`, `ScmEventOrchestrator.cs`, `ScmEventValidationService.cs` und `ScmEventMonitoringService.cs`. Eingehende Ereignisse werden über `ScmEventStore.AcceptBatchAsync` zusammen mit Pull-Watermarks persistiert.
- Der Kern ist provider-neutral und verarbeitet ausschließlich `ScmEventObservation` aus `src/Softwareschmiede.Plugin.Contracts/Domain/ValueObjects/ScmEvents.cs`. Validierung, Aufgabenleases, Zustellung, Outbox und manuelle Klärung sind bereits vorhanden.
- `AcceptBatchAsync` ist auf vollständige Pull-Quellen zugeschnitten: Batch und Checkpoint werden gemeinsam geschrieben. Für servergepufferte Einzelereignisse ist daher ein ergänzender Eingang in denselben Store erforderlich, der keine Pull-Watermark verändert.
- Die serverseitigen Pull-Verträge liegen in `src/Softwareschmiede.StatusContracts/ScmWorkOrderPullContracts.cs` und enthalten bereits die typisierte generische `ScmEventObservation`.
- Die App besitzt mit `GitHubAppAdminClient`, `GitHubAppAdminService` und `RemoteStatusUrlParser` ein vorhandenes Muster für relay-token-authentifizierte HTTP-Aufrufe und URL-Ableitung aus der Remote-Status-Verbindung.
- `AppSettingService.GetOrCreateRemoteStatusInstanceIdAsync` liefert eine persistente Instanzkennung; das Relay-Token liegt im `ICredentialStore` unter `AppSettingService.RemoteStatusRelayTokenCredentialTarget`.
- `ScmEventTaskResolver` enthält die kanonische Auflösung/Anlage lokaler Aufgaben für Issue- und Pull-Request-Referenzen und muss wiederverwendet werden, damit kein paralleler fachlicher Verarbeitungsweg entsteht.
- `ScmRepositoryAliasKey` und `ScmPluginMatcher` erlauben die Zuordnung lokaler aktiver Projekt-Repositories zum Provider bzw. zum kanonischen `owner/name`-Alias.
- Die serverseitig erzeugte Beobachtung trägt als Viewer vorläufig die GitHub-App-Installationsidentität. Für die bestehende Trigger-/Akteursvalidierung muss die App die Beobachtung auf die lokal aufgelöste Repository-Sicht übertragen, ohne die pull-konsistente `EventKey`-Identität zu verändern.
- Multi-Instanz: Die serverseitige Reservierung ist führend. Eine Instanz, die einen Auftrag für ein lokal unbekanntes Repository gewinnt, darf ihn nicht als eigenen Fehler melden; sie muss die Reservierung wieder freigeben, damit eine zuständige Instanz gewinnen kann.
- Der Schritt enthält keine UI-Änderung; Reconciliation (Schritt 8) und Koexistenz/Modusauswahl (Schritt 9) sind ausdrücklich ausgenommen.

Detaildokument: `inventory/01-ereigniskern-und-pullintegration.md`.
