# Detail-Bestandsaufnahme: Batch-Zustellung im Orchestrierungs-Host

Stand: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-7-batching` vor der Änderung. Reine Ist-Dokumentation mit Fundstellen.

## 1. Verfügbarkeitsgetriebener Auslöser im Pull

- `src/Softwareschmiede/Application/Services/ScmSmartWorkOrderPullService.cs`, Zeilen 306–323: Jeder smarte Arbeitsauftrag wird in einer `foreach`-Schleife einzeln reserviert und synchron über `SmartOrchestrationIngestionService.IngestAsync` durable ingestiert.
- Ebd., Zeilen 363–409: Nach `Completed`/`Failed` wird die Endmeldung an den Server übertragen; bei erfolgreicher, nicht policy-/schalterbedingt abgelehnter Aufnahme ruft der Dienst anschließend sofort `ProjectOrchestrationSessionManager.NotifyEventIngestedAsync(projectId, ct)` (Zeilen 394–399).
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs`, Zeilen 258–303: `NotifyEventIngestedAsync` prüft Modus und Projekt-Schalter, stellt über `TryEnsureHostForIngest` genau einen Host sicher und ruft unmittelbar `host.NotifyEventsAvailable()` (Zeile 302).
- Konsequenz: Die Benachrichtigung wartet nicht auf weitere Aufträge desselben Pull-Laufs. Der Host kann die erste Zustellung bereits vorbereiten und absenden, während der Pull-Dienst noch den zweiten Auftrag reserviert, ingestiert oder quittiert.

## 2. Batchbildung im Host

- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionHost.cs`, Zeilen 784–805: `DeliverPendingEventsAsync` stellt zuerst die Session sicher und ruft dann in einer inneren Schleife wiederholt `PrepareNextDeliveryAsync` auf; ein vorbereiteter Batch wird unmittelbar mit `DeliverBatchAsync` zugestellt.
- Ebd., Zeilen 909–939: `PrepareNextDeliveryAsync` prüft Pause und liefert zuerst einen etwaigen Benutzer-Zwischenprompt aus (`TryDeliverNextUserPromptAsync`). Zwischenprompts haben damit bereits heute Vorrang vor einem neuen Ereignisbatch, aber erst nach Ende eines etwaig laufenden Turns.
- Ebd., Zeilen 946–974: Projekt-Schalter und wirksames Orchestrierungsregelwerk werden je Zustellrunde erneut geprüft.
- Ebd., Zeilen 1032–1039: Ohne jede zeitliche Sammlung ruft der Host direkt `store.CreateDeliveryBatchAsync(...)` auf. Sobald auch nur ein Pending-Ereignis durable vorliegt, wird es damit zum Batch — im beschriebenen Normalfall ein Batch der Größe 1.
- `src/Softwareschmiede/Application/Services/ProjectOrchestrationEventStore.cs`, Zeilen 172–235: `CreateDeliveryBatchAsync` lädt Pending-Ereignisse strikt nach `LocalSequence`, begrenzt auf höchstens 32 Ereignisse und das übergebene Byte-Budget, markiert sie atomar als `Delivered` und vergibt eine Batch-ID. Ein einzelnes übergroßes erstes Ereignis bildet als definierte Ausnahme einen Eigenbatch.
- Ebd., Zeilen 63–65 und 77–98: Dedupe erfolgt bei der Ingestion über `(ProjectId, EventKey)`; die lokale Sequenz entsteht transaktional über `MAX(LocalSequence)+1`. Zeilen 101–118 schreiben zusätzlich die retentionfeste Verarbeitungsmarke.

## 3. Prompt-/Boundary-Vertrag

- `src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs`, Zeilen 280–353: `BuildBatchPrompt` erzeugt je Batch ein frisches kryptografisches Boundary-Paar (`BEGIN_UNTRUSTED_EVENT_DATA_…`/`END_…`), kodiert alle Ereignisse als JSON-Array und warnt ausdrücklich vor enthaltenen Anweisungen.
- Ebd., Zeilen 319–328: Der wirksame Orchestrationsregelwerktext wird vor den Ereignisdaten erneut verankert. Diese Platzierung ist seit Schritt 6 verbindlich und darf nicht verändert werden.
- Ebd., Zeilen 330–332: Der Prompt unterscheidet bereits sprachlich zwischen einem einzelnen Ereignis und mehreren gemeinsam eingetroffenen Ereignisdaten — die Batch-Prompt-Infrastruktur ist somit fachlich vorbereitet.

## 4. Interaktion mit Schritt 1 (Zwischenprompts)

- `ProjectOrchestrationSessionHost.cs`, Zeilen 930–935: Nach jedem quittierten Turn wird die FIFO der Benutzerprompts vor einem weiteren Ereignisbatch bewertet.
- `src/Softwareschmiede.Tests/Infrastructure/Orchestration/ProjectOrchestrationSessionHostTests.cs`, Zeilen 706–767: Der bestehende Test `Session_ShouldDeliverUserPrompts_AfterTurnEnd_InFifoAndPersistTranscript` belegt, dass Zwischenprompts einen laufenden Ereignis-Turn nicht unterbrechen, danach aber FIFO vor weiteren Ereignissen zugestellt werden.
- Für Schritt 7 folgt: Ein Sammelfenster darf nicht als blockierendes `Task.Delay` vor der nächsten Prüfung implementiert werden, ohne Zwischenprompt-Ankünfte erneut zu bewerten; sonst verletzt es genau diese Priorität.

## 5. Interaktion mit Schritt 4 (Host-Kontinuität/Watchdog)

- `src/Softwareschmiede/Application/Services/ProjectOrchestrationSessionManager.cs`, Zeilen 811–885: Der Watchdog führt je Takt einen pending-Rescan aus und prüft anschließend turn-blockierte Hosts.
- Ebd., Zeilen 888–934: Der harte Abbruch betrachtet ausschließlich `CurrentTurnElapsed` und `CurrentSessionEstablishmentElapsed` gegen das Doppelte der Turn-Frist. Ein Wartezustand außerhalb eines Turns und außerhalb der Session-Etablierung wird damit nicht als Blockade interpretiert.
- Ebd., Zeilen 936–1070: Die Eskalation dauerhaft erfolgloser Verarbeitung betrachtet fehlende/tote Hosts, offene Dauerfehler und Watchdog-Abbruchzähler. Ein lebender Host ohne Fehler im Ereignis-Sammelfenster ist nach dieser Logik nicht unhealthy.
- `ProjectOrchestrationSessionHost.cs`, Zeilen 603–608: Der Host nutzt bereits ein Weck-Semaphor mit periodischem Leerlaufintervall. Weckungen durch den Rescan sind daher ein etablierter, harmloser Mechanismus; ein korrekt implementiertes Sammelfenster darf dadurch höchstens neu bewertet, nicht verlängert oder abgebrochen werden.

## 6. Test- und Nachweislage vor Schritt 7

- `ProjectOrchestrationSessionHostTests.cs`, Zeilen 20–67: Mehrere bereits vor der Benachrichtigung ingestierte Ereignisse werden als ein gemeinsamer Batch-Prompt zugestellt. Das belegt die vorhandene technische Batchfähigkeit, aber nicht den Normalfall zeitlich gestaffelter Aufnahme.
- Ebd., Zeilen 69–101: Die Batchgrenzen 32/1 MiB und Sequenzauffüllung sind testbelegt.
- Ebd., Zeilen 635–675: Laufende Turns werden nicht unterbrochen; Folgeereignisse werden turn-sequenziert zugestellt.
- `src/Softwareschmiede.Tests/Application/Services/ProjectOrchestrationEventStoreTests.cs`: Store-seitige Dedupe-, Sequenz-, Budget- und Lifecycle-Eigenschaften sind separat testbelegt.
- `src/Softwareschmiede.Tests/Application/Services/OrchestrationPromptComposerTests.cs`: Boundary-/Injection-Verhalten und Regelwerk-Verankerung des Batch-Prompts sind separat testbelegt.
- Es fehlt vor Schritt 7 ein Test, der den tatsächlichen verfügbarkeitsgetriebenen Normalablauf (erstes Ereignis bereits in Zustellung, zweites kommt danach) reproduziert. Genau diese Lücke adressiert AK1.
