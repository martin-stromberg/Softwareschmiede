# Code-Review

Status: Befunde aus der Implementierungs-/Review-Schleife behoben; keine offenen Blocking-Befunde

Hinweis: Selbst-Review durch den ausführenden Agenten — dokumentierte Abweichung, weil keine frischen Subagenten technisch startbar sind.

## Selbst durchgeführte Prüfungen

1. **Vollständigen Produktivdiff gelesen** über `ProjectDetailView.xaml(.cs)`, `ProjectDetailViewModel.cs`, `IDialogService.cs`, `WpfDialogService.cs`, die neue Dialogfläche, das neue Dialog-ViewModel und beide Ressourcendateien.
2. **Audit-Restsuche in der permanenten Projektansicht:** In `ProjectDetailView.xaml` und `ProjectDetailView.xaml.cs` existieren außer dem Ribbon-Aufruf keine Audit-Liste, kein Audit-Filter und kein audit-spezifischer Scrollhandler mehr. In `ProjectDetailViewModel.cs` existieren weder `OrchestrationAuditItems` noch `OrchestrationAuditFilterText`; der permanente Orchestrierungsrefresh ruft `ListAuditAsync` nicht mehr auf.
3. **Produktive Datenerfassung unverändert verifiziert:** Es gibt keine Änderung an `ProjectOrchestrationAuditEntry`, `ProjectOrchestrationAuditService`, `ProjectOrchestrationInsightService`, den Ingestion-/Host-Schreibpfaden, EF-Mapping oder Migrationen. Die E2E-Fixture schreibt lediglich Testdaten in dieselbe bestehende Tabelle.
4. **Ressourcenabgleich:** Deutsche und englische `.resx` enthalten denselben neuen Schlüsselbestand; der vorhandene Schlüssel `Orch_AuditTitle` wird für den Dialogtitel wiederverwendet statt dupliziert. Der permanent sichtbare Orchestrierungs-Untertitel wurde in beiden Sprachen vom Audit-Anteil bereinigt.
5. **Paketdiff:** Keine `.csproj`-, `.props`-, `.targets`- oder Lockfile-Änderung; keine neue Abhängigkeit (`license-check.md`).
6. **Format:** `dotnet format Softwareschmiede.slnx --verify-no-changes --no-restore` endete nach den letzten C#-Änderungen mit Exit 0 ohne Ausgabe.

## Bewertung der zentralen Produktivänderungen

### Dialog-ViewModel (`ProjectOrchestrationAuditDialogViewModel.cs`)

- Das ViewModel lädt beim Öffnen, bei jeder Filteränderung und bei manueller Aktualisierung über dieselbe kuratierte Datenquelle `ProjectOrchestrationInsightService.ListAuditAsync`. Es entsteht keine zweite Filter- oder Mappinglogik.
- Die serielle Nachlaufsteuerung (`_loadQueued`/`_loadInProgress`) verhindert parallele EF-Scopes bei schneller Tastatureingabe. Eine während eines Laufs geänderte Eingabe bleibt als neue Ladeanforderung erhalten; die zuletzt sichtbare Eingabe wird nicht verworfen.
- Die Einträge werden weiterhin über `OrchestrationAuditDisplayItem.FromDomain` gemappt. Dadurch bleiben übersetzte Werkzeug-/Ergebnisnamen, Fehlercode-Anzeige und technische Detailzeile exakt die bisherige Fachlogik.
- Ladefehler werden geloggt und als verständliche, lokalisierte Dialogmeldung angezeigt. Sie brechen weder die Projektansicht noch den Dialoglebenszyklus.
- `Dispose` markiert das ViewModel als beendet, verwirft ausstehende Nachladeanforderungen und bricht den laufenden Ladevorgang ab. Der Dialog selbst löst dies zuverlässig im `Closed`-Ereignis aus, unabhängig davon, ob er über die Schließen-Schaltfläche oder die Fensterakte geschlossen wird.

### Dialogfläche (`ProjectOrchestrationAuditDialog.xaml/.xaml.cs`)

