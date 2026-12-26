# Umsetzungsplan: Audit-Einsicht über das Menü

Stand: 2026-12-26

## Zielbild

Die Projektansicht zeigt keine permanente Audit-Liste mehr. Ein lokalisierter Audit-Button im vorhandenen Ribbon der Projektansicht öffnet eine eigene modale Audit-Dialogfläche. Der Dialog nutzt weiterhin exakt `ProjectOrchestrationInsightService.ListAuditAsync` und `OrchestrationAuditDisplayItem.FromDomain`; fachliche Audit-Erzeugung, Filtersemantik, Übersetzung und Datenhaltung bleiben unverändert. Die verbleibenden Orchestrierungsbereiche bleiben in ihrer bisherigen Reihenfolge funktionsfähig und schließen nach der Pause-Kachel sauber.

## Entscheidungen

1. **Dialog statt eingebetteter zweiter Bereich:** Der Auftrag erlaubt Dialog oder Ansichtsfläche. Ein modaler Dialog entspricht dem bestehenden `IDialogService`-Muster, vermeidet neue Navigation und hält die Projektansicht kompakt.
2. **Ribbon-Gruppe Projekt:** Der Audit-Aufruf ist eine projektbezogene Lesefunktion und wird als zusätzlicher `RibbonLargeButton` in der vorhandenen Gruppe `Projekt` eingehängt. Es entsteht keine neue Menü-Infrastruktur und keine neue Ribbon-Technik.
3. **Eigenes Dialog-ViewModel:** Die Audit-Daten werden nicht mehr im 2-Sekunden-Dauerrefresh der Projektansicht geladen. Ein eigenes `ProjectOrchestrationAuditDialogViewModel` lädt beim Öffnen, bei Filteränderungen und bei manueller Aktualisierung. Das entkoppelt die Präsentation real statt sie nur sichtbar zu verstecken.
4. **Filterverhalten:** Der Freitextfilter wirkt ohne zusätzliche Anwenden-Schaltfläche. Laufende Ladevorgänge werden über eine kleine serielle Nachlaufsteuerung gebündelt, damit keine Eingabe verloren geht und keine parallelen EF-Scopes entstehen.
5. **Scrollverhalten:** Der bisherige Endfolge-Scroller wird mit der Liste in den Dialog verlegt.
6. **Schritt-15-Koexistenz:** In `ProjectDetailView.xaml` wird nur der Auditblock entfernt und eine Ribbon-Zeile ergänzt. Chat, Zwischenprompt-Verlauf, Prompt-Editor und Pause bleiben unangetastet, damit der parallele Warteschlangen-Schritt möglichst konfliktarm mergen kann.
7. **Permission-Entscheidungen:** Die fachliche Datenerfassung wird nicht geändert. Die bestehenden Schritt-12-Nachweise bleiben kuratierte Transkript-/Host-Updates; die Audit-Dialogfläche bleibt exakt die bisherige Audit-Listenpräsentation. Diese Konservierung ist bewusst, weil der Auftrag Datenquelle und Datenerfassung unverändert verlangt.

## Arbeitspakete

### 1. Audit-Dialogfläche einführen

Neu:

- `src/Softwareschmiede.App/Views/ProjectOrchestrationAuditDialog.xaml`
- `src/Softwareschmiede.App/Views/ProjectOrchestrationAuditDialog.xaml.cs`
- `src/Softwareschmiede.App/ViewModels/ProjectOrchestrationAuditDialogViewModel.cs`

Dialoginhalt im Stitch-System:

- Titel und Projektbezug
- verständlicher Hinweis/Filterlabel
- Filter-TextBox (`OrchestrationAuditFilter`)
- Refresh-Button (`RefreshOrchestrationAudit`)
- chronologische Liste (`OrchestrationAuditList`) mit dem bisherigen Eintragslayout
- leerer Zustand ohne falsche Fehler- oder Ladebotschaft
- Fehlerbereich bei Ladefehlern
- Schließen-Button (`Close`)

Das Eintragslayout übernimmt die bestehende komponierte Kopfzeile, Repositoryzeile, technische Detailzeile und Farblogik aus der Inline-Liste.

### 2. Dialog über bestehenden Service anbinden

- `IDialogService` um `ShowProjectOrchestrationAuditDialogAsync(ProjectOrchestrationAuditDialogViewModel, CancellationToken)` erweitern.
- `WpfDialogService` erzeugt `ProjectOrchestrationAuditDialog` auf dem Dispatcher, setzt den MainWindow-Owner und zeigt modal an.
- Beim Schließen wird das Dialog-ViewModel entsorgt bzw. seine laufende Ladeanforderung abgebrochen.

### 3. Ribbon und Projekt-ViewModel umstellen

