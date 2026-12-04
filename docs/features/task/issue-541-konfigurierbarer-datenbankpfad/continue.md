# Offene Aufgaben

Erstellt am: 2026-12-04
Abbruchgrund: Maximale Iterationsanzahl erreicht

Die folgenden Aufgaben konnten im automatisierten Zyklus nicht abgeschlossen werden
und müssen manuell oder in einem erneuten Lauf bearbeitet werden.

## Offene Planelemente

Keine — Plan-Review der finalen Iteration: `Vollständig umgesetzt` (alle 39 Tasks erledigt).

## Code-Review-Befunde

- [ ] **PendingCopy-Verlust bei erneutem unverändertem Speichern (schwerwiegend):** Nach „Übernehmen" + Neustart-Frage „Nein" verwirft ein erneutes unverändertes Speichern den Kopierauftrag — der `NoChange`-Zweig in `DatabasePathSwitchService.cs` (Zeilen 36-45) schreibt eine neue `DatabasePathConfiguration` ohne `PendingCopy` (wird erst in Zeile 94 gesetzt). Folge: nächster Start mit frischer/leerer DB trotz „Übernehmen"-Wahl. Zusatzproblem: Nach „Nein" wird die Zielkonfiguration fälschlich als „aktuell wirksam" behandelt (`GetEffectiveDatabasePath`, `DatabasePathConfigurationService.cs:19-23`), obwohl der Prozess noch den alten Pfad nutzt — falsche Quelle/Anzeige bei weiteren Wechseln vor dem Neustart.
- [ ] **`%`-Umgebungsvariablen-Regex unvollständig:** `%\w+%` (SettingsViewModel.cs:31-33) erfasst nur Wort-Zeichen — Variablennamen mit Klammern/Bindestrichen (z. B. `%ProgramFilez(x86)%`) bleiben unentdeckt und werden als literales Verzeichnis angelegt. Empfehlung: `%[^%]+%` statt `%\w+%`.
- [ ] **E2E-Warte-Indikator falsch gebunden:** „Wird geladen..." ist an `IsLoadingRepositories` gebunden (ProjectListView.xaml:126-130), nicht an den Projektlisten-Ladevorgang — `projectTask` kann noch laufen, während der Text schon verschwindet (ProjectListViewModel.cs:154-161 vs. 179-199). Die Negativprüfung in `E2E_DatabasePathSettings.cs:140-146` kann falsch-grün werden.
- [ ] **Zieldatei-Erzeugbarkeit nicht validiert:** Es wird nur im Zielverzeichnis probt (`DatabasePathSwitchService.cs:146-161`). Ein existierendes Verzeichnis mit dem Zielnamen (`ziel.db` als Ordner) passiert die Validierung → unstartbare Konfiguration (Catch-22-Typ). Windows-Gerätenamen (`CON.db`, `NUL.db`) sind ebenfalls nicht abgedeckt.

## Usability-Befunde

- [ ] **ENTER-Tastaturbedienung im Drei-Wege-Dialog widerspricht der dokumentierten Schutzabsicht:** Der XAML-Kommentar in `DatabaseCopyDecisionDialog.xaml:45-52` begründet den `IsDefault`-Verzicht damit, dass keine Option „versehentlich allein durch ENTER" ausgelöst werden soll — aber ENTER klickt in WPF den fokussierten Button unabhängig von `IsDefault`, und „Übernehmen" hat initial den Fokus. Entweder initialen Fokus auf „Abbrechen" setzen/ENTER explizit unterbinden oder den Ist-Zustand als bewusste Entscheidung akzeptieren und den Kommentar korrigieren. (Mildernd: „Übernehmen" ist die nicht-destruktive Option.)
- [ ] **„Ungültige Zeichen"-Meldungen nicht handlungsorientiert:** `SettingsViewModel.cs:1059/1066` und `DatabasePathSwitchService.cs:152` nennen weder das beanstandete Zeichen noch welche Zeichen verboten sind (`* ? " < > |`). Empfehlung: Zeichen in der Meldung benennen (vorbildlich: die benachbarte Umgebungsvariablen-Meldung nennt den konkreten Wert).

## Fehlgeschlagene Tests

Keine — `test-results.md` der finalen Iteration: `Keine Fehler`. Die dokumentierten Umgebungsflakes (ReplayText_MarkAndCopyViaMouse_E2E, InitializationscriptConfiguration, TerminalControlTests.OnPreviewKeyDown_MouseanchorThenShiftRight) sind nachgewiesen nichtdeterministische Sandbox-/Rendering-Probleme ohne Feature-Bezug und keine fehlgeschlagenen Tests im Sinne dieser Liste.
