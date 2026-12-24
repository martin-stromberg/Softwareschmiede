# Usability-Review — Schritt 7: Verarbeitungsmodus-Schalter

## Grundlage

Geprüft wurden die implementierte `SettingsView.xaml`, die ViewModel-Texte in `SettingsViewModel.cs`, der reale FlaUI-Ablauf und die drei einzeln geöffneten Abnahme-Screenshots:

- `screenshots/settings-mode-classic.png`
- `screenshots/settings-mode-smart-denied.png`
- `screenshots/settings-mode-smart.png`

## Bewertung

### Verständlichkeit

- Die beiden Modusbezeichnungen **„Klassische Überwachung“** und **„Smarte Orchestrierung“** sind fachlich unterscheidbar und entsprechen exakt der Anforderung.
- Der klassische Hinweis erklärt knapp, dass Beobachtungsweg, Kontomodus, Keyword und Prompt-Anhänge wirksam bleiben.
- Der smarte Hinweis benennt den projektverankerten Copilot-Charakter und sagt ausdrücklich, dass klassischer Pull-/Inbox-Abruf sowie klassische Dimensionen außer Kraft sind und es auch bei Serverausfall keinen Fallback gibt.
- Der Gate-Hinweis nennt die Voraussetzungen bereits vor dem Speichern; bei Verweigerung werden alle erkannten Gründe als Bullet-Text angezeigt. Die Meldungen sind handlungsorientiert (Remote-Übersicht/GitHub-App abschließen, Migration prüfen, Konflikte auflösen, zertifizierte CLI bereitstellen).
- Der Laufzeitfehler ist als „Offener Fehler seit …“ sichtbar und wiederholt den wichtigen Satz, dass kein klassischer Fallback aktiviert wird.
- Der Promptbereich erklärt Zweck, 64-KiB-UTF-8-Grenze und zeigt den aktuellen Byteverbrauch; das ist verständlicher als eine reine Zeichenbegrenzung.

### Layout und Bedienbarkeit

- Die Auswahl steht oben im Panel „Aufgaben ausführen“ und damit vor den abhängigen Details — die Reihenfolge entspricht dem mentalen Modell „erst Modus, dann modusspezifische Optionen“.
- Modusfremde klassische Einstellungen werden im smarten Modus ausgeblendet statt nur deaktiviert. Das reduziert Fehlinterpretationen; die Persistenz bleibt dennoch erhalten.
- Der Paneltitel zeigt im wirksamen smarten Zustand „aktiviert (smart)“ und basiert auf dem persistierten Modus, nicht auf einer ungespeicherten Auswahl. Das verhindert falsche Statuserwartungen.
- Das Fehlerbanner besitzt Textumbruch. Der frühere Befund, dass der Banner horizontal aus dem Fenster lief, ist im Screenshot `settings-mode-smart-denied.png` behoben.
- Alle drei Screenshots zeigen lesbare, nicht überlappende Inhalte innerhalb der Fenstergrenzen. Der E2E sichert das zusätzlich durch Bounding-Box-Assertions.

### Fehler- und Übergangsverhalten

- Eine verweigerte smarte Aktivierung verändert den wirksamen Modus nicht; die UI kann anschließend ohne inkonsistenten Halbzustand weiterverwendet werden.
- Der Übergangstext **„Abschluss findet statt“** ist kurz, eindeutig und exakt wie gefordert.
- Der Rückwechsel erklärt nicht jedes Implementierungsdetail in der Oberfläche, verhindert aber die beiden wichtigsten Fehlvorstellungen: kein Fallback bei Serverfehler und kein Verlust klassischer Einstellungen. Die ausführliche Erklärung ist in der Hilfe dokumentiert.

## Geringfügige Beobachtung (kein Blocker)

Die Gate-Texte können bei mehreren fehlenden Voraussetzungen lang werden. Durch Umbruch und scrollbaren Einstellungsbereich bleiben sie lesbar und im Fenster; eine Kürzung würde die geforderte Handlungsorientierung schwächen. Keine Änderung erforderlich.

## Ergebnis

**Bestanden.** Die Oberfläche ist verständlich, ehrlich über harte Konsequenzen, ohne erkannte Layoutverletzung und deckt die geforderten positiven wie verweigerten Pfade ab.
