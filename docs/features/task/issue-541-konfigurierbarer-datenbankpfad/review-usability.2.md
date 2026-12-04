# Usability-Review

## Ergebnis

**Status:** Keine Befunde

## Befunde

Keine. Alle vier Befunde aus Runde 1 sind aus Anwendersicht behoben; die in Iteration 2 neu eingeführten Texte sind verständlich und konsistent.

### Verifikation der Runde-1-Befunde

1. **Pfad-Eingabe (Runde 1: freie technische Pfadeingabe, keine %LocalAppData%-Expansion)** — Behoben bzw. jetzt vertretbar: Umgebungsvariablen werden beim Speichern expandiert (`SettingsViewModel.cs:1066-1072`) und der expandierte Wert sichtbar in das Feld zurückgeschrieben (`SettingsViewModel.cs:1079-1085`), sodass die Anzeige nicht vom gespeicherten Wert abweicht. Direkt unter dem Eingabefeld steht ein Hilfetext mit exakt dem Hauptanwendungsfall als kopierfertigem Beispiel: „Beispiel: %LocalAppData%\Softwareschmiede\softwareschmiede.db — Umgebungsvariablen werden beim Speichern aufgelöst.“ (`SettingsView.xaml:361-365`). Eine nicht-technische Anwenderin, die auf den produktiven Datenbestand zugreifen will, kann den Beispielpfad unverändert übernehmen. Die Validierungsmeldungen sind laienverständlich und handlungsorientiert (Pflichtfeld, absoluter Pfad, Endung „.db“, ungültige Zeichen — `SettingsViewModel.cs:1023-1064`). Der bestätigte Verzicht auf einen Ordnerbrowser ist unter diesen Umständen zumutbar, zumal ein Dateipfad hier nicht interne Kennung, sondern der eigentliche Gegenstand der Einstellung ist. Verbleibende Einschränkung (kein Befund, reine Information): Wer einen *anderen* als den Beispielpfad nutzen will, muss ihn weiterhin von Hand eintippen; eine Dateiauswahl wäre komfortabler, ist aber als Scope-Ausschluss bestätigt.
2. **Neustart-Dialog mit wirkungslosem „Nein“** — Behoben: Der Dialog ist jetzt eine echte Ja/Nein-Frage „Jetzt neu starten?“ und erklärt die Konsequenz vorab: „Die Änderung des Datenbankpfads ist gespeichert und wird erst nach einem Neustart wirksam. Dieses Fenster arbeitet bis dahin mit dem bisherigen Datenbestand.“ (`SettingsViewModel.cs:1132-1134`). Beide Zweige wirken: „Ja“ startet neu, „Nein“ bestätigt mit der Erfolgsmeldung „Settings gespeichert. Der neue Datenbankpfad wird beim nächsten Start der Anwendung wirksam.“ (`SettingsViewModel.cs:1135-1138`) — die Anwenderin erfährt also auch nach der Wahl noch einmal ausdrücklich, was „Nein“ bedeutet hat. Schlägt der Neustart fehl, gibt es eine handlungsorientierte Fehlermeldung mit manueller Alternative (`SettingsViewModel.cs:1142`).
3. **Technische Begriffe** — Behoben: Die Auswahloptionen heißen jetzt „Automatisch getrennt (Standard)“ und „Eigener Speicherort“ (`DatabasePathModeOption.cs:16-17`). Der Erklärtext (`SettingsView.xaml:335`) verwendet Alltagssprache („normale Version und die Testversion“, „eigener Datenbestand“), nennt die Neustart-Wirkung, den Installationsbezug und ersetzt den früheren Mehrinstanz-/SQLite-Hinweis durch eine handlungsorientierte Empfehlung: „Andere bereits geöffnete Softwareschmiede-Fenster wechseln nicht automatisch und arbeiten bis zu ihrem Neustart mit ihrem bisherigen Datenbestand — schließen Sie sie daher am besten vor dem Wechsel.“ Die Begriffe „Release-Art“ und „SQLite-Sperrverhalten“ kommen in der Oberfläche nicht mehr vor.
4. **Rohe technische Fehlerdetails nach fehlgeschlagener Übernahme** — Behoben: `BuildDatabaseCopyFailureUserMessage` (`App.xaml.cs:166-183`) bildet die Fehlerursache auf verständliche, handlungsorientierte Anleitungen ab (z. B. „Das vorherige Programmfenster konnte nicht rechtzeitig beendet werden. Bitte schließen Sie alle Softwareschmiede-Fenster und starten Sie die Anwendung erneut.“), erklärt den Systemzustand („Die bisherige Konfiguration wurde beibehalten; die Anwendung arbeitet mit dem bisherigen Datenbestand.“) und verweist technische Details ins Protokoll statt in die Oberfläche. Gleiches gilt für die Wechsel-Fehler im Einstellungsdialog: `TechnicalDetails` wird nur ins Log geschrieben (`SettingsViewModel.cs:1151-1157`), die sichtbaren Meldungen aus `DatabasePathSwitchService.cs:135,154,193` sind laienverständlich und nennen den nächsten Schritt („Bitte wählen Sie einen anderen Speicherort oder prüfen Sie die Berechtigungen.“).

