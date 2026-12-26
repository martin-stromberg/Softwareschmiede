# Umsetzungsplan: Chatartige Warteschlangen für Zwischenprompts und vorgehaltene Ereignisse

## Übersicht

Der Projektchat wird um einen echten, kombinierten Warteschlangenbereich unmittelbar oberhalb der Eingabezeile erweitert. Dafür werden eine atomare Pending-only-Löschung für Zwischenprompts, eine lesende Ereigniswarteschlangenabfrage, typsichere Anzeigeitems und eine optionale Einschubfläche im gemeinsamen Chat-Control ergänzt. Zustellung, Batching, Dedupe, FIFO und Recovery bleiben unverändert.

## Designentscheidungen

| Komponente / Bereich | Gewählter Ansatz | Begründung |
|----------------------|-----------------|------------|
| Löschung wartender Prompts | Physische, atomare Pending-only-Löschung per statusbedingtem `ExecuteDeleteAsync` | Kein Schema-/Enum-Umbau nötig; SQLite serialisiert Schreiber. Gewinnt die Löschung, fehlt der Datensatz beim Host-`SaveChanges`, noch bevor gesendet wird. Gewinnt der Host, ist der Stand bereits `Processing` und die UI meldet ehrlich „nicht mehr löschbar“. |
| Ereignisabfrage | Rein lesende `ListQueueVisibleAsync` im `ProjectOrchestrationEventStore` | Der Store besitzt die Statussemantik; die Abfrage verändert den Batch-Lifecycle nicht und liefert nur `Pending`, `Delivered`, `Processing`. |
| Platzierung der Warteschlange | Optionales `PreInputContent` im generischen `AcpSessionControl` | Dadurch liegt die Warteschlange wirklich unmittelbar oberhalb der Eingabe, ohne das gemeinsame Control projekt-spezifisch zu machen. Aufgaben-Chats bleiben unverändert, weil kein Inhalt gesetzt wird. |
| Datenhaltung der Anzeige | `QueueItems` im `ProjectOrchestrationChatViewModel`; fachliche Löschaktion als injizierter Callback aus `ProjectDetailViewModel` | Der Bereich gehört visuell zum Chat; die fachliche Persistenz bleibt im Projekt-/Service-Layer. |
| Eintragsdesign | Kompakte chatartige Karten nach Aufgaben-Chat-Referenz; Rahmen nutzt vorhandene Stitch-/DynamicResource-Brushes | Erfüllt die Designfestlegung ohne eigenen Stitch-Entwurf für Einträge. |

## Programmabläufe

### Zwischenprompt sichtbar einreihen

1. Die Anwenderin sendet im Projektchat; `ProjectOrchestrationChatViewModel.SendPromptAsync` ruft wie bisher ausschließlich den injizierten durable FIFO-Pfad.
2. `ProjectOrchestrationUserPromptService.EnqueueAsync` speichert den Prompt durable als `Pending` und weckt den Host.
3. `ProjectDetailViewModel.LoadOrchestrationDataAsync` lädt Prompts und sichtbare Ereignisse; `ProjectOrchestrationChatViewModel.UpdateQueue` synchronisiert `QueueItems` positionsstabil.
4. Der wartende Prompt ist unmittelbar als chatartiger Eintrag oberhalb des Eingabefelds sichtbar. Läuft ein Turn, bleibt er `wartend`; der Host liefert ihn erst nach Turn-Ende zu.

Beteiligte Klassen: `ProjectOrchestrationChatViewModel`, `ProjectDetailViewModel`, `ProjectOrchestrationUserPromptService`, `ProjectOrchestrationSessionHost`.

### Wartenden Zwischenprompt löschen

1. Der Löschbutton ist nur bei `Pending`-Prompts sichtbar.
2. `ProjectOrchestrationChatViewModel.DeletePromptCommand` ruft den injizierten Projekt-Callback.
3. `ProjectOrchestrationUserPromptService.DeletePendingAsync` löscht atomar nur, wenn Projekt, Prompt-ID und Status `Pending` zusammenpassen.
4. Bei Erfolg verschwindet der Eintrag durable; eine spätere Zustellung ist ausgeschlossen. Bei `false` wurde die Zustellung bereits begonnen oder abgeschlossen; die UI aktualisiert sich und meldet den Wettlauf ehrlich.

Beteiligte Klassen: `ProjectOrchestrationChatViewModel`, `ProjectDetailViewModel`, `ProjectOrchestrationUserPromptService`, `ProjectOrchestrationSessionHost`.

### Ereigniswarteschlange anzeigen

1. `ProjectOrchestrationEventStore.ListQueueVisibleAsync` liest `Pending`-, `Delivered`- und `Processing`-Ereignisse eines Projekts.
2. `UpdateQueue` ordnet aktuell aktive Einträge vor wartenden Einträgen; wartende Prompts folgen ihrer FIFO, wartende Ereignisse ihrer lokalen Sequenz.
3. `OrchestrationQueueDisplayItem.FromEvent` erzeugt den sichtbaren Text ausschließlich mit `ProjectOrchestrationEventTranscriptCurator.Curate`.
4. `Completed`-Ereignisse verschwinden aus der Warteschlange; ihre kuratierten `event`-Zeilen bleiben im Gesprächsstrom nachvollziehbar.

