# Dialog- und Lokalisierungsinfrastruktur

## Dialoginfrastruktur

- `src/Softwareschmiede.App/Services/IDialogService.cs` abstrahiert alle eigenen Dialoge für MVVM.
- `src/Softwareschmiede.App/Services/WpfDialogService.cs` erzeugt konkrete WPF-Fenster auf dem UI-Dispatcher und setzt `Owner = Application.Current.MainWindow`.
- Beispiel für einfache read-only Dialogfläche: `OpenTodosDialog.xaml` mit `OpenTodosDialogViewModel`, Owner und modalem `ShowDialog`.
- Beispiel für nicht-modales Diagnosefenster: `ShowConsoleTestDialogAsync`. Für den Audit-Dialog ist eine modale, fokussierte Lesefläche ausreichend und konsistent mit den übrigen projectbezogenen Dialogen.

Eine neue Methode im bestehenden `IDialogService` reicht daher aus; es wird keine neue Menü- oder Dialoginfrastruktur erfunden.

## Lokalisierung

- `src/Softwareschmiede.App/Localization/UiStrings.resx` ist die neutrale deutsche Ressource.
- `src/Softwareschmiede.App/Localization/UiStrings.en.resx` ist die englische Satellitenressource.
- `UiStrings.Get` liefert lokalisierte Texte bzw. den Schlüssel als sichtbaren Fehlverweis.
- XAML nutzt `{loc:Loc Schlüssel}` über `LocExtension`.
- Bereits vorhandene Audit-Schlüssel: `Orch_AuditTitle`, `Orch_AuditFilterHint`, `Orch_AuditErrorCodeFormat`, `Common_Refresh`.
- Ein Schließen-Text ist nicht als gemeinsamer Schlüssel vorhanden; für die neue Dialogfläche wird ein lokalisierter `Common_Close`-Schlüssel benötigt.
- Vorhandene Tests prüfen de/en-Schlüsselgleichstand und echte Übersetzungen zentraler Projektchat-Schlüssel.

## Stitch-/Theme-System

Die relevanten Oberflächen nutzen dynamische Theme-Ressourcen statt fester Farben:

- `SurfaceBrush` für Dialog-/Kartenflächen
- `BackgroundBrush` für vertiefte Eingabe-/Listenflächen
- `BorderBrush` für Konturen
- `PrimaryTextBrush`, `SecondaryTextBrush`, `DisabledTextBrush`
- `AccentBrush`, `SuccessBrush`, `ErrorBrush`

Die neue Audit-Dialogfläche kann daher ohne neue Theme-Ressourcen im abgenommenen Schritt-10-System bleiben.
