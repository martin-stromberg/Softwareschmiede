# Plan-Check: Audit-Einsicht über das Menü

Stand: 2026-12-26

## Ergebnis

**Status:** Plan freigegeben. Er deckt die fünf Akzeptanzkriterien vollständig ab, nutzt vorhandene Infrastruktur und benennt den kritischen Datenbestand präzise.

## Prüfung gegen die Anforderung

| Prüfpunkt | Ergebnis |
|---|---|
| Verwendung des vorhandenen Ribbon-/Menüsystems | Erfüllt: vorhandene Gruppe `Projekt`, kein neues Menüsystem |
| Entfernung der permanenten Liste und des Filters | Erfüllt: kompletter Inlineblock und ViewModel-Datenpflege werden entfernt |
| Kein toter Bereich | Erfüllt: Orchestrierungskachel endet nach Pause; Negativ-/Screenshotprüfung geplant |
| Vollständige filterbare Einsicht | Erfüllt: gleiche Datenquelle, gleiches Mapping, Filter ohne Anwenden-Schaltfläche |
| Datenquelle und Datenerfassung unverändert | Erfüllt: `ListAuditAsync`, `ProjectOrchestrationAuditEntry` und alle Schreibpfade bleiben unverändert |
| Übersetzte Werkzeug-/Ergebnisnamen | Erfüllt: vorhandenes Mapping und bestehende Tests bleiben maßgeblich |
| Überlebende Elemente bleiben funktional | Erfüllt: bestehender konsolidierter E2E behält Chat, Prompt, Pause und Status |
| Schritt-15-Koexistenz | Erfüllt soweit ohne Schritt-15-Code möglich: chirurgische XAML-Änderung und kein Umbau der umliegenden Container |
| de/en-Lokalisierung | Erfüllt: neue sichtbare Texte werden als resx-Schlüssel geplant |
| Timeline-spezifische Lokalisierung | Erfüllt: kein Planbestandteil |
| Stitch-Redesign für umschließende Fläche | Erfüllt: bestehende Theme-Brushes, Karten-/Abstandssystem und Ribbon-Controls |
| FlaUI-Konsolidierung | Erfüllt: bestehender Test wird angepasst, nicht zerlegt |

## Kritische Einzelprüfungen

1. **Echte Entkopplung statt nur Verstecken:** Der Plan entfernt die Auditabfrage aus dem permanenten Projektrefresh und verlagert sie in ein dialogeigenes ViewModel. Dadurch entsteht keine versteckte Dauerpräsenz.
2. **Keine Parallel-EF-Gefahr:** Die serielle Nachlaufsteuerung ist notwendig, weil ein filternder Nutzer schneller tippen kann als SQLite-Abfragen enden. Das ist ein kleiner, angemessener Aufwand.
3. **Modalität:** Ein modaler Dialog ist zulässig („Dialog- oder Ansichtsfläche") und deckt sich mit den bestehenden projektbezogenen Dialogen. Nicht-modal wäre komfortabler, aber nicht gefordert und würde Lebenszyklus/Mehrfachfenster komplexer machen.
4. **Permission-Entscheidungen:** Der Bestandsbefund zeigt eine begriffliche Spannung im Projektplan: Schritt-12-Permission-Entscheidungen liegen als kuratierte Transkript-/Host-Updates vor, nicht als Zeilen der bestehenden Audit-Tabelle. Der Plan folgt der ausdrücklichen harten Vorgabe, Datenquelle und Datenerfassung nicht zu verändern. Diese Konservierung muss im Abschlussbericht transparent benannt werden.
5. **Button-Platzierung:** Die Gruppe `Projekt` ist fachlich plausibel. Die Breite der Gruppe wächst um einen LargeButton; das Ribbon ist horizontal angelegt und die Dialogabnahme prüft die sichtbare Bedienbarkeit real.

## Testbedarf

Der geplante Testbedarf ist ausreichend und risikoadäquat:

- Unit-/Integrationstest des neuen ViewModels mit echter SQLite-Quelle,
- bestehender Datenquellenfiltertest bleibt unverändert,
- realer konsolidierter FlaUI-E2E mit Negativprüfung der Hauptansicht, Ribbon-Klick, Dialogfilter und Screenshots,
- reguläre und OS-Interface-Lane gemäß Projektregeln,
- Formatprüfung und Sichtprüfung.

## Empfehlung

Umsetzung kann beginnen. Besonders zu prüfen sind im Code-Review:

- keine sichtbaren hartkodierten Texte im neuen Dialog,
- kein verbliebener audit-spezifischer Zustand im permanenten `ProjectDetailViewModel`-Refresh,
- sauberer Abbruch/Dispose des Dialog-ViewModels,
- keine versehentliche Änderung produktiver Audit-Schreibpfade.
