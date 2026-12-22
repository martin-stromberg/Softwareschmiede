# Bestandsaufnahme

## Geprüfte Fakten (selbst geprüft)

- Kanonischer Skill-Entwurf: `docs/features/projekt-ereignisverarbeitung-schritt-8-event-skill/skill-entwurf/SKILL.md` (9373 Bytes, 80 Zeilen). Live-Ablage `C:\Users\Martin\.agents\skills\softwareschmiede-scm-events\SKILL.md` — per `diff` als **byteweise identisch** verifiziert.
- Der Skill enthält Abschnitte: Rahmenauftrag, Ereignisverwaltung, Annahme und Priorität, Verhalten je Ereignisart, Delegation, Zwei Phasen, Verbindlicher Ablauf, Kommentardisziplin, Eskalation. **Kein Abschnitt zu Zustandskonsistenz/Rekonsiliation** vorhanden (Suchbegriffe „Zustand", „Rekonsil", „Konsistenz" ohne Treffer im Regelwerk-Sinn).
- `src/Softwareschmiede/Application/Services/OrchestrationPromptComposer.cs`, Zeile ~261: Neustart-Block „## Neustart der Orchestrierungs-Session" in `BuildInitialPrompt` (restart-Zweig). Bisheriger Inhalt: Fortsetzungsanweisung + Verweis auf `list_project_events`/`list_work_items` + Idempotenz-Hinweis. **Keine** verbindliche Zustandsrekonstruktions-/Konsistenzprüfungs-Anforderung, kein Verbot ungeprüften Weiterarbeitens.
- Der Neuaufbau-Block (`rebuilt`) enthält bereits eine Rekonstruktionsanweisung über den durable Speicher — betrifft aber den Neuaufbau, nicht den Wiederanlauf einer fortgesetzten (ladbaren) Session.
- Tests: `src/Softwareschmiede.Tests/Application/Services/OrchestrationPromptComposerTests.cs` — xUnit + FluentAssertions, Methoden `InitialPrompt_Restart_ShouldInstructContinuation` u. a. Weitere Referenzen in `ProjectOrchestrationSessionHostTests.cs` (Zeile 351) und `ProjectOrchestrationSmartEnabledTests.cs` (Zeile 435) — prüfen nur Vorhandensein/Nichtvorhandensein des Neustart-Abschnitts.
- Keine neuen Drittanbieter-Abhängigkeiten nötig (reine Prompt-/Doku-Änderung). Keine UI-Änderung.

## Verarbeitungseinheit / Scope

- Verarbeitungseinheit: zwei Artefaktgruppen — (1) Skill-Text (zwei synchron zu haltende Dateien), (2) Host-Prompt-Composer plus Composer-Tests.
- Auslösendes Ereignis: Hintergrundbefund der kontaminierten fortgesetzten Orchestrierungs-Session.
- Erwartete Wirkung: Skill beschreibt kanonische Zustandsmaschine mit beobachtbaren Markern; Host erzwingt mechanisch die Konsistenzprüfung vor erster mutierender Aktion beim Wiederanlauf.
- Nicht vorhandene Objekte: keine — beide Zieldateien existieren bereits.
