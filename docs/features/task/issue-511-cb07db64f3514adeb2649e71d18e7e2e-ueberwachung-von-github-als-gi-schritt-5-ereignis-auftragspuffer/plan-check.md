# Plan-Gegenprüfung

## Ergebnis

**Status:** Plan vollständig

## Abgleich Akzeptanzkriterien

| Akzeptanzkriterium | Umsetzung im Plan | Testnachweis im Plan | Status |
|--------------------|-------------------|----------------------|--------|
| Aus jedem validen `issues.opened`, `issue_comment.created` (Issues und PRs) und `pull_request.opened` entsteht genau ein persistenter SCM-Arbeitsauftrag `Pending` mit Mindestfeldern | Transaktionale Rohbeleg+Auftragsablage, unterstützte Transformer, Dedup über Delivery und fachlichen Schlüssel | `Store_ThreeSupportedEvents_CreatePendingWorkOrders`, Duplikattests | Abgedeckt |
| Ereignisdaten liegen im generischen SCM-Modell vor; kein GitHub-Payload für Weiterverarbeitung nötig | Direkte Wiederverwendung von `ScmEventObservation`, serialisiert als `EventJson` | `EventJson_RoundTripsGenericScmObservation` | Abgedeckt |
| Ereignisidentifikation konsistent zum Pull-Weg | Gleiche Node-Ids, Repository-Node-Id, ContentKind, Revision `CreatedAt`, exakter Body/SHA-256 und damit gleiche `ContentKey`/`EventKey`-Berechnung | Transformer-Tests mit unabhängig berechneten Pull-Schlüsseln | Abgedeckt |
| App-Installation ist Teil der Auftragsidentität; Verteilung je App-Instanz nachvollziehbar | `ProviderInstallationKey` aus Anbindung+Installation; keine instanzübergreifende Zusammenfassung | `Store_OverlappingRepositories_CreateSeparateInstallationKeys` | Abgedeckt |
| Aufträge überleben Neustart und funktionieren ohne verbundene Softwareschmiede | SQLite/EF-Persistenz; Pufferung erfolgt bereits im Webhook-Eingang | `WorkOrders_SurviveServerRestart` mit zwei Serverinstanzen | Abgedeckt |
| Status `Pending`/`Running`/`Completed`/`Failed`, Retry-Staffel, Maximalversuche, 30-Tage-Retention | `ScmWorkOrderStatus`, `ScmWorkOrderStore`, Hintergrund-Retention | Store-Tests für Reservierung, Retry/Failure und Retention | Abgedeckt |
| Auftragsmodell SCM-neutral; zweites SCM nur Auth/Empfang/Transformation | Neuer zentraler `Scm`-Bereich ohne GitHub-Abhängigkeit; GitHub-Transformation isoliert | `CentralWorkOrderModel_HasNoGitHubDependency` | Abgedeckt |

## E2E-Abdeckung

| Benutzerfluss / Akzeptanzkriterium | Geplanter E2E-Test | Status |
|------------------------------------|--------------------|--------|
| Kein Endanwender-UI-Fluss; externer Systemfluss Webhook→Persistenz | HTTP/SQLite-WebApplicationFactory-Tests für Happy Path, alle drei Typen, Neustart | Abgedeckt |
| Fehlende Voraussetzung/Mapping | `Store_MissingMapping_ReturnsServerErrorWithoutDurableEffect` | Abgedeckt |
| Wiederholung/Dedup | `Store_DuplicateDeliveryAndLogicalRedelivery_DoNotDuplicateWorkOrder` | Abgedeckt |

## Hinweise

Die Planung enthält einen vollständigen Happy Path vom externen signierten Webhook bis zur persistenten Wirkung, benennt fehlende Mapping-Zustände samt Wiederaufnahme über 5xx/Neuzustellung und dokumentiert die beiden konservativen Implementierungsannahmen (`MaxAttempts=8`, Retention der Endstatusaufträge nach 30 Tagen). Eine UI-Abnahme und Screenshots sind nicht erforderlich, weil keine UI berührt wird.
