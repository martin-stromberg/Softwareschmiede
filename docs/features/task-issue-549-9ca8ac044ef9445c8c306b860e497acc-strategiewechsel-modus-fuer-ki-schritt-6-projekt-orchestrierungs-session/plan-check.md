# Planprüfung — Schritt 6

**Status: Plan vollständig**

Geprüft: `requirement.md` (Akzeptanzkriterien des Projektplans, vollständig), `inventory.md`, `plan.md`.

## Abdeckung der Akzeptanzkriterien

| Akzeptanzkriterium | Planelement | Testbeleg |
|---|---|---|
| E2E reale Copilot CLI | Teilplan 4a (Copilot-Backend), 6.7 | OsInterface-Test dokumentiert; Zertifizierungsfundament Schritt 1 |
| Batch-Zustellung ein Prompt, 32/1 MiB, sequenzgeordnete Mehrfachbatches | Teilplan 4b/4c | HostTests Grenzen |
| Wiederverwendung statt Parallelsession | Teilplan 4e (Manager-Lock) | HostTests/Manager |
| Systemprompt über Agent-Profil primär + Initialprompt-Verstärkung | Teilplan 4a/4b | HostTests Prompt-Inhalte |
| Globaler + projektbezogener Prompt erreichen Session | Teilplan 4b | HostTests |
| Neustartfestigkeit, kein Verlust, keine Doppelzustellung, nicht ladbare Session | Teilplan 4d/4e | HostTests Neustart/Recovery |
| Absenderprüfung inkl. aller Positiv-/Negativfälle | Teilplan 1 | SenderPolicyTests, IngestionTests |
| Nebenläufigkeit/Dedup, PR-/Security-Regeln dokumentiert | Teilplan 6.6 + Dedup-Doku | Ingestion-/Bestandstests, Doku |
| Zustell-Zustandsmaschine, keine Unterbrechung, quittierte Zustellung | Teilplan 4d | HostTests Queue/Quittierung |
| Work-Order-Endmeldungssemantik vollständig | Teilplan 2/3 | IngestionTests, PullTests |
| Pause-Verhalten | Teilplan 4d | HostTests Pause |
| Invariante manuelle Eingriffe, kein PR-Ablehn-MCP-Werkzeug | Teilplan 6.6 | Invariantentest |
| Klassischer Modus unverändert | keine Änderung am klassischen Pfad | Bestandstests |

## Testbedarf

- Benutzerfluss/UI: keine UI-Änderung in diesem Schritt (Schalter folgt in Schritt 7) — keine FlaUI-E2E-Tests erforderlich; Begründung wird in test-results.md dokumentiert.
- Persistenz: keine neuen Entities/Migrationen; Store-Erweiterungen über InMemory-EF testbar (SQLite-Sequenzverhalten bereits in Schritt 4 integrationgetestet).
- Externe Schnittstellen: MCP-Protokolltests über echte Loopback-`tools/call`-Aufrufe im End-to-End-Test mit Domain-Randwerten (leere Payloads, Batchgrenzen).

## Einzelprüfung

- Happy Path vollständig vom Auslöser (Smart-Auftrag) bis zur Wirkung (MCP-Servicepfad): **ja** (Akzeptanzszenario 1).
- Ausgangszustände mit fehlenden Objekten (keine Session, keine SessionId, nicht ladbare Session): **ja**.
- Wiederaufnahmewege (Pause, laufender Turn, Kommunikationsfehler, App-Neustart): **ja**.
- Querschnitt: DI-Verdrahtung ausschließlich `App.xaml.cs`; klassischer Pull-Service unverändert; `OrchestrationMcpServer`-Singleton wird konsumiert. **Erfasst.**
- Vertragsgrenzen: 32/1 MiB Batch, 64 KiB Prompt-Pflege, 256 KiB Rawpayload, 128 Zeichen Kennungen — im Plan verankert. **Ja.**
- Keine unbestätigten Scope-Ausschlüsse, keine offenen Punkte. **Ja.**

**Ergebnis: Plan vollständig — Umsetzung kann beginnen.**
