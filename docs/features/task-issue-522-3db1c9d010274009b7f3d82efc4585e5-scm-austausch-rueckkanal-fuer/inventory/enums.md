# Bestandsaufnahme: Statuswerte

## `ScmIncomingEventStatus`
Datei: `src/Softwareschmiede/Domain/Entities/ScmIncomingEventStatus.cs`

Konstanten-Klasse (kein Enum-Typ): `ScmIncomingEvent.Status` ist `string`; die Klasse hält die verbindlichen Literale und drei Freigabelisten. `ScmIncomingEventStatusTests` sichert Literalwerte und Listeninhalte.

| Wert | Bedeutung |
|------|-----------|
| `Aufgenommen` | Neu registriert, noch nicht zugestellt (Default). |
| `Verzögert` | Zustellung ruht persistiert bis `NextAttemptUtc` (Verzögerungsdirektive). |
| `Wartend` | Wartet auf Bedingung/Korrektur; `Reason` erklärt den Grund. **Nicht in `NonBlocking` — blockiert Folgeereignisse derselben Aufgabe.** |
| `ZustellungVorbereitet` | Versuchskanal angelegt, Prompt noch nicht geschrieben. |
| `Zugestellt` | Prompt in CLI geschrieben; Annahme steht aus. |
| `ZustellungUngewiss` | Schreibversuch begonnen, Erfolg nicht bestätigt; kein automatischer Neuversand. |
| `InBearbeitung` | Korrelierte Annahme eingetroffen; Abschluss steht aus. |
| `VerarbeitungUngeklärt` | Terminaler Diagnose-Status ohne automatischen Neuversand; Klärung nur manuell. **Heutiger Zielstatus jeder `Diagnostic`-Meldung.** |
| `Verarbeitet` | Final: korrelierte Annahme + bestätigter Abschluss. |
| `Abgebrochen` | Final: vom Anwender abgebrochen. |

Freigabelisten:

| Liste | Inhalt | Wirkung |
|-------|--------|---------|
| `NonBlocking` | `Verarbeitet`, `Abgebrochen`, `VerarbeitungUngeklärt`, `ZustellungUngewiss` | Gibt Aufgaben-Abschlussprüfung (`ScmTaskCompletionMonitoringService`) und Zustellung von Folgeereignissen (Vorgängerprüfung in `DispatchCoreAsync:273`) frei. `Wartend` ist bewusst nicht enthalten — ein Korrektur-Wartezustand bliebe damit blockierend (relevante Design-Entscheidung der Anforderung). |
| `StartSlotFreeing` | `Aufgenommen`, `Verzögert`, `Wartend`, `ZustellungUngewiss`, `VerarbeitungUngeklärt`, `Verarbeitet`, `Abgebrochen` | Stati, die einen Ausführungsplatz NICHT belegen (`ScmEventExecutionLimitService`). |
| `NeedsManualClarification` | `VerarbeitungUngeklärt`, `ZustellungUngewiss` | Terminal klärbare Klärungsstati (= `CanResend`-Menge der Queue). |

## `ScmPromptReadyStatus` (Kontext, unverändert)
Datei: `src/Softwareschmiede/Application/Services/ScmPromptSessionAdapter.cs` (Enum am Dateianfang)

`Ready`, `TrustPrompt`, `Unknown`, `Exited` — Bereitschaftszustand der CLI-Sitzung für die Zustell-Stabilisierungsfrist; nicht direkt betroffen.