Beteiligte Klassen: `ProjectOrchestrationEventStore`, `ProjectOrchestrationChatViewModel`, `ProjectOrchestrationEventTranscriptCurator`, `ProjectDetailViewModel`.

### Turn-Stall-Sichtbarkeit

1. Der bereits vorhandene strukturierte Fakt `ProjectOrchestrationInsight.IsTurnInProgress` bleibt die Arbeitsanzeige des Chats.
2. Ein hängender Turn hinterlässt zusätzlich einen dauerhaft sichtbaren `in Zustellung`/`in Verarbeitung`-Warteschlangeneintrag des aktuellen Prompts oder Batch-Ereignisses.
3. Der Abschlussbericht dokumentiert diese Bewertung zu Issue #603; kein neuer Stall-Detektor und keine Heuristik werden in diesem Schritt ergänzt.

## Neue Klassen

| Klasse | Typ | Zweck |
|--------|-----|-------|
| `OrchestrationQueueEntryKind` | Enum | Unterscheidet Zwischenprompt- und Ereigniseintrag für Darstellung/Tests. |
| `OrchestrationQueueDisplayItem` | Datenmodell/Record | Typsicheres geheimnisfreies Anzeigeitem mit Kind, Status, Zeit, Text, Fehlerhinweis und Löschfähigkeit. |

## Änderungen an bestehenden Klassen

### `ProjectOrchestrationUserPromptService` (Service)

- **Neue Methoden:** `DeletePendingAsync(projectId, promptId, ct)` — atomare Pending-only-Löschung; Rückgabe `true` bei gelöschtem Datensatz, sonst `false`.

### `ProjectOrchestrationEventStore` (Service)

- **Neue Methoden:** `ListQueueVisibleAsync(projectId, maxCount, ct)` — rein lesende Status-/Sequenzabfrage sichtbarer Warteschlangenereignisse.

### `ProjectOrchestrationChatViewModel` (ViewModel)

- **Neue Eigenschaften:** `QueueItems`, `HasQueueItems`, `DeletePromptCommand`.
- **Neue Methoden:** `UpdateQueue(userPrompts, events)` — filtert Endzustände, erzeugt sortierte Anzeigeitems und synchronisiert positionsstabil.
- **Geänderte Konstruktion:** optionaler Löschcallback; bestehender Enqueue- und Dispatcher-Vertrag bleibt kompatibel.

### `ProjectDetailViewModel` (ViewModel)

- **Geänderte Methoden:** `LoadOrchestrationDataAsync` lädt zusätzlich sichtbare Ereignisse und übergibt beide durable Quellen an `OrchestrationChat.UpdateQueue`; bei ausgeblendeter Orchestrierung wird auch die Queue geleert.
- **Neue Methoden:** `DeleteIntermediatePromptAsync` — ruft den Service, meldet Erfolg oder Wettlauf ehrlich und aktualisiert die Ansicht.
- **Entfernte/ersetzte Anzeige:** `OrchestrationUserPromptItems` wird durch die kombinierte Queue des Chatmodells ersetzt.

### `AcpSessionControl` (Control)

- **Neue DependencyProperty:** `PreInputContent` — optionaler Inhalt unmittelbar oberhalb von Arbeitsindikator und Eingabezeile; ohne Inhalt keine sichtbare Änderung im Aufgaben-Chat.

### `ProjectDetailView.xaml` (View)

- Der bisherige untere Zwischenprompt-Verlauf wird entfernt und durch den Warteschlangeninhalt im `PreInputContent` des Projektchats ersetzt.
- Einträge erhalten Kind-/Statusbadge, Zeitzeile, umbrechenden Text, optionalen Fehlerhinweis und kontextuellen Löschbutton.
- Alle Farben bleiben DynamicResource-Brushes; alle neuen Texte kommen aus resx.

## Datenbankmigrationen

Keine. Die Pending-only-Löschung benötigt kein neues Feld und keinen neuen Enum-Wert; sie ist bewusst physisch, weil ein gelöschter wartender Prompt keinen späteren Zustell- oder Verlaufsanspruch hat.

## Validierungsregeln

| Feld / Objekt | Regel | Fehlerfall |
|---------------|-------|------------|
| Prompt-Löschung | Nur exakt passender `ProjectId`/`Id`-Datensatz im Status `Pending` | Kein Löschvorgang; UI meldet, dass die Zustellung bereits begonnen oder abgeschlossen ist. |
| Ereignisanzeige | Nur kuratierte Zeile aus `ProjectOrchestrationEventTranscriptCurator` | Kein Fallback auf `RawPayload`, vollständige Normalpayload oder Batchprompt. |
| Eingabeaufnahme | Bestehende 64-KiB-/Leer-Validierung unverändert | Fehlertext bleibt sichtbar; Eingabetext bleibt erhalten. |

## Konfigurationsänderungen

Keine.

## Seiteneffekte und Risiken

