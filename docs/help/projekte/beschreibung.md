# Projekte — Beschreibung

## Zweck

Ein Projekt bündelt einen thematischen Entwicklungsbereich. Es hält mindestens ein Git-Repository und beliebig viele Aufgaben. Aus der Projektdetailansicht heraus werden neue Aufgaben angelegt und bestehende verwaltet.

## Funktionsweise

Ein Projekt hat einen Namen, eine optionale Beschreibung und einen Status (aktiv oder archiviert). Nur aktive Projekte erscheinen im Dashboard und können Aufgaben erhalten.

### Projektdetailansicht

Die Projektdetailansicht ist das zentrale Bearbeitungswerkzeug für Projekte und besteht aus einem Office-ähnlichen Ribbon-Menü sowie mehreren Inhalts-Kacheln.

**Ribbon-Menü** mit vier Aktionsgruppen:

**Navigation**
- **Zurück** (←): Kehrt zur Projektübersicht zurück.

**Projekt**
- **Speichern** (💾): Speichert Änderungen am Projektnamen und der Beschreibung. Beim Anlegen eines neuen Projekts wird es hier erstmalig dauerhaft angelegt und die Ansicht schaltet in den Bearbeitungsmodus.
- **Löschen** (🗑): Löscht das Projekt nach Bestätigungsabfrage. Diese Aktion kann nicht rückgängig gemacht werden und löscht auch alle zugeordneten Aufgaben.
- **Audit** (🧾): Öffnet die projektbezogene Orchestrierungs-Audit-Einsicht in einem eigenen filterbaren Dialog. Die Einsicht ist bewusst nicht dauerhaft Teil der Inhalts-Kacheln.

**Aufgaben**
- **Neue Aufgabe** (➕): Erstellt sofort eine neue Aufgabe für das Projekt mit dem Standardtitel "Neue Aufgabe" und öffnet ihre Detailansicht.
- **Filter** (🔽): Zeigt/verbirgt ein Overlay-Panel zum Filtern der Aufgabenliste nach Status (Alle, Aktiv, Archiviert) über Radio-Buttons.

**Repository**
- **Zuweisen** (🔗): Öffnet einen Dialog zur Auswahl und Zuweisung eines vorhandenen Git-Repository zum Projekt.
- **Öffnen** (🌐): Öffnet das aktuell ausgewählte Repository im Standard-Webbrowser (Funktion deaktiviert ohne Auswahl).

**Inhalts-Kacheln:**
- **Projekt-Kachel** (oben, immer sichtbar): Zeigt das Projektsymbol (📁), einen bearbeitbaren Projektnamen und eine bearbeitbare Projektbeschreibung. Der Name ist Pflichtfeld und das „Speichern"-Button wird deaktiviert, solange das Feld leer ist.
- **Orchestrierungs-Kachel** (nur bei aktivem smarten Orchestrierungsmodus): projektbezogener Schalter „Smarte Orchestrierung für dieses Projekt", Sessionzustand und chronologischer Verlauf der projektverankerten Orchestrierungs-Session, Zwischenprompts an die laufende Session mit FIFO-Zuständen, projektbezogener Orchestrierungs-Prompt und projektbezogene Pause. Die filterbare Audit-Einsicht der Werkzeugaufrufe wird über die Ribbon-Schaltfläche **„Audit"** in einem eigenen Dialog geöffnet. Details: [Orchestrierung in der Projektdetailansicht](orchestrierung-ui.md).

  Der Schalter startet bei bestehenden und neu angelegten Projekten immer im Zustand **deaktiviert**. In diesem Zustand werden neue Ereignisse des Projekts nicht verarbeitet; sie werden stattdessen nachvollziehbar in der Audit-Einsicht ausgewiesen. Erst nach dem bewussten **Aktivieren** im jeweiligen Projekt werden neue Ereignisse orchestriert. Die Umstellung wirkt ohne Neustart der Anwendung. Der Schalter ergänzt den globalen smarten Modus als notwendige projektbezogene Freigabe: Auch wenn der globale Modus eingeschaltet ist, wird ein deaktiviertes Projekt nicht verarbeitet.
- **Aufgaben-Kachel** (unten, nur bei bestehendem Projekt): Listet die Aufgaben des Projekts mit Titel und Status auf. Nicht beendete Aufgaben werden direkt sichtbar angezeigt. Beendete Aufgaben befinden sich in einem separaten, beim Öffnen der Projektdetailansicht zugeklappten Register und können bei Bedarf aufgeklappt werden. Doppelklick auf eine Aufgabe öffnet die Aufgabendetailansicht; das Filter-Overlay ermöglicht weiterhin die Einschränkung der geladenen Aufgaben nach Status.

### Repositories

Einem Projekt lassen sich ein oder mehrere Git-Repositories zuordnen. Die Repository-Zuweisung erfolgt über einen Dialog, der eine explizite Auswahl des SCM-Plugins (Source Code Management) ermöglicht:

