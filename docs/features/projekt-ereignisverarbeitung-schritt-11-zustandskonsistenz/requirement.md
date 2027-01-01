# Anforderung

**Anforderungstyp:** Feature-Wunsch

## Kundenanforderung (wörtlich)

„Die Bearbeitung muss immer zum Zustand des Issues (oder der entsprechenden Quelle) passen."

## Hintergrund

Eine fortgesetzte Orchestrierungs-Session arbeitete einen kontaminierten Zustand weiter (Umsetzung lief bereits, aber Issue war nie aufbereitet/zugewiesen), statt die Inkonsistenz zu erkennen und zu rekonsiliieren.

## Umzusetzen

### Teil 1: Skill `softwareschmiede-scm-events` erweitern

Kanonischer Entwurf im Repo unter `docs/features/projekt-ereignisverarbeitung-schritt-8-event-skill/skill-entwurf/SKILL.md`, live-Ablage unter `C:\Users\Martin\.agents\skills\softwareschmiede-scm-events\SKILL.md` — beide byteweise synchron halten. Aufzunehmen:

- Kanonische Bearbeitungszustände je Quellart mit beobachtbaren Markern am Quellobjekt selbst. Für Issues: eingegangen (keine Reaktion/Kommentar von softwarewerkstatt) → aufbereitet (Analyse-Kommentar + optimierter Body) → übernommen (zugewiesen an softwarewerkstatt) → in Umsetzung (Aufgabe delegiert) → im Review (PR offen) → abgeschlossen. Analog für PRs/Security/Workflow knapp skizzieren.
- Konsistenzpflicht vor jeder mutierenden Aktion: nächster Schritt muss zum beobachteten Zustand passen; Zustand wird aus Ereignisstrom UND Quell-Markern abgeleitet, niemals aus Session-Erinnerung oder Ledger allein vermutet.
- Rekonsiliations-Regel: Bei Inkonsistenz fehlende vorgelagerte Schritte nachholen, auch verspätet; wo unmöglich/verbrannt, Abweichung transparent am Quellobjekt dokumentieren statt still fortsetzen.
- Wiederanlauf fortgesetzter Session: zuerst Zustandsrekonstruktion und Konsistenzprüfung, erst dann Aktionen.

### Teil 2: Host-Wiederanlauf-Prompt

In `src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs` (Abschnitt „Neustart der Orchestrierungs-Session", ~Zeile 261): verbindliche Anforderung ergänzen, dass bei Wiederanlauf zuerst der tatsächliche Quellzustand rekonstruiert und auf Konsistenz geprüft werden muss, bevor irgendeine mutierende Aktion erfolgt — inkl. Verbot, geerbte Zustände ungeprüft „weiterzuarbeiten". Tests nach Repo-Konvention erweitern.

Trennung: Host-Prompt = Mechanik/Verpflichtung zur Prüfung; Skill = fachliche Zustandsmaschine. Keine Dopplung des fachlichen Inhalts im Host.

## Akzeptanzszenarien

1. Beide SKILL.md-Kopien enthalten den neuen Abschnitt zu Zustandskonsistenz und sind byteweise identisch.
2. Der Wiederanlauf-Prompt des Hosts enthält die verbindliche Rekonstruktions-/Konsistenzprüfungs-Anweisung.
3. Bestehende und neue Composer-Tests laufen grün.
