# Usability-Review

## Ergebnis

**Status:** Befunde vorhanden

## Befunde

### DatabaseCopyDecisionDialog.xaml (Drei-Wege-Dialog „Datenbankübernahme")

- **Erreichbarkeit** — Die im XAML-Kommentar (`DatabaseCopyDecisionDialog.xaml:45-47`) dokumentierte Schutzabsicht „kein IsDefault, damit keine der drei Alternativen versehentlich allein durch ENTER ausgelöst wird" wird durch das tatsächliche WPF-Tastaturverhalten nicht erreicht: Nach Microsoft-Dokumentation zu `ButtonBase` löst ENTER den Click aus, **sobald eine Schaltfläche den Fokus hat** — unabhängig von `IsDefault`. Da „Übernehmen" als erste Schaltfläche in der Tab-Reihenfolge (`DatabaseCopyDecisionDialog.xaml:35`) den initialen Fokus erhält, genügt ein einziges, unbedachtes ENTER unmittelbar nach dem Öffnen des Dialogs, um die Datenbankkopie inklusive anschließendem Neustart auszulösen. Muskelgedächtnis-ENTER („Dialog mit ENTER bestätigen") ist bei Laien ein realistisches Verhalten, und der Fokusrahmen ist für Mausanwender gar nicht sichtbar. Die Konsequenz ist glücklicherweise die mildeste der drei Optionen (Kopie statt Verschieben, Quelle bleibt erhalten, Wechsel ist über die Einstellungen umkehrbar) — trotzdem ist die ENTER-Wirkung derzeit ein nicht beabsichtigtes, undokumentiertes Verhalten statt einer bewussten Designentscheidung. Positiv: ESC = Abbrechen über `IsCancel=True` ist konsistent zum Fenster-Schließen (X-Schaltfläche, deren Initialwert ebenfalls `Cancel` ist, `WpfDialogService.cs:40`) und damit die sichere, eindeutige Tastatur-Abbruchmöglichkeit.

  Empfehlung: Die ENTER-Wirkung zu einer bewussten Entscheidung machen — entweder (a) initialen Fokus explizit auf „Abbrechen" setzen oder ENTER im Dialog explizit ignorieren, damit die dokumentierte Schutzabsicht tatsächlich gilt, oder (b) den Ist-Zustand als gewollt akzeptieren und den Kommentar korrigieren: ENTER auf der ersten/fokussierten Schaltfläche „Übernehmen" ist fachlich vertretbar, weil die Kopie nicht-destruktiv ist. Variante (a) ist aus Usability-Sicht vorzuziehen, weil der Dialog bewusst drei unterschiedliche Datenkonsequenzen anbietet und eine versehentliche Auslösung auch eines reversiblen Wechsels den Anwender verwirrt (unerwarteter Neustart-Dialog).

### SettingsViewModel.cs / DatabasePathSwitchService.cs (Validierung ungültiger Zeichen)

- **Unerklärte Blockade** — Die Meldungen „Der Datenbankpfad enthält ungültige Zeichen." (`SettingsViewModel.cs:1059`) und „Der Dateiname des Datenbankpfads enthält ungültige Zeichen." (`SettingsViewModel.cs:1066`, in der Service-Variante mit „Bitte prüfen Sie die Eingabe.", `DatabasePathSwitchService.cs:152`) nennen weder das beanstandete Zeichen noch welche Zeichen in Windows-Dateinamen überhaupt verboten sind (`*`, `?`, `"`, `<`, `>`, `|`). Eine nicht-technische Anwenderin kennt die Windows-Dateinamen-Regeln typischerweise nicht und kann aus der Meldung nicht ableiten, *was* sie an ihrer Eingabe ändern muss — sie muss raten. Das ist inkonsistent zur direkt benachbarten Umgebungsvariablen-Meldung (`SettingsViewModel.cs:1047`), die vorbildlich den konkreten beanstandeten Wert nennt („Die Umgebungsvariable „%XYZ%" …"), und zur sonstigen Validierung, die jeweils die konkrete Korrektur benennt („muss ein absoluter Pfad sein", „Endung „.db"").

  Empfehlung: Das konkrete ungültige Zeichen in der Meldung benennen, z. B. „Der Dateiname enthält das Zeichen „?", das in Windows-Dateinamen nicht erlaubt ist. Bitte entfernen oder ersetzen Sie es." — damit ist die Meldung ohne technisches Vorwissen handlungsorientiert.

## Geprüfte Interaktionen

Liste der aus der Anforderung geprüften Benutzerinteraktionen:

- Datenbankpfad-Konfiguration in den Einstellungen finden und den Modus auswählen → unauffällig (unverändert zu Runde 2: laienverständliche Labels „Automatisch getrennt"/„Eigener Speicherort", ausführlicher Erklärtext in `SettingsView.xaml:335`)
- Spezifischen Datenbankpfad angeben bzw. ändern → unauffällig (kopierfertiges Beispiel `%LocalAppData%\Softwareschmiede\softwareschmiede.db` direkt unter dem Eingabefeld, `SettingsView.xaml:361-365`)
- Pfad mit nicht definierter Umgebungsvariable eingeben (neu in Iteration 3) → unauffällig: Die Meldung „Die Umgebungsvariable „%XYZ%" ist nicht definiert oder konnte nicht aufgelöst werden. Bitte prüfen Sie den Datenbankpfad." (`SettingsViewModel.cs:1044-1049`) nennt die konkrete nicht auflösbare Variable — verständlich und ausreichend handlungsorientiert, zumal der Begriff „Umgebungsvariablen" bereits im Hilfetext unter dem Eingabefeld eingeführt wird und nur Anwender betroffen sind, die selbst %-Syntax eingegeben haben. Einzelne %-Zeichen bleiben zulässig: Das Muster `%\w+%` (`SettingsViewModel.cs:31-33`) erfordert Wortzeichen *und* ein schließendes Prozentzeichen, sodass Pfade wie `C:\50% Rabatt\daten.db` unverändert passieren; der legitime Restfall eines Verzeichnisses, das zufällig exakt `%name%` heißt, ist ein bewusst dokumentierter, seltener Kompromiss.
- Pfad mit ungültigen Zeichen eingeben (neu in Iteration 3) → **Befund vorhanden** (siehe oben: Zeichen wird nicht benannt, keine Korrekturhilfe)
- Änderung über „Speichern" bestätigen → unauffällig (Datenbankpfad-Wechsel wird zuletzt abgearbeitet, sodass alle übrigen Einstellungen bereits persistiert sind, `SettingsViewModel.cs:1006-1008`)
- Wechseldialog „bisherige Datenbank übernehmen?" beantworten → unauffällig: Die drei Optionen „Übernehmen"/„Frisch starten"/„Abbrechen" werden im Nachrichtentext jeweils mit ihrer Konsequenz in einem Satz erklärt (`SettingsViewModel.cs:1118-1123`); der genannte Quellpfad ist hier keine interne Kennung, sondern die für die Entscheidung nötige Information
- Wechseldialog per Tastatur bedienen (neu in Iteration 3: IsCancel/kein IsDefault) → **Befund vorhanden** (siehe oben: ENTER wirkt entgegen der dokumentierten Schutzabsicht; ESC-Abbrechen selbst ist korrekt und konsistent)
- Wechsel im Drei-Wege-Dialog abbrechen → unauffällig (Felder werden auf gespeicherten Stand zurückgesetzt, ehrliche Meldung „Settings gespeichert. Der Datenbankpfad wurde nicht geändert.", `SettingsViewModel.cs:1144-1149`)
- Neustart-Entscheidung treffen → unauffällig (echte Ja/Nein-Frage, beide Zweige erklärt und wirksam; Fehlermeldung bei fehlgeschlagenem Neustart nennt manuelle Alternative, `SettingsViewModel.cs:1155-1166`)
- Fehlschlag der Datenbankübernahme nach dem Neustart verstehen → unauffällig (verständliche Handlungsanleitungen je Ursache, Systemzustand „bisherige Konfiguration beibehalten" erklärt, technische Details nur im Protokoll, `App.xaml.cs:166-183`)
- Zielpfad nicht beschreibbar → unauffällig (handlungsorientiert: „Bitte wählen Sie einen anderen Speicherort oder prüfen Sie die Berechtigungen.", `DatabasePathSwitchService.cs:164`; der konkrete Verzeichnispfad ist hier sinnvolle Information, keine interne Kennung)

## Geprüfte Dateien

Liste aller geprüften UI- und unmittelbar aktionswirksamen Dateien:

- `src/Softwareschmiede.App/Views/SettingsView.xaml`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml.cs`
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/DatabaseCopyDecisionDialogViewModel.cs`
- `src/Softwareschmiede.App/Services/WpfDialogService.cs`
- `src/Softwareschmiede.App/App.xaml.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathSwitchService.cs`
