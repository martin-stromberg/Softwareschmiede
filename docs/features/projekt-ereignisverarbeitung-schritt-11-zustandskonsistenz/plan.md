# Umsetzungsplan

## Scope-Klärung

- Verarbeitungseinheit: Skill-Text (2 synchron gehaltene Dateien) + Host-Prompt-Composer + dessen Tests.
- Auslöser: interne Anforderung aus kontaminiertem Wiederanlauf-Vorfall.
- Wirkung: (a) fachliche Zustandsmaschine im Skill, (b) mechanische Prüfpflicht im Host-Wiederanlaufprompt.
- Scope-Ausschlüsse: keine. Keine UI-Änderung, keine neuen Abhängigkeiten, keine Verhaltensänderung der Laufzeitlogik (nur Prompt-Text).

## Trennung Host vs. Skill

- Host-Prompt (Composer): nur Mechanik/Verpflichtung — „rekonstruiere tatsächlichen Quellzustand, prüfe Konsistenz mit dem Regelwerk, keine mutierende Aktion vorher, kein ungeprüftes Weiterarbeiten geerbter Zustände". Keine fachliche Zustandsliste im Host.
- Skill: fachliche Zustandsmaschine je Quellart, Marker, Rekonsiliations- und Wiederanlauf-Regeln.

## Schritte

### Teil 1 — Skill (beide Dateien byteweise synchron)

Neuer Abschnitt „Zustandskonsistenz der Bearbeitung" in `SKILL.md` (einfügen nach „Ereignisverwaltung", vor „Annahme und Priorität"), im bestehenden knappen Stil:

1. Kanonische Bearbeitungszustände für Issues mit beobachtbaren Markern am Quellobjekt:
   - eingegangen: keine Reaktion und kein Kommentar von `softwarewerkstatt`
   - aufbereitet: Analyse-Kommentar von `softwarewerkstatt` + optimierter Body
   - übernommen: zugewiesen an `softwarewerkstatt`
   - in Umsetzung: Aufgabe an Worker-Session delegiert (existiert im Arbeitsstand)
   - im Review: PR offen
   - abgeschlossen: Issue geschlossen / gemergt
   Knapp analog für PRs, Security-Alerts, Workflow-Fehler skizzieren.
2. Konsistenzpflicht vor jeder mutierenden Aktion: nächster Schritt muss zum beobachteten Zustand passen; Zustand aus Ereignisstrom UND Quell-Markern, nie aus Session-Erinnerung/Ledger allein.
3. Rekonsiliations-Regel: fehlende vorgelagerte Schritte nachholen (verspätet besser als nie); wo unmöglich/verbrannt: transparente Dokumentation der Abweichung am Quellobjekt statt stillem Fortsetzen.
4. Wiederanlauf fortgesetzter Session: zuerst Zustandsrekonstruktion + Konsistenzprüfung, erst dann Aktionen.

Danach: Live-Datei `C:\Users\Martin\.agents\skills\softwareschmiede-scm-events\SKILL.md` durch Kopie synchronisieren und per `diff` verifizieren.

### Teil 2 — Host-Prompt

In `OrchestrationPromptComposer.cs` im `restart`-Zweig (Neustart-Block, ~Zeile 261) ergänzen:

- Verbindliche Anforderung: vor jeder mutierenden Aktion den tatsächlichen Zustand der Quellobjekte rekonstruieren (über die Schnittstelle UND die beobachtbaren Markierungen am Quellobjekt selbst) und auf Konsistenz mit dem Regelwerk prüfen.
- Verbot: geerbte/übernommene Zustände (auch eigene frühere) nicht ungeprüft „weiterarbeiten"; bei Inkonsistenz zuerst rekonsiliieren statt fortsetzen.
- Formulierung generisch-mechanisch, ohne fachliche Zustandslisten (Trennung Host/Skill).

### Tests

`OrchestrationPromptComposerTests.cs` erweitern: Neustart-Prompt enthält die Rekonstruktions-/Konsistenzanforderung und das Verbot; Erststart/UserPromptOnly enthalten sie nicht (oder nur wo zutreffend). Repo-Konvention: xUnit `[Fact]`, FluentAssertions mit Grund-Strings.

## Akzeptanzszenarien

1. Happy Path: Beide SKILL.md-Kopien enthalten den neuen Abschnitt; `diff` meldet keine Abweichung (Nachweis per Befehl).
2. Neustart-Initialprompt enthält verbindliche Rekonstruktions- und Konsistenzprüfungs-Anweisung sowie das Verbot ungeprüften Weiterarbeitens (Nachweis per Test).
3. `dotnet build` vollständig erfolgreich; stabile Test-Lane `Category!=OsInterface` mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` grün (mindestens die Composer-Tests, idealerweise volle Lane).

## Offene Punkte

Keine.