### Frisch geprüfte Iteration-2-Texte

- **Cancel-Meldung „Settings gespeichert. Der Datenbankpfad wurde nicht geändert.“** (`SettingsViewModel.cs:1126`) — Verständlich und zutreffend: Der Dialog selbst erklärt „Abbrechen“ bereits als „Der Wechsel wird nicht durchgeführt“ (`SettingsViewModel.cs:1099`), und die Meldung unterscheidet sauber zwischen den übrigen gespeicherten Einstellungen und dem unveränderten Datenbankpfad. Die Eingabefelder werden dabei auf den gespeicherten Stand zurückgesetzt (`SettingsViewModel.cs:1122-1125`), sodass Anzeige und Wirkzustand übereinstimmen.
- **Drei-Wege-Dialog** — Unverändert verständlich: „Übernehmen“ / „Frisch starten“ / „Abbrechen“ sind als beschriftete Schaltflächen unterscheidbar (`DatabaseCopyDecisionDialog.xaml:35-48`), die Aufzählung im Nachrichtentext erklärt jede Konsequenz in einem Satz (`SettingsViewModel.cs:1096-1099`), und der genannte Quellpfad ist hier kein technisches Detail, sondern die für die Entscheidung nötige Information.
- **Label-Konsistenz** — Konsistent: Auswahl „Eigener Speicherort“, Feldbeschriftung „Datenbankdatei am eigenen Speicherort“ (`SettingsView.xaml:352`), Validierungsmeldungen und Fehlermeldungen verwenden durchgehend dieselbe Begrifflichkeit („Eigener Speicherort“, „Speicherort“, „Datenbankpfad“). Das Pfadfeld ist im Automatik-Modus deaktiviert (`SettingsView.xaml:357`, `SettingsViewModel.cs:163`), was den Zusammenhang ohne Erklärung vermittelt. Die reine Anzeige „Wirksamer Pfad“ (`SettingsView.xaml:371-379`) macht den aktuellen Zustand auch im Automatik-Modus nachvollziehbar.

## Geprüfte Interaktionen

Liste der aus der Anforderung geprüften Benutzerinteraktionen:

- Datenbankpfad-Konfiguration in den Einstellungen finden und den Modus auswählen → unauffällig (laienverständliche Labels und Erklärtext)
- Spezifischen Datenbankpfad angeben bzw. ändern → unauffällig (kopierfertiges Beispiel, Expansion von Umgebungsvariablen mit Rückschreiben, verständliche Validierung; Einschränkung ohne Ordnerbrowser bestätigt und unter diesen Umständen zumutbar)
- Änderung über „Speichern“ bestätigen → unauffällig
- Ungültigen oder leeren Pfad korrigieren → unauffällig (handlungsorientierte Validierungsmeldungen)
- Wechseldialog „bisherige Datenbank übernehmen?“ beantworten → unauffällig
- Wechsel im Drei-Wege-Dialog abbrechen → unauffällig (inkl. neuer, verständlicher Cancel-Meldung)
- Zielpfad mit bereits vorhandener Datenbank verwenden → unauffällig (keine unnötige Abfrage)
- Neustart-Entscheidung treffen → unauffällig (echte Ja/Nein-Entscheidung, beide Zweige wirksam und erklärt)
- Hinweise zu Neustart und parallel laufenden Instanzen verstehen → unauffällig (handlungsorientierte Empfehlung statt Fachbegriffen)
- Fehlschlag der Datenbankübernahme nach dem Neustart verstehen → unauffällig (verständliche Handlungsanleitung, technische Details nur im Protokoll)

## Geprüfte Dateien

Liste aller geprüften UI- und unmittelbar aktionswirksamen Dateien:

- `src/Softwareschmiede.App/Views/SettingsView.xaml`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml`
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/DatabaseCopyDecisionDialogViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/DatabasePathModeOption.cs`
- `src/Softwareschmiede.App/Services/WpfDialogService.cs`
- `src/Softwareschmiede.App/App.xaml.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathSwitchService.cs`
