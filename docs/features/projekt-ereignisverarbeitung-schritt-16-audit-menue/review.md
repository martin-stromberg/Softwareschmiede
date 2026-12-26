# Plan-Review

Status: Vollständig umgesetzt

Hinweis: Review durch den ausführenden Agenten — dokumentierte Abweichung, weil in dieser Umgebung kein frischer Subagenten-Startmechanismus verfügbar ist. Die Prüfung erfolgte gegen jedes Arbeitspaket und gegen die Akzeptanzmatrix, nicht nur gegen die geänderten Dateien.

| Planelement | Umsetzung | Nachweis |
|---|---|---|
| 1. Audit-Dialogfläche einführen | Neue modale Dialogfläche mit Titel, Projektbezug, lokalisertem Filterhinweis, Filterfeld, Aktualisieren, chronologischer Liste im bisherigen Eintragslayout, leerem Zustand, Ladezustand, verständlichem Ladefehler und Schließen. Der Endfolge-Scroller wurde mitverlegt. | `src/Softwareschmiede.App/Views/ProjectOrchestrationAuditDialog.xaml:1-172`; `ProjectOrchestrationAuditDialog.xaml.cs:10-44` |
| 2. Dialog über bestehenden Service anbinden | `IDialogService` wurde um die projektbezogene Audit-Anzeige erweitert; `WpfDialogService` erzeugt den Dialog auf dem Dispatcher, setzt den MainWindow-Owner und zeigt ihn modal. Das ViewModel wird beim Schließen entsorgt. | `src/Softwareschmiede.App/Services/IDialogService.cs:45-49`; `WpfDialogService.cs:128-142`; `ProjectOrchestrationAuditDialog.xaml.cs:13-16` |
| 3. Ribbon und Projekt-ViewModel umstellen | Der lokaliserte Audit-Button steht in der vorhandenen Ribbon-Gruppe `Projekt`. `ProjectDetailViewModel` besitzt nur noch das Öffnen-Command; permanenter Auditfilter, permanente Auditliste und die Auditabfrage im 2-Sekunden-Refresh sind entfernt. | `src/Softwareschmiede.App/Views/ProjectDetailView.xaml:46-49`; `ProjectDetailViewModel.cs:438`, `609`, `731-758`, `1033-1039` |
| 4. Lokalisierung | Neue sichtbare Texte sind deutsch/englisch gepflegt: Ribbon-Aufruf, Projektbezug, leerer Zustand, Ladezustand, Ladefehler und Schließen. Der vorhandene `Orch_AuditTitle` wird wiederverwendet; der permanente Untertitel wurde vom Audit-Anteil bereinigt. | `src/Softwareschmiede.App/Localization/UiStrings.resx:102-103`, `143-149`; `UiStrings.en.resx` an denselben Schlüsseln |
| 5. Unit-/Integrationstests | Vier kompakte Tests decken initiale chronologische Abbildung mit übersetzten Einträgen, Live-Filterung über die echte SQLite-Datenquelle, nicht verworfene Schnellfolge-Filtereingaben und verständliche Ladefehler ab. | `src/Softwareschmiede.Tests/App/ViewModels/ProjectOrchestrationAuditDialogViewModelTests.cs:28-118` |
| 6. Konsolidierter realer FlaUI-E2E | Der bestehende Test wurde nicht zerlegt. Er prüft vor dem Öffnen das Fehlen der Inline-Liste/des Inline-Filters, öffnet den Dialog über `OpenOrchestrationAudit`, prüft Projektbezug, Werkzeug-/Fehler- und Absenderprüfungszeilen, Repository-/Batch-Korrelation, positive und negative Filterwirkung, schließt den Dialog und setzt danach die Deaktivierungsabnahme fort. | `src/Softwareschmiede.Tests/E2E/E2E_ProjectOrchestration.cs:20-245`; Fixture `:500-535` |
| 7. Dokumentation und Nachweise | Anwenderhilfe und Projektübersicht beschreiben den Ribbon-Dialogpfad sowie die entkoppelte Aktualisierung; Release Notes und `changes.log` sind ergänzt. README benötigte keine Änderung, weil dort der frühere Inline-Auditpfad nicht konkret beschrieben war. | `docs/help/projekte/orchestrierung-ui.md:16-18`, `31`, `46`; `docs/help/projekte/beschreibung.md:23`, `35`; `docs/help/projekte/architektur.md:72`; `docs/RELEASE_NOTES.md`; `changes.log` |
| 8. Lizenzprüfung | Keine neue oder geänderte Abhängigkeit. | `license-check.md` |
| 9. Reviews | Plan-, Usability- und Code-Review sind dokumentiert. | `review.md`; `review-usability.md`; `review-code.md` |
| 10. Verpflichtende Testausführung | Build, Formatprüfung, fokussierte Tests und beide vollständige Testlanes sind mit exakten Kommandos und Zählungen in `test-results.md` abgelegt. | `test-results.md` |