1. **SCM-Plugin-Auswahl:** Nach Öffnen des Dialogs wählt der Benutzer das gewünschte SCM-Plugin aus einer Dropdown-Liste (z.B. „GitHub", „LocalDirectory Plugin").
2. **Repository-Filterung:** Nach Plugin-Auswahl werden nur Repositories dieser Quelle angezeigt. Die Liste wird automatisch gefiltert nach dem Plugin-Typ und alphabetisch sortiert.
3. **Fehlerbehandlung:** Falls keine SCM-Plugins installiert sind, zeigt der Dialog ein Hilfe-Panel statt der Eingabekomponenten. Der Dialog ist dann nicht funktional.

Jedes Repository ist einer SCM-Quelle zugeordnet und besitzt eine Repository-Adresse. Beim Starten einer Aufgabe wird das passende Repository automatisch ermittelt.

Repositories können eine Startkonfiguration enthalten, die beim Starten einer Aufgabe ein Startskript ausführt (zum Beispiel zur Installation von Abhängigkeiten). Das Skript kann auch nachträglich manuell ausgelöst werden.

**Basis-Branch-Konfiguration:** Jedes Repository kann optional einen Basis-Branch konfigurieren, von dem neue Feature-Branches für Aufgaben abgezweigt werden. Dies ermöglicht Workflows mit Staging-Branches, Release-Branches oder anderen nicht-Standard-Entwicklungszweigen. Der konfigurierte Basis-Branch wird beim Aufgabenstart validiert und als Ziel-Branch für Pull Requests verwendet. Wenn kein Basis-Branch konfiguriert ist, wird der Remote-Standard-Branch verwendet (Fallback). Siehe [Basis-Branch-Konfiguration](basis-branch-konfiguration.md) für Details.

## Beispiele

- Projekt „Backend-API" mit einem GitHub-Repository und mehreren Aufgaben für Features und Bugfixes. Der Projektname und die Beschreibung werden in der Detailansicht angepasst, Repositories über den „Zuweisen"-Button hinzugefügt.
- Projekt „Lokale Tools" mit einem Repository des Plugins „LocalDirectory Plugin", das direkt auf ein Verzeichnis zeigt.

### Repository-Suggestions (Projektübersicht)

Auf der Projektübersichtsseite erscheint unterhalb der Projektkacheln ein **Suggestions-Panel** mit unzugeordneten Repositories. Dieses Panel zeigt automatisch alle Repositories an, die aus verfügbaren SCM-Plugins stammen, aber noch nicht einem Projekt zugeordnet wurden.

**Funktionsweise:**
- Die Liste wird sortiert nach dem Datum der letzten Änderung (neueste zuerst), um aktive Repositories prominent anzuzeigen.
- Jeder Eintrag zeigt den Repository-Namen und eine relative Zeitangabe der letzten Änderung (z.B. "vor 2 Stunden").
- Ein Doppelklick auf einen Eintrag erstellt automatisch ein neues Projekt mit dem Repository-Namen und ordnet das Repository zu.
- Das Panel wird beim Laden der Projektübersicht und beim Zurücknavigieren von der Projektdetailansicht aktualisiert, sodass neu zugeordnete Repositories sofort verschwinden.

**Fehlerbehandlung:**
- Falls ein SCM-Plugin bei der Abfrage seiner Repositories fehlschlägt, wird dieses Plugin übersprungen; andere Plugins werden weiterhin abgefragt. Ein Fehler wird im Anwendungsprotokoll vermerkt.
- Falls keine Repositories vorhanden sind oder alle bereits zugeordnet wurden, bleibt das Panel leer (mit entsprechender Überschrift).

## Einschränkungen

- Archivierte Projekte erscheinen nicht im Dashboard, sind aber weiterhin in der Projektliste sichtbar.
- Hat ein Projekt mehrere aktive Repositories und eine Aufgabe referenziert keines davon eindeutig, wird der Entwicklungsprozessstart verweigert.
- Der Aufgabenfilter schränkt nur die Anzeige ein; die Aufgaben selbst bleiben unverändert.
- Das Suggestions-Panel zeigt keine Repositories an, wenn alle verfügbaren Repositories bereits zugeordnet wurden.
- Der Schalter „Smarte Orchestrierung für dieses Projekt" ist nur sichtbar, wenn der globale smarte Orchestrierungsmodus aktiv ist; im klassischen Modus hat er ohnehin keine verarbeitende Wirkung.
- Der Schalter schaltet im deaktivierten Zustand die gesamte automatische Verarbeitung des Projekts aus: Neue Ereignisse werden an der Aufnahme endgültig abgelehnt und nicht nachgeholt, vorgehaltene Ereignisse werden weder gebündelt noch zugestellt, und keine Session wird für ereignisgetriebene Arbeit über Rescan oder Neustart wiederhergestellt. Bereits vorgehaltene, noch nicht zugestellte Ereignisse werden dabei nicht verworfen — sie bleiben durable erhalten und werden bei erneuter Aktivierung ohne Neustart fortgesetzt.
