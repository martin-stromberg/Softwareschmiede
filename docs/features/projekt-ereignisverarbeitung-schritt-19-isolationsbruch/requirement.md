# Anforderung – Schritt 19: Isolationsbruch der Orchestrierungs-Sessions schließen und Wiederanlauf heilen

Anforderungstyp: Fehlerbericht (Issue #604)
Quelle: `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Schritt 19; https://github.com/martin-stromberg/Softwareschmiede/issues/604

## Ausgangslage

Am 2026-12-26 wurde forensisch belegt, dass eine isolierte Orchestrierungs-Session die persistente
Benutzerumgebung verändern konnte: Der Benutzer-PATH (`HKCU\Environment\Path`) enthielt das
bin-Verzeichnis innerhalb der wegwerfbaren Session-Isolation
(`orchestration-sessions\<id>\plugins\devin-acp\home\...\devin\cli\bin`). Dadurch fand der
`DevinNativeExecutableResolver` zwei native devin.exe-Kandidaten und sperrte jeden kontrollierten
Neustart fail-closed — endlos im 5-Minuten-Takt (Backoff-Kappe), ohne ausreichende Eskalation.

## Zu behebende Defekte

1. **Isolationsbruch schließen bzw. erkennen und melden:** Prozesse im Isolationskontext dürfen die
   persistente Benutzerumgebung nicht wirksam verändern — oder die Veränderung wird erkannt, durable
   gemeldet und dem Anwender mit Abhilfeanleitung angezeigt.
2. **Resolver-Robustheit:** Kandidaten innerhalb von `orchestration-sessions\` werden bei der
   host-seitigen automatischen Auflösung nicht akzeptiert; fail-closed bei echter Mehrdeutigkeit bleibt.
3. **Backoff und Eskalation:** Deterministisch identische Neustart-Fehler werden als Dauerfehler
   erkannt; nach wenigen identischen Fehlversuchen erscheint eine eskalierende, in der Projektansicht
   sichtbare Meldung mit Abhilfehinweis; der Neustart wird nicht endlos im gleichen Takt wiederholt.

## Akzeptanzkriterien

1. Nachweis (Test oder reproduzierbare Analyse): Eine isolierte Orchestrierungs-Session kann die
   persistente Benutzer-PATH-Umgebung nicht wirksam verändern, oder eine solche Veränderung wird
   erkannt, durable gemeldet und mit Abhilfeanleitung angezeigt. — `[lokal verifizierbar]`
2. Der Resolver ignoriert Kandidaten innerhalb von `orchestration-sessions\` bei der host-seitigen
   Auflösung; bei exakt einem verbleibenden nativen Kandidaten startet die Orchestrierung auch bei
   vorhandener Session-Kopie; Tests belegen beide Richtungen (fail-closed bei echter Mehrdeutigkeit
   bleibt). — `[lokal verifizierbar]`
3. Bei deterministisch identischem wiederkehrendem Neustart-Fehler greift eine Backoff-Strategie;
   nach wenigen identischen Fehlversuchen erscheint eine eskalierende, in der Projektansicht sichtbare
   Meldung mit Abhilfehinweis; der Neustart wird nicht endlos im gleichen Takt wiederholt. — `[lokal verifizierbar]`
4. Die produktive PATH-Verschmutzung des Anwenders ist bereinigt und die Orchestrierung im
   Sample-Calculator startet wieder nachweislich. — `[externe Verifikation — Anwender-Installation]`
5. Alle neuen Texte in de/en-resx lokalisiert. — `[lokal verifizierbar]`

## Scope-Klärung

- **Verarbeitungseinheit:** Die smarte Orchestrierung je Projekt (Session-Host) sowie die host-seitige
  Executable-Auflösung des Devin-Plugins.
- **Auslöser:** kontrollierte Neustarts nach Sessionfehlern; Sessionstart; PATH-Auflösung.
- **Kein automatischer Registry-Eingriff:** Die Anwendung entfernt die Verschmutzung NICHT selbst —
  der Benutzer-PATH gehört nicht ausschließlich ihr (Risiko fremder Benutzerkonfiguration). Geführte
  manuelle Reparatur mit Abhilfeanleitung statt Automatismus. Die produktive Bereinigung (AK-4) ist
  manuelle Anwenderaktion.
- **Keine vollständige Registry-Virtualisierung:** Die Isolation kontrolliert Prozessumgebung,
  Home-Pfade, Dateisystemlayout und MCP-Zugang — sie ist keine Windows-Registry-Virtualisierung.
  AK-1 wird über Erkennung + durable Meldung + Abhilfe erfüllt (im Schrittplan ausdrücklich zulässig).
- **Explizit konfigurierte Executable-Pfade bleiben strikt:** Die Filterung session-interner
  Kandidaten gilt nur für die automatische PATH-Suche, niemals für explizite Konfiguration.
