# Usability-Review

## Ergebnis

**Status:** Befunde vorhanden

## Befunde

### SettingsView.xaml / SettingsViewModel.cs (Einstellungen → Allgemein → Datenbank)

- **Erreichbarkeit** — Die geforderte Interaktion „spezifischen Datenbankpfad angeben bzw. ändern“ ist zwar sichtbar, aber nur als freie Textbox umgesetzt (`SettingsView.xaml:352-360`). Eine nicht-technische Anwenderin muss selbst wissen, dass ein absoluter Dateipfad mit der Endung `.db` verlangt ist (`SettingsViewModel.cs:1027-1059`), und diesen inklusive Dateinamen fehlerfrei eintippen. Für das zentrale Anwendungsziel „auf den produktiven Datenbestand zugreifen“ gibt es weder eine benannte Vorgabe noch eine Datei-/Ordnerauswahl. Die in der Anforderung genannte Schreibweise `%LocalAppData%\Softwareschmiede\softwareschmiede.db` wird nicht expandiert, sondern scheitert bereits an der direkten Absolutpfad-Prüfung (`SettingsViewModel.cs:1034-1038`). Die vorhandenen Datei-Dialogmuster (`IDialogService.ShowSaveFileDialogAsync`/`ShowOpenFileDialogAsync` in `IDialogService.cs:55-68`, implementiert in `WpfDialogService.cs:156-208`) werden für dieses Feld nicht verwendet.

  Empfehlung: Neben dem Pfadfeld eine Schaltfläche „Durchsuchen…“ anbieten — idealerweise einen Speicherdialog mit Filter `*.db` oder eine Ordnerwahl, bei der der Dateiname automatisch ergänzt wird. Zusätzlich ein verständliches Beispiel im Feld/Hilfetext anzeigen, Umgebungsvariablen wie `%LocalAppData%` expandieren und für den Hauptanwendungsfall eine benannte Vorgabe wie „Produktiven Datenbestand verwenden“ anbieten.

### SettingsViewModel.cs / WpfDialogService.cs (Neustart-Hinweis)

- **Wirkungslose Aktion** — Nach erfolgreicher Vorbereitung des Pfadwechsels wird ein vermeintlicher Bestätigungsdialog angezeigt (`SettingsViewModel.cs:1111-1115`). Der verwendete `ConfirmDialog` erzeugt jedoch immer die Schaltflächen „Ja“ und „Nein“ (`WpfDialogService.cs:22-27`), während sein Rückgabewert in `SettingsViewModel.cs:1112-1115` ignoriert wird. Auch wenn die Anwenderin „Nein“ wählt oder das Fenster schließt, startet die Anwendung anschließend neu. Der angezeigte Text ist zudem eine Festlegung („Die Anwendung wird jetzt neu gestartet.“), keine Ja/Nein-Frage. Damit wirkt „Nein“ wie eine wirksame Abbruchaktion, ist aber tatsächlich wirkungslos.

  Empfehlung: Entweder einen reinen Informationsdialog mit nur einer Schaltfläche „OK“ bzw. „Jetzt neu starten“ verwenden, oder die Nein-/Abbrechen-Wahl tatsächlich honorieren. Wenn Abbrechen möglich sein soll, muss es vor dem endgültigen Speichern der neuen Datenbankpfad-Konfiguration angeboten oder die Konfiguration zuverlässig zurückgesetzt werden.

### SettingsView.xaml / DatabasePathModeOption.cs (Einstellungen → Allgemein → Datenbank)

- **Erreichbarkeit** — Der Erklärtext der neuen Gruppe ist nur teilweise laienverständlich: „automatisch getrennt nach Release-Art“, „parallel laufende weitere Instanzen werden nicht besonders behandelt“ und „SQLite-Sperrverhalten gilt unverändert“ (`SettingsView.xaml:335`) setzen technisches Vorwissen voraus. Auch die Auswahl „Automatisch (nach Release-Art)“ (`DatabasePathModeOption.cs:16`) erklärt nicht die eigentlich relevante Konsequenz: Normale Version und Testversion arbeiten automatisch mit getrennten Datenbeständen. Der Mehrinstanz-Hinweis sagt weder, ob andere geöffnete Fenster weiterhin den alten Datenbestand verwenden, noch ob die Anwenderin sie vor dem Wechsel schließen soll oder welches Risiko sonst besteht.

  Empfehlung: Die Auswahl und den Hilfetext in Alltagssprache formulieren, z. B. „Automatisch getrennt: normale Version und Testversion verwenden jeweils einen eigenen Datenbestand (Standard)“ und „Eigener Speicherort: Diese Installation verwendet die ausgewählte Datenbankdatei“. Den Mehrinstanz-Hinweis handlungsorientiert ergänzen, z. B. „Andere bereits geöffnete Softwareschmiede-Fenster wechseln nicht automatisch und arbeiten bis zu ihrem Neustart mit ihrem bisherigen Datenbestand.“ Fachbegriffe wie „SQLite-Sperrverhalten“ aus der Oberfläche entfernen.

