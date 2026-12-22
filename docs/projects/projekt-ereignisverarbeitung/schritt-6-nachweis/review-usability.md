# Usability-Review

## Ergebnis

**Status:** Keine offenen Befunde. Zwei kleinere Verständlichkeitsbefunde aus dieser Reviewiteration wurden vor dem Abschluss behoben.

Geprüft wurden die sichtbaren Texte und Interaktionspfade in `SettingsView.xaml`, `ProjectDetailView.xaml`, die handlungsleitende DF-4-Meldung sowie die Hilfeseiten. Es handelt sich überwiegend um statische erklärende Texte in bestehenden Oberflächen; ein neuer Navigations- oder Bedienfluss entsteht nicht.

## Geprüfte Interaktionen

- **Klassische Prompt-Anhänge verstehen** → unauffällig. Die Bereichsüberschrift und jede der fünf Feldüberschriften tragen den eindeutigen Zusatz „wirkt nur im klassischen Modus“. Der Einleitungstext erklärt zusätzlich, dass die Anhänge im smarten Modus weder ausgewertet noch migriert werden und dass dort der Orchestrierungs-Prompt gilt. Damit ist auch ohne interne Schlüsselkenntnis erkennbar, warum diese Texte im smarten Betrieb keine Wirkung haben.
- **Globalen Orchestrierungs-Prompt pflegen** → unauffällig nach Korrektur. Der Hinweis beschreibt Verankerung im Agentenprofil und Batch, die Wirksamkeit erst beim nächsten Sessionstart, die 64-KiB-Grenze und die Pflichtbedingung. Die final verwendete Weder-noch-Formulierung sagt korrekt, dass die Aktivierung nur dann blockiert ist, wenn beide möglichen Regelwerksorte leer sind — nicht bereits dann, wenn nur einer leer ist.
- **Skill-Ablage finden** → unauffällig nach Korrektur. Der Einstellungshinweis nennt jetzt nicht nur den Skillnamen, sondern auch den konkreten Ablageort `%USERPROFILE%\.agents\skills\softwareschmiede-scm-events\SKILL.md` und sagt ausdrücklich, dass die Anwendung die Datei nur liest. Das verhindert die falsche Erwartung appseitigen Skill-Authorings. Technische Bezeichner stehen in deutschen Anführungszeichen statt als für WPF unpassende Markdown-Backticks.
- **Projektbezogenen Prompt pflegen** → unauffällig. Die Projektdetailansicht erklärt leer als „kein zusätzlicher Prompt“, die Kombination mit dem globalen Prompt und die Konsequenz bei fehlendem Regelwerk. Der Bytezähler und die bestehende 64-KiB-Ablehnung bleiben unverändert sichtbar.
- **Aktivierung ohne Regelwerk** → unauffällig. Die Meldung nennt die Ursache („kein wirksames Orchestrierungsregelwerk“) und beide zulässigen Behebungsorte (global in den Einstellungen oder projektbezogen im Projekt). Der Schalter wird nicht trotzdem persistiert; der Anwender erhält also keine scheinbar erfolgreiche, aber funktionslose Aktivierung.
- **Bereits aktivierter Bestand ohne nachträglich entferntem Regelwerk** → unauffällig. Derselbe behebbare Text erscheint als Laufzeitbefund; die Ereignisse bleiben vorgehalten statt verworfen zu werden. Das ist für den Anwender sicherer und erklärbarer als eine endgültige Ablehnung.
- **Pause vs. Deaktivierung vs. fehlendes Regelwerk** → unauffällig. Die drei Zustände bleiben begrifflich getrennt: Pause ist vorübergehend, Deaktivierung endgültige Nichtaufnahme neuer Ereignisse, fehlendes Regelwerk ein behebbarer Konfigurationsbefund. Die Hilfetexte wurden entsprechend präzisiert.

## In der Review behobene Befunde

1. **Ambige Pflichtformulierung** — „ohne globalen oder projektbezogenen Prompt“ war mehrdeutig. Korrigiert zu „wenn weder ein globaler noch ein projektbezogener Prompt gefüllt ist“.
2. **Technische Markdown-Notation und fehlender Ablagepfad** — Backticks waren in der WPF-Oberfläche wörtlich sichtbar und der konkrete Skill-Ablageort fehlte am Pflegeort. Korrigiert mit deutscher Typografie und vollständigem Pfad.

## Bewusst akzeptierte Usability-Eigenschaften

- Der Hinweis unter dem globalen Orchestrierungs-Prompt ist ein langer erklärender Text. Das ist für eine sicherheits- und verhaltensrelevante erweiterte Einstellung vertretbar; die Informationen sind nicht redundant, sondern decken Pflicht, Verankerung, Snapshot-Zeitpunkt und Skill-Ablage ab. Eine Aufsplittung in zusätzliche UI-Blöcke wäre möglich, ist aber für diesen Schritt nicht erforderlich.
- Die Kennzeichnung jeder einzelnen Anhangsüberschrift ist bewusst redundant. Gerade diese Redundanz macht die Modusbeschränkung auch dann unmissverständlich, wenn der Einleitungstext überlesen wird.

## Nachweis

Die verbindlichen Texte sind durch `OrchestrationPromptUiTextTests` quellnah abgesichert. Eine neue FlaUI-E2E-Sichtprüfung wurde nicht als erforderlich bewertet, weil kein neuer Benutzerfluss und keine neue Interaktion entsteht; die bestehende konsolidierte Orchestrierungs-E2E wurde jedoch DF-4-kompatibel aktualisiert.