- **Gemeinsames Chat-Control:** `PreInputContent` ist optional und muss ohne Inhalt vollständig neutral bleiben, damit Aufgaben-Chats nicht verändert werden.
- **Parallelarbeit Schritt 16:** Die XAML-Änderung wird auf den Chat-/Warteschlangenblock begrenzt; Audit-XAML bleibt unberührt.
- **Listenaktualisierung:** Der 2-Sekunden-Refresh bleibt bestehen; positionsstabile Synchronisation verhindert Scroll-/Selektionssprünge.
- **Race beim Löschen:** Die UI zeigt bei verlorenem Wettlauf keinen falschen Erfolg, sondern aktualisiert den echten Status.
- **Darstellungslänge:** Prompttexte können lang sein; umbrechende Darstellung und begrenzte Queue-Höhe verhindern Layoutbruch.

## Umsetzungsreihenfolge

1. **Service-Löschung und Ereignisabfrage**
   - Voraussetzungen: keine neuen Pakete; vorhandene EF-Core-/SQLite-Infrastruktur.
   - Beschreibung: `DeletePendingAsync` und `ListQueueVisibleAsync` inklusive Integrations-/Unit-Tests ergänzen.
2. **Anzeigeitems und Chatmodell-Queue**
   - Voraussetzungen: Schritt 1 fachlich verfügbar; vorhandene `DisplayListSync`-Hilfe.
   - Beschreibung: `OrchestrationQueueDisplayItem`, Queue-Sammlung, Sortierung, Filter, Löschcommand und Unit-Tests ergänzen.
3. **UI-Einbettung und Lokalisierung**
   - Voraussetzungen: Schritt 2; vorhandene DynamicResource-Brushes und resx-Infrastruktur.
   - Beschreibung: `PreInputContent` einführen, Projekt-XAML chirurgisch umbauen, deutsche/englische Ressourcen ergänzen.
4. **Projekt-ViewModel-Anbindung**
   - Voraussetzungen: Schritte 1–3.
   - Beschreibung: Eventstore lesen, Queue aktualisieren, Löschcallback verdrahten, alte Promptliste entfernen.
5. **Konsolidierte E2E-Erweiterung**
   - Voraussetzungen: Schritte 1–4; bestehende `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`-Instanz.
   - Beschreibung: Warteschlange oberhalb des Eingabefelds, Pending-/Processing-Sichtbarkeit, kein verbotener Inhalt und Löschverhalten in derselben App-Instanz abnehmen; Screenshots erzeugen.
6. **Reviews, beide Testlanes, Dokumentation und Abschluss-Gate**
   - Voraussetzungen: vollständiger Build.
   - Beschreibung: Plan-/Code-/Usability-Review, Lizenzprüfung, reguläre und OS-Interface-Lane, README/Hilfe, Design- und Schritt-9-Bewertung.

## Tests

### Neue Tests

| Test / Hilfsmethode | Testklasse | Was wird geprüft / bereitgestellt? |
|--------------------|------------|-------------------------------------|
| `DeletePendingAsync_RemovesOnlyPendingPrompts` | `UserPromptEnqueueTests` | Pending wird durable entfernt; Processing/Completed bleiben erhalten; Rückgabe ist ehrlich. |
| `ListQueueVisibleAsync_ReturnsActiveBeforePending_InSequenceOrder` | `ProjectOrchestrationEventStoreTests` | Nur Pending/Delivered/Processing, keine Completed; aktueller Batch vor Pending; lokale Sequenz je Gruppe. |
| `UpdateQueue_FiltersSortsAndMarksEntries` | `ProjectOrchestrationChatViewModelTests` | Completed verschwinden; Pending-Prompt löschbar; Processing nicht löschbar; Fehler-rückgestellt unterscheidbar. |
| `FromEvent_UsesOnlyCuratedSecretFreeLine` | `ProjectOrchestrationChatViewModelTests` oder DisplayItem-Test | Kein RawPayload/Boundary/Hostprompt/Geheimnis im Anzeigeitem. |
| E2E-Warteschlangenablauf | bestehender konsolidierter `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Queue-Platz oberhalb Eingabe, Pending-/Batch-Sichtbarkeit, Löschen, keine Rohdaten, Screenshots. |

### Betroffene bestehende Tests

| Test / Testklasse | Grund der Anpassung |
|-------------------|---------------------|
| `ProjectOrchestrationChatViewModelTests` | Konstruktor erweitert; neue Queue-API. |
| `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` | Alter `IntermediatePromptList`-Nachweis wird auf `OrchestrationQueueList` umgestellt und erweitert. |

### E2E-Tests (Pflicht)

| Szenario | Testdatei / Testklasse | Abgedecktes Akzeptanzkriterium |
|----------|------------------------|-------------------------------|
| Warteschlange sichtbar oberhalb des Eingabefelds; wartender Zwischenprompt; kuratierte Pending-Ereignisse; keine Boundary/Rohpayload; Löschen wartender Prompts | `E2E_ProjectOrchestration.cs` / bestehender konsolidierter Orchestrierungs-E2E | AK 1–7, Screenshots für AK 8 |

## Offene Punkte

Keine.