### App.xaml.cs / PendingDatabaseCopyProcessor.cs (Fehlermeldung nach dem Neustart)

- **Unerklärte Blockade** — Wenn die Übernahme beim Neustart fehlschlägt, erklärt die Meldung grundsätzlich verständlich, dass die bisherige Konfiguration beibehalten wird (`App.xaml.cs:145-155`). Als „Grund“ wird jedoch die rohe Ausnahmemeldung ungefiltert eingeblendet (`App.xaml.cs:152`). Diese kann nachweislich technische Details wie eine Prozess-ID und Zeitüberschreitung (`PendingDatabaseCopyProcessor.cs:118-120`), temporäre Kopierpfade mit GUID-Anteil (`PendingDatabaseCopyProcessor.cs:63-70`, `271-299`) oder niedrige Datei-/SQLite-Fehlermeldungen enthalten. Eine nicht-technische Anwenderin erfährt daraus nicht zuverlässig, was sie als Nächstes tun kann.

  Empfehlung: Bekannte Fehlerursachen auf verständliche Handlungsanleitungen abbilden, z. B. „Das vorherige Programmfenster konnte nicht rechtzeitig beendet werden. Bitte schließen Sie alle Softwareschmiede-Fenster und starten Sie die Anwendung erneut.“ oder „Der Zielordner ist nicht beschreibbar. Bitte wählen Sie einen anderen Speicherort.“ Technische Details einschließlich PID, temporären Pfaden und Ausnahmetext nur ins Protokoll oder in einen ausklappbaren Details-Bereich legen.

## Geprüfte Interaktionen

Liste der aus der Anforderung geprüften Benutzerinteraktionen:

- Datenbankpfad-Konfiguration in den Einstellungen finden und den Modus auswählen → Befund vorhanden (technisch/unverständliche Begriffe)
- Spezifischen Datenbankpfad angeben bzw. ändern → Befund vorhanden (freie technische Pfadeingabe ohne Auswahlmöglichkeit)
- Änderung über „Speichern“ bestätigen → unauffällig; die Schaltfläche ist sichtbar und mit `SaveCommand` verdrahtet (`SettingsView.xaml:171-174`, `SettingsViewModel.cs:658-660`)
- Ungültigen oder leeren Pfad korrigieren → unauffällig; die Validierung zeigt verständliche Fehlermeldungen im Einstellungsfenster (`SettingsViewModel.cs:1027-1059`), die nötige Eingabe bleibt jedoch wegen des ersten Befunds schwer erreichbar
- Wechseldialog „bisherige Datenbank übernehmen?“ beantworten → unauffällig; „Übernehmen“, „Frisch starten“ und „Abbrechen“ sind unterscheidbar, und die Aufzählung im Dialog erklärt die Konsequenzen (`DatabaseCopyDecisionDialog.xaml:24-48`, `SettingsViewModel.cs:1078-1083`)
- Wechsel im Drei-Wege-Dialog abbrechen → unauffällig; die Abbrechen-Schaltung setzt `DatabaseCopyDecision.Cancel` (`DatabaseCopyDecisionDialog.xaml.cs:32-36`), der Wechsel-Service speichert dann keine neue Konfiguration (`DatabasePathSwitchService.cs:57-61`)
- Zielpfad mit bereits vorhandener Datenbank verwenden → unauffällig; es wird bewusst keine Kopierabfrage gezeigt (`DatabasePathSwitchService.cs:49-56`, `75-76`)
- Automatischen Neustart auslösen → Befund vorhanden (Ja/Nein-Dialog mit ignoriertem Ergebnis)
- Hinweise zu Neustart und parallel laufenden Instanzen verstehen → Befund vorhanden (Neustart selbst ist erkennbar, Mehrinstanz-Hinweis und Fachbegriffe sind nicht ausreichend verständlich)
- Fehlschlag der Datenbankübernahme nach dem Neustart verstehen → Befund vorhanden (Rohe technische Fehlerdetails in der Benutzermeldung)

## Geprüfte Dateien

Liste aller geprüften UI- und unmittelbar aktionswirksamen Dateien:

- `src/Softwareschmiede.App/Views/SettingsView.xaml`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml.cs`
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/DatabaseCopyDecisionDialogViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/DatabasePathModeOption.cs`
- `src/Softwareschmiede.App/Services/IDialogService.cs`
- `src/Softwareschmiede.App/Services/WpfDialogService.cs`
- `src/Softwareschmiede.App/Services/WpfApplicationRestartService.cs`
- `src/Softwareschmiede.App/App.xaml.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathSwitchService.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathConfigurationService.cs`
- `src/Softwareschmiede/Infrastructure/Data/PendingDatabaseCopyProcessor.cs`
