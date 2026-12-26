# Usability-Review — Schritt 19 (Isolationsbruch / Dauerfehler-Eskalation)

**Stand:** 2026-12-26
**Grundlage:** Sichtprüfung aller 18 Abnahme-Screenshots (jedes einzeln mit dem Bildlesewerkzeug
geöffnet) plus Lektüre der finalen Meldungstexte de/en.

## Befund der zentralen neuen Meldungen

### Eskalierte Dauerfehler-Rahmung (`orch-escalation-visible.png`)

- Die Rahmung unterscheidet den terminalen Konfigurationsfehler klar von der transitorischen
  Sessionfehler-Rahmung (Kontrastnachweis `orch-switch-fault-visible.png`): „Dauerhafte
  Verarbeitungsunterbrechung" statt „Sessionfehler", mit den drei beruhigenden und zugleich
  handlungsleitenden Fakten: nicht transient, nichts geht verloren, Selbstheilung nach
  Ursachenbehebung ohne manuelle Wiederholung. **Verständlich und handlungsleitend.**
- Der technische Detailteil nennt Ursache und konkrete Abhilfe (explizite Executable-Konfiguration).
  Der Wiederholungszähler erscheint in Rahmung und Detail je einmal — bewusst akzeptierte
  Selbsthaltigkeit des Detailtexts (siehe review-code.md), im seltenen Fehlerzustand vertretbar.
- Layout: Der lange rote Fehlertext bricht sauber innerhalb der Containerbreite um; keine
  abgeschnittenen Zeichen, kein Überlauf über den Fensterrand (zusätzlich CI-seitig durch
  `AssertWithinWindow` abgesichert). **Kein Mangel.**

### Verschmutzungswarnung (Textebene)

- Die Warnung (`Orch_PathPollutionWarningFormat`) folgt der Schritt-für-Schritt-Abhilfe:
  Sicherung des aktuellen Werts, gezieltes Entfernen nur der session-internen Einträge unter
  Wahrung der echten Devin-Installation, vollständiger Neustart, explizite Konfiguration.
  Die Reihenfolge ist sicherheitsorientiert (Sicherung zuerst) und benennt die Fallstricke
  (echte Installation muss bestehen bleiben; Prozesserbtheit erfordert vollständigen Neustart).
  **Verständlich für den technischen Anwenderkreis des Produkts.**
- Eine produktive Beleganzeige der Warnung konnte in dieser Session nicht bebildert werden:
  Der HKCU-Benutzer-PATH der Verifikationsmaschine war zum Prüfzeitpunkt bereits unverschmutzt.
  Die Darstellung ist durch dieselbe Fehlerbereichs-Fläche gedeckt, die im Eskalations-Screenshot
  nachgewiesen ist; der Textbaustein selbst ist durch ViewModel-Tests belegt. **Restnachweis offen,
  risikoarm** (reiner Textbaustein in bereits abgenommener Anzeigefläche).

### Selbstheilung (`orch-escalation-healed.png`)

- Nach dem Verbrauch der armierten Faults: Status „Aktiv", keine Fehleranzeige mehr, Chat enthält
  die Transkript-Historie ohne Flut. Der Übergang Fehler → Gesundheit ist ohne manuellen Eingriff
  eingetreten — das Kernversprechen des Wiederanlaufs ist sichtbar erfüllt. **Bestanden.**

## Übrige Sichtprüfung

Alle weiteren 15 Screenshots (Session-Verlauf, Zwischenprompts, 64-KiB-Ablehnung, Pause/Warteschlange,
Audit-Dialog mit Filter, Pluginwechsel) zeigen vollständige Layouts ohne Beschnitt, ohne Überlauf,
mit lesbaren Texten im dunklen Theme. Der Audit-Dialog (900×620) zeigt filterbare Einträge mit
sauberem Umbruch. **Keine Mängel.**

## Ergebnis

Keine offenen Usability-Mängel. Ein während der Verifikation gefundener Mangel (doppelt gerahmte
Meldung) wurde vor dieser Review behoben; die Neufassung ist im finalen Screenshot belegt.
Einzige dokumentierte Einschränkung: Die Verschmutzungswarnung ist text- und testseitig belegt,
jedoch nicht mit einem produktiven Beleg-Screenshot (Maschine bereits unverschmutzt).
