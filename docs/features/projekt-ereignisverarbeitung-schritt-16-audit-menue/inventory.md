# Bestandsaufnahme: Audit-Einsicht über das Menü

Analysiert wurde der aktuelle Projektansichts-, Ribbon-, Audit- und Testbestand bezogen auf Schritt 16. Grundlage ist der Worktree-Stand inklusive Schritt 14: Der Projektchat ist bereits in die Projektdetailansicht integriert; die frühere Timeline ist entfernt.

## Zusammenfassung

- Die Projektdetailansicht besitzt bereits ein Ribbon mit den vier Gruppen Navigation, Projekt, Aufgaben und Repository (`ProjectDetailView.xaml`). Es gibt noch keinen Audit-Aufruf.
- Die Audit-Einsicht ist aktuell als letzter Abschnitt innerhalb der sichtbaren Orchestrierungskachel dauerhaft eingebettet: Überschrift, Hinweistext, Filter-TextBox und chronologische `ListBox` mit `OrchestrationAuditItems`.
- Die Audit-Datenquelle ist bereits vorhanden und fachlich geeignet: `ProjectOrchestrationInsightService.ListAuditAsync` liefert chronologische, redigierte und freitextfilterbare `ProjectOrchestrationAuditEntry`-Daten.
- Die Anzeigeübersetzung ist ebenfalls vorhanden: `OrchestrationAuditDisplayItem.FromDomain` nutzt `ProjectOrchestrationAuditDisplayNames` für Werkzeug-/Ergebnisnamen und technische Kurzkennungen.
- Der 2-Sekunden-Orchestrierungsrefresh der Projektansicht lädt Auditdaten derzeit zusammen mit Status, Chat und Zwischenprompts. Dadurch ist die Audit-Präsentation noch nicht von der Dauerpräsenz entkoppelt.
- Der etablierte Dialogweg läuft über `IDialogService`/`WpfDialogService`; ein neuer Dialog benötigt keine neue Infrastrukturart, sondern nur eine zusätzliche Methode im bestehenden Vertrag.
- Der konsolidierte FlaUI-Test `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E` prüft aktuell die Inline-Liste und muss auf den Menü-/Dialogpfad umgestellt werden, ohne ihn in viele Einzeltests zu zerlegen.
- Es existieren bereits Lokalisierungstests für de/en-Schlüsselgleichstand. Neue Audit-Dialogtexte müssen in beiden resx-Dateien eingepflegt werden.
- Wichtiger Bestandsbefund: Automatische Permission-Entscheidungen aus Schritt 12 werden als kuratierte `host_permission_decision`-Transkriptupdates nachgewiesen; sie sind im aktuellen Inline-Auditbestand keine eigenen Zeilen der Tabelle `ProjectOrchestrationAuditEntries`. Da Schritt 16 Datenquelle und Datenerfassung ausdrücklich unverändert lässt, wird diese bestehende Datenlage nicht umgebaut; die Verlagerung erhält exakt die bisherige Audit-Liste und deren Nachvollziehbarkeit.

## Details

- [Projektansicht, Ribbon und Audit-Inlinebestand](inventory/project-detail-ui.md)
- [Audit-Datenquelle und Anzeigemapping](inventory/audit-data.md)
- [Dialog- und Lokalisierungsinfrastruktur](inventory/dialog-localization.md)
- [Tests und reale E2E-Abnahme](inventory/tests.md)