- `ProjectDetailViewModel` erhält `ShowOrchestrationAuditCommand`.
- Das Command erzeugt das Dialog-ViewModel mit Projekt-ID/Projektname und dem vorhandenen `IServiceProvider` und ruft den Dialogservice.
- `OrchestrationAuditFilterText`, `OrchestrationAuditItems` und die Audit-Abfrage werden aus dem permanenten Projektrefresh entfernt.
- `ProjectDetailView.xaml` erhält in der Ribbon-Gruppe `Projekt` den lokalisierten Audit-Button mit `AutomationName="OpenOrchestrationAudit"`.
- Der komplette Inline-Auditblock inklusive Daten-Template und Scroll-Handler wird entfernt.

### 4. Lokalisierung

Neue oder weiterverwendete Schlüssel zweisprachig pflegen:

- `Orch_AuditMenu`
- `Orch_AuditDialogTitle`
- `Orch_AuditDialogSubtitleFormat` bzw. eine nicht formatierte Projektbezug-Zeile, falls einfacher
- `Orch_AuditEmpty`
- `Orch_AuditLoadErrorFormat`
- `Common_Close`

`Orch_AuditTitle`, `Orch_AuditFilterHint`, `Orch_AuditErrorCodeFormat` und `Common_Refresh` werden wiederverwendet. Keine sichtbaren hartkodierten Texte in der neuen Dialogfläche. Icons/Glyphen folgen den vorhandenen Ribbon-Konventionen.

### 5. Tests

#### Unit-/Integrationstests

Neue kompakte Testklasse für das Dialog-ViewModel:

- lädt Audit-Einträge aus echter SQLite-Datenquelle chronologisch und mappt sie auf übersetzte Anzeigeeinträge,
- Filteränderung lädt erneut und grenzt ein,
- Ladefehler erzeugt einen verständlichen Fehlerzustand ohne die Liste fachlich zu verfälschen,
- nachlaufende Filtereingaben werden nicht verworfen.

Vorhandene Mapping- und Datenquellen-Tests bleiben unverändert gültig.

#### Konsolidierter realer FlaUI-E2E

Den bestehenden `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` chirurgisch anpassen, nicht zerlegen:

- vor dem Öffnen prüfen: keine `OrchestrationAuditList` und kein `OrchestrationAuditFilter` mehr im Hauptfenster,
- Ribbon-Button `OpenOrchestrationAudit` klicken,
- Dialogelemente finden,
- Auditzeilen inklusive mindestens Werkzeug-/Ergebniseintrag und Absenderprüfungs-Ablehnung prüfen,
- Filter setzen und positive/negative Treffer prüfen,
- Repository-/Batch-Nachvollziehbarkeit prüfen,
- Screenshot des Dialogs aufnehmen,
- Dialog schließen und danach die bisherige Deaktivierungsabnahme im selben Test fortführen.

Die Fixture erhält dafür eine zusätzliche produktiv geformte `ingestion_sender_policy`/`rejected`-Auditzeile. Das ist Testdatenaufsetzung und keine Änderung der produktiven Datenerfassung.

### 6. Dokumentation und Nachweise

- `docs/help/projekte/orchestrierung-ui.md` an den Menüpfad anpassen.
- README nur ergänzen, wenn dort der bisherige Inline-Auditpfad konkret beschrieben ist.
- `docs/RELEASE_NOTES.md` und `changes.log` mit der anwenderrelevanten Verlagerung aktualisieren.
- `license-check.md` dokumentiert, dass keine neuen Pakete/Lizenzen hinzukommen.
- Reviews: `review.md`, `review-usability.md`, `review-code.md`.
- Testnachweise: `test-results.md` inklusive regulärer Lane, OS-Interface-Lane, fokussiertem E2E, Formatprüfung und Sichtprüfung der Screenshots.

## Akzeptanzmatrix

| Akzeptanzkriterium | Umsetzung / Nachweis |
|---|---|
| 1. Keine permanente Audit-Liste/Filter in Projektansicht, kein toter Bereich | XAML-Entfernung; E2E-Negativprüfung; Screenshot der Hauptansicht |
| 2. Audit-Aufruf im vorhandenen Ribbon öffnet vollständige filterbare Einsicht | Ribbon-Button plus Dialog; E2E-Klickpfad |
| 3. Technische Einträge unverändert einsehbar, Datenerfassung unverändert | gleiche Datenquelle/Mapping; Fixture mit Werkzeug-, Fehler- und Sender-Policy-Ablehnung; bestehende Datenquellentests |
| 4. Status, Pause, Prompt-Editor und Projektchat bleiben funktional/angeordnet | bestehender konsolidierter E2E läuft weiter mit denselben Aspekten |
| 5. de/en-lokalisierte neue Auditfläche, keine hartkodierten sichtbaren Texte | resx-Einträge, bestehender Lokalisierungsgleichstand, statische XAML-Prüfung |

## Offene Punkte

Keine.