## Abdeckung der Akzeptanzszenarien

1. **Keine permanente Audit-Liste mehr:** Der komplette Inlineblock inklusive Daten-Template, Filter und Scrollhandler ist aus `ProjectDetailView` entfernt. Der E2E prüft vor und nach dem Dialog explizit das Fehlen von `OrchestrationAuditList` und `OrchestrationAuditFilter` im Hauptfenster; die Sichtprüfung fand keinen toten Bereich.
2. **Vollständige Einsicht über das vorhandene Menü:** Der Ribbon-Aufruf öffnet in einer echten App den Dialog; dieselbe Datenquelle und dasselbe Anzeigemapping liefern die bekannte filterbare Liste.
3. **Technische Einträge nachvollziehbar:** Die konsolidierte Abnahme enthält erfolgreiche und fehlerhafte Werkzeugaufrufe sowie eine produktiv geformte Absenderprüfungs-Ablehnung; Repository-, Batch- und Korrelationsangaben bleiben sichtbar. Die automatischen Permission-Entscheidungen bleiben dagegen — wie bereits vor diesem Schritt — kuratierte Transkript-/Projektchat-Ereignisse statt Audit-Tabellenzeilen; diese begriffliche Spannung der Ausgangsanforderung wird unten und in `test-results.md` ausdrücklich transparent gemacht statt durch eine neue Mischdatenquelle verdeckt.
4. **Überlebende Elemente bleiben funktional:** Projektschalter, Sessionstatus, Projektchat, Zwischenprompt, 64-KiB-Ablehnung, Promptspeicherung/-reset, Pause/Fortsetzung und Deaktivierung laufen im selben bestehenden konsolidierten E2E weiter.
5. **Zweisprachigkeit ohne hartkodierte neue Fachtexte:** Alle neuen statischen Texte der Fläche sind in beiden Ressourcendateien vorhanden. Das Eintragsmapping nutzt weiterhin die bestehende fachliche Übersetzung.

## Bewusste Planpräzisierung und ehrliche Einschränkung

- Der Dialogtitel verwendet den bereits vorhandenen Schlüssel `Orch_AuditTitle`; ein redundanter neuer Titel-Schlüssel wurde nicht beibehalten. Das ist eine Ressourcenbereinigung ohne Verhaltensänderung.
- Die produktiven Schreibpfade und das Audit-Schema bleiben unverändert. Automatische Permission-Entscheidungen liegen in dieser bestehenden Architektur als kuratierte hostgenerierte Transkript-/Projektchat-Ereignisse vor, nicht als zusätzliche Audit-Tabellenzeilen. Da der Auftrag Datenerfassung und Datenquelle ausdrücklich nicht verändern sollte, wurde keine neue Mischquelle erfunden. Die Menüverlagerung ändert daran nichts; diese Trennung ist transparent und bewusst konserviert.
- Reviewer und Implementierer sind identisch; Betriebsblindheit ist nicht ausgeschlossen.

Offene Aufgaben gegen den Plan: keine.
