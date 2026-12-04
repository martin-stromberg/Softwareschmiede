# Usability-Review

## Ergebnis

**Status:** Keine Befunde

## Befunde

Keine. Dies ist ein Fortsetzungslauf (Runde 4): Beide Befunde aus Runde 3 (`review-usability.3.md`) sind behoben, und die vier im Fortsetzungsauftrag benannten neuen/geänderten Aspekte sind aus Anwendersicht unauffällig. Die Nachweise im Einzelnen:

### Nachprüfung der Altbefunde aus Runde 3

**1. Drei-Wege-Dialog: ENTER-Verhalten (Altbefund „Erreichbarkeit") — behoben.**

Der initiale Fokus liegt jetzt explizit auf „Abbrechen" (`DatabaseCopyDecisionDialog.xaml.cs:21`: `Loaded += (_, _) => CancelButton.Focus();`). Damit ist das Tastaturverhalten jetzt konsistent und sicher:

- **ENTER unmittelbar nach dem Öffnen** löst die folgenloseste Option „Abbrechen" aus — kein unbeabsichtigter Kopiervorgang, kein unerwarteter Neustart. Muskelgedächtnis-ENTER ist damit entschärft.
- **ESC** wirkt über `IsCancel=True` (`DatabaseCopyDecisionDialog.xaml:55`) identisch — dieselbe Option wie ENTER und wie das Fenster-Schließen (X). Alle drei „schnellen" Tastatur-/Fensterwege konvergieren jetzt auf ein und dieselbe sichere Konsequenz: nichts passiert, die Felder werden auf den gespeicherten Stand zurückgesetzt, die ehrliche Meldung „Settings gespeichert. Der Datenbankpfad wurde nicht geändert." (`SettingsViewModel.cs:1172`) erklärt den Zustand.
- Wer bewusst per Tab zu „Übernehmen" oder „Frisch starten" navigiert und dann ENTER drückt, handelt deliberat — das ist Standard-Tastaturverhalten und kein Risiko.
- Der XAML-Kommentar (`DatabaseCopyDecisionDialog.xaml:45-50`) beschreibt das tatsächliche Verhalten jetzt korrekt (kein `IsDefault`, weil ENTER in WPF den fokussierten Button unabhängig davon auslöst; initialer Fokus daher im Code-behind auf „Abbrechen").

**2. Validierungsmeldungen ohne konkrete Korrekturhilfe (Altbefund „Unerklärte Blockade") — behoben.**

Die Meldungen benennen jetzt durchgehend das konkrete beanstandete Element und die Korrektur:

- Ungültiges Zeichen im Pfadanteil: „Der Datenbankpfad enthält das Zeichen „X", das in Windows-Pfaden nicht erlaubt ist. Bitte entfernen oder ersetzen Sie es." (`SettingsViewModel.cs:1064`)
- Ungültiges Zeichen im Dateinamen: „Der Dateiname des Datenbankpfads enthält das Zeichen „X", das in Windows-Dateinamen nicht erlaubt ist. Bitte entfernen oder ersetzen Sie es." (`DatabaseFileNameValidator.cs:39`) — identisch in UI-Validierung (`SettingsViewModel.cs:1077`) und Service-Prüfung (`DatabasePathSwitchService.cs:185`), keine divergierenden Texte mehr.
- Die Meldung ist ohne technisches Vorwissen handlungsorientiert: Die Anwenderin muss die Windows-Dateinamen-Regeln nicht kennen, sie sieht das konkrete Zeichen in ihrer eigenen Eingabe und weiß, was zu tun ist. Das ist jetzt konsistent zur vorbildlichen Umgebungsvariablen-Meldung.

### Nachprüfung der neuen Aspekte dieses Laufs

**3. Neue Meldung zu Gerätenamen (CON.db etc.) — unauffällig.**

„Der Dateiname „CON.db" ist in Windows nicht als Datei verwendbar, weil „CON" ein reservierter Gerätename ist. Bitte wählen Sie einen anderen Dateinamen." (`DatabaseFileNameValidator.cs:43`). Der Begriff „reservierter Gerätename" ist technisch, aber die Meldung erfordert kein Verständnis des Begriffs: Sie nennt den konkreten eigenen Dateinamen, benennt den beanstandeten Namensbestandteil und gibt eine eindeutige, sofort ausführbare Handlungsanweisung (anderen Dateinamen wählen). Betroffen ist ohnehin nur ein Anwender, der seine Datei bewusst „CON" o. ä. nennt — ein seltener, klar abgegrenzter Fall.

**4. Neue Meldung „Verzeichnis am Zielort" — unauffällig.**

„Am Zielpfad „…" existiert bereits ein Verzeichnis. Bitte wählen Sie einen anderen Speicherort oder Dateinamen." (`SettingsViewModel.cs:1089`, konsistent `DatabasePathSwitchService.cs:202`). Laienverständlich (jeder Windows-Anwender kennt den Unterschied Datei/Ordner), nennt den konkreten eigenen Pfad und die Korrektur. Der angezeigte Pfad ist hier die für die Korrektur nötige Information, keine interne Kennung.

**5. „Wirksamer Pfad"-Semantik (Prozessrealität vs. Zielkonfiguration) — unauffällig.**

Die Anzeige „Wirksamer Pfad" zeigt den Pfad, mit dem die laufende Instanz tatsächlich arbeitet (`DatabasePathConfigurationService.cs:19-26`: `ActiveDatabasePath.Current` vor der persistierten Konfiguration), das Eingabefeld die geplante Zielkonfiguration. Diese Differenz ist aus Anwendersicht verständlich und ehrlich, weil drei unabhängige Texte sie erklären und verstärken:

- Der Erklärtext direkt über der Einstellungsgruppe: „Eine Änderung wird erst nach einem Neustart wirksam; Sie können direkt neu starten oder später selbst neu starten." (`SettingsView.xaml:335`)
- Das Label selbst: „Wirksamer Pfad" (`SettingsView.xaml:371`) ist wörtlich korrekt — es ist eben gerade nicht „konfigurierter Pfad".
- Nach dem Speichern ohne Neustart die Erfolgsmeldung: „Settings gespeichert. Der neue Datenbankpfad wird beim nächsten Start der Anwendung wirksam." (`SettingsViewModel.cs:1183`), ergänzt durch den Neustart-Dialog „Dieses Fenster arbeitet bis dahin mit dem bisherigen Datenbestand." (`SettingsViewModel.cs:1179`)

Der Anwender, der die Einstellungen vor dem Neustart erneut öffnet, sieht im Feld seinen gewählten Zielpfad (die gespeicherte, wirksam werdende Konfiguration — korrekt) und darunter den noch wirksamen alten Pfad (die Prozessrealität — korrekt). Beide Angaben sind wahr; die Differenz ist durch die genannten Texte erklärt. Die Alternative (die Anzeige auf den Zielpfad umstellen) wäre die schlechtere Lösung, weil sie über den tatsächlichen Datenbestand täuschen würde — gerade im Dialog „Soll die bisherige Datenbank „{alter Pfad}" übernommen werden?" (`SettingsViewModel.cs:1142`) ist der reale alte Pfad die entscheidungsrelevante Information.

**6. Neuer Ladeindikator in der Projektliste — unauffällig, keine problematische Doppelanzeige.**

Beim initialen Laden können zeitgleich zwei Texte „Wird geladen…" sichtbar sein (`ProjectListView.xaml:42` an `IsLoading` für die Projektkacheln, `ProjectListView.xaml:136` an `IsLoadingRepositories` im Panel „Unzugeordnete Repositories"; beide Ladevorgänge laufen parallel per `Task.WhenAll`, `ProjectListViewModel.cs:158-160`). Das ist aus Anwendersicht vertretbar: Die beiden Indikatoren sind räumlich getrennt und jeweils genau dort positioniert, wo anschließend der zugehörige Inhalt erscheint — der untere steht zudem innerhalb des beschrifteten Panels „Unzugeordnete Repositories" und ist damit eindeutig zugeordnet. Der obere Indikator steht an der Stelle der noch leeren Kachelliste; was dort lädt, ergibt sich aus dem anschließend erscheinenden Inhalt. Keine der beiden Anzeigen ist ein Endlosspinner: Beide werden in `finally`-Blöcken zurückgesetzt (`ProjectListViewModel.cs:178,203`), auch im Fehlerfall verschwindet der Indikator also garantiert, und ein Ladefehler der Projektliste erzeugt zusätzlich eine sichtbare Fehlermeldung. Der identische Wortlaut ist ein kosmetischer Gleichklang, keine Sackgasse und keine Fehlinformation — unterhalb der Befundschwelle.

## Geprüfte Interaktionen

Liste der aus der Anforderung geprüften Benutzerinteraktionen:

- Datenbankpfad-Konfiguration in den Einstellungen finden und den Modus auswählen → unauffällig (unverändert: laienverständliche Labels, ausführlicher Erklärtext in `SettingsView.xaml:335`, inklusive des neuen Hinweises zu parallel geöffneten Fenstern)
- Spezifischen Datenbankpfad angeben bzw. ändern → unauffällig (kopierfertiges Beispiel direkt unter dem Eingabefeld, `SettingsView.xaml:361`)
- Pfad mit nicht definierter Umgebungsvariable eingeben → unauffällig (unverändert zu Runde 3: konkrete Variable wird benannt, `SettingsViewModel.cs:1051`)
- Pfad mit ungültigen Zeichen eingeben → unauffällig (**Altbefund behoben**: Zeichen wird jetzt benannt, handlungsorientierte Korrekturanweisung, `SettingsViewModel.cs:1064`, `DatabaseFileNameValidator.cs:39`)
- Dateiname mit reserviertem Gerätenamen eingeben (neu) → unauffällig (`DatabaseFileNameValidator.cs:43`, verwendet in `SettingsViewModel.cs:1083` und `DatabasePathSwitchService.cs:194`)
- Pfad angeben, an dem bereits ein Verzeichnis existiert (neu) → unauffällig (`SettingsViewModel.cs:1089`, `DatabasePathSwitchService.cs:202`)
- „Wirksamer Pfad"-Anzeige vor dem Neustart interpretieren (neu) → unauffällig (Label wörtlich korrekt, Differenz durch drei Texte erklärt — siehe oben)
- Änderung über „Speichern" bestätigen → unauffällig (unverändert: Datenbankpfad-Wechsel wird zuletzt abgearbeitet, `SettingsViewModel.cs:1010-1012`)
- Wechseldialog „bisherige Datenbank übernehmen?" beantworten → unauffällig (unverändert: drei Optionen mit je einem erklärenden Satz zur Konsequenz, `SettingsViewModel.cs:1142-1145`)
- Wechseldialog per Tastatur bedienen → unauffällig (**Altbefund behoben**: initialer Fokus auf „Abbrechen", ENTER/ESC/X konvergieren auf die folgenloseste Option, `DatabaseCopyDecisionDialog.xaml.cs:21`)
- Wechsel im Drei-Wege-Dialog abbrechen → unauffällig (unverändert: Felder werden auf gespeicherten Stand zurückgesetzt, ehrliche Erfolgsmeldung, `SettingsViewModel.cs:1167-1172`)
- Neustart-Entscheidung treffen → unauffällig (unverändert: echte Ja/Nein-Frage, beide Zweige erklärt; Fehlermeldung nennt manuelle Alternative, `SettingsViewModel.cs:1178-1189`)
- Projektliste beim Start beobachten (neu: Ladeindikator) → unauffällig (positionsgebundene Indikatoren, garantiertes Verschwinden über `finally`, siehe oben)
- Zielpfad nicht beschreibbar → unauffällig (unverändert: handlungsorientiert, `DatabasePathSwitchService.cs:214`)

## Geprüfte Dateien

Liste aller geprüften UI- und unmittelbar aktionswirksamen Dateien:

- `src/Softwareschmiede.App/Views/SettingsView.xaml`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml`
- `src/Softwareschmiede.App/Views/DatabaseCopyDecisionDialog.xaml.cs`
- `src/Softwareschmiede.App/Views/ProjectListView.xaml`
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs`
- `src/Softwareschmiede.App/ViewModels/ProjectListViewModel.cs`
- `src/Softwareschmiede/Infrastructure/Data/DatabaseFileNameValidator.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathSwitchService.cs`
- `src/Softwareschmiede/Application/Services/DatabasePathConfigurationService.cs`