- Das Layout ist eine einfache lesbare Lesefläche im bestehenden Stitch-System: Titel, Projektbezug, Filterhinweis, Filterfeld, Aktualisieren, Liste, leerer Zustand, Ladefehler und Schließen.
- Das Eintragslayout wurde ohne fachliche Änderung aus der früheren Inline-Liste übernommen. Es enthält Zeit, Werkzeug, Ergebnisfarbe, Fehlercode, Repository und technische Korrelationszeile.
- Der Endfolge-Scroller wurde zusammen mit der Liste verlegt; die permanente Projektansicht enthält keine Kopie mehr.
- Neue sichtbare Texte sind lokalisiert. Der Doppelpunkt in der komponierten Kopfzeile ist Satzzeichen/Bestandteil des bestehenden Eintragslayouts und kein eigenständiger lokalisierbarer Fachtext.

### Entkopplung der Projektansicht

- Der permanente 2-Sekunden-Refresh lädt weiterhin Status, Transcript und Zwischenprompts, aber keine Audit-Daten mehr. Das ist eine echte Datenpfad-Entkopplung, nicht nur ein unsichtbar geschalteter Bereich.
- `ShowOrchestrationAuditCommand` erzeugt pro Aufruf ein neues Dialog-ViewModel mit Projekt-ID und aktuellem Projektnamen. Dadurch besitzt jeder Dialog einen klaren kurzen Lebenszyklus und kein dauerhafter Audit-Zustand verbleibt im Projekt-ViewModel.
- Das Ribbon nutzt die vorhandene `RibbonLargeButton`-Infrastruktur in der vorhandenen Gruppe **Projekt**; es wurde keine neue Menü-Infrastruktur eingeführt.

## Während der Implementierungs-/Review-Schleife gefundene und behobene Befunde

1. **Fehlende Automatisierungsmerkmale im ersten Dialogentwurf:** Der erste fokussierte reale E2E fand `AuditDialogProject` nicht und schlug mit einem echten Timeout fehl. Die Fläche erhielt daraufhin die verbindliche AutomationId für den Projektbezug; die Schließen-Schaltfläche erhielt den eindeutigen UIA-Namen `CloseAuditDialog`. Der angepasste E2E lief danach grün.
2. **Fehlende Absenderprüfungs-Fixture:** Die erste übernommene Audit-Fixture enthielt nur Werkzeug-/Fehlerbeispiele. Entsprechend dem Plan wurde eine produktiv geformte `ingestion_sender_policy`/`rejected`-Zeile ergänzt; die reale Abnahme prüft sowohl deren übersetzte Sichtbarkeit als auch ihre gezielte Filterbarkeit.
3. **Doppelter Titelressourcenschlüssel:** Zunächst war ein neuer Dialogtitel-Schlüssel vorgesehen, obwohl `Orch_AuditTitle` bereits denselben fachlichen Text trug. Die Fläche nutzt jetzt den bestehenden Schlüssel weiter und vermeidet dauerhafte Ressourcenduplikation.
4. **Veralteter Orchestrierungs-Untertitel:** Der verbleibende permanente Untertitel nannte das Audit weiterhin als Bestandteil der Kachel. Er wurde in deutscher und englischer Ressource bereinigt.

## Bewusst akzeptierte Grenzen und Nichtbefunde

- Der Dialog ist modal. Das entspricht den bestehenden projektbezogenen Dialogen und dem freigegebenen Plan; eine nicht-modale Mehrfensterverwaltung wäre zusätzliche Komplexität ohne Anforderungsnutzen.
- Die Audit-Datenbankabfrage bleibt auf dieselbe Obergrenze und Chronologie der bestehenden Datenquelle begrenzt. Es wird keine neue Export- oder Vollhistorienfunktion erfunden.
- Automatische Permission-Entscheidungen unbeaufsichtigter Sessions werden produktiv weiterhin als kuratierte hostgenerierte Transkript-/Projektchat-Ereignisse geführt, nicht als zusätzliche Zeilen der bestehenden Audit-Tabelle. Weil der Auftrag Datenquelle und Datenerfassung unverändert verlangt, erzeugt dieser Schritt keine neue Mischdatenquelle. Diese Trennung ist im Usability-Review und Abschlussbericht transparent benannt.
- Im Fehlerfall kann eine zuvor bereits geladene Liste sichtbar bleiben, während die verständliche Fehlermeldung den misslungenen Refresh kennzeichnet. Das vermeidet Datenverlust im sichtbaren Kontext und stellt den veralteten Stand nicht als erfolgreiche Aktualisierung dar.

Offene Code-Befunde: keine.
