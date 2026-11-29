# Enums — Bestandsaufnahme

## `WorkItemStatus`

Datei: `src/Softwareschmiede/Domain/Enums/WorkItemStatus.cs`

| Wert | Bedeutung |
|------|-----------|
| `New` | Erstellt, wartet auf Bearbeitung. |
| `Started` | Gestartet (Branch erstellt, CLI läuft/sollte laufen) — Teil der aktiven Menge. |
| `Waiting` | Rate-Limit erreicht, wartet auf Wiederaufnahme — Teil der aktiven Menge. |
| `Completed` | Beendet. |
| `Archived` | Archiviert. |

`WorkItemStatusExtensions` (`src/Softwareschmiede/Domain/Enums/WorkItemStatusExtensions.cs`):
`ActiveOrWaitingStatuses = [Started, Waiting]` (Zeile 7) — gemeinsame Wahrheit der aktiven Menge;
`IsActiveOrWaiting()` für Non-Query-Prüfungen; `ToDisplayText()` für deutsche Anzeigenamen
(„Neu", „Gestartet", „Wartend", „Beendet", „Archiviert").

## `WorkItemListMode`

Datei: `src/Softwareschmiede.App/ViewModels/WorkItemListMode.cs`

| Wert | Bedeutung |
|------|-----------|
| `Date` | Flache Liste, sortiert nach letzter Ausführung (Default; kein Gruppendeskriptor). |
| `Repository` | Gruppiert nach Repository-Name, innerhalb der Gruppe nach letzter Ausführung. |
| `Ai` | Gruppiert nach aktiver/zuletzt verwendeter KI. |
| `Kind` | Gruppiert nach Auftragsart (`WorkItemKind`). |

Persistierung über `WorkItemListModeService` unter `AppSettingService.ActiveWorkItemsListModeKey`
(Seitenleiste) bzw. `ActiveWorkItemsListModeDashboardKey` (Dashboard); persistierte Werte sind
deutsche Membernamen („Ki", „Datum").

## `AiExecutionState`

Datei: `src/Softwareschmiede/Domain/Enums/AiExecutionState.cs`

Fachliche Zustandsklassifikation der KI-Ausführung — gemeinsame Basis der Status-Converter,
des Fußzeilen-Zählers und der Auto-Shutdown-Zählung.

| Wert | Bedeutung |
|------|-----------|
| `Paused` | `PausedUntilUtc` liegt in der Zukunft. |
| `PromptQueued` | Zeitgesteuerter Prompt in der Warteschlange. |
| `Running` | CLI-Ausführung läuft (aktiver Run ohne `WaitingForInput`-Substatus) — **Kandidat für die oberste Prioritätsstaffel**. |
| `Waiting` | Wartet (Substatus `WaitingForInput` oder Aufgabenstatus `Waiting`). |
| `Ready` | Keine aktive Ausführung erkennbar. |

## `WorkItemRunStatus`

Datei: `src/Softwareschmiede/Domain/Enums/WorkItemRunStatus.cs`

Laufzeit-Substatus während `ActiveRunId` gesetzt ist.

| Wert | Bedeutung |
|------|-----------|
| `Running` | CLI läuft, kürzlich I/O-Aktivität. |
| `WaitingForInput` | CLI läuft, wartet vermutlich auf Eingabe. |

## `WorkItemExecutionStatus`

Datei: `src/Softwareschmiede/Domain/Enums/WorkItemExecutionStatus.cs`

Persistierter Lebenszyklusstatus der KI-Ausführung.

| Wert | Bedeutung |
|------|-----------|
| `NotStarted` | Noch nicht gestartet. |
| `Active` | Aktiv bzw. nach App-Neustart wiederherzustellen. |
| `Completed` | Beendet. |

## `WorkItemKind`

Datei: `src/Softwareschmiede/Domain/Enums/WorkItemKind.cs`

Auftragsart (Anzeige-Klassifikation/Gruppierung).

| Wert | Bedeutung |
|------|-----------|
| `Unspecified = 0` | Nicht bestimmt — sortiert im Kind-Modus ans Ende (`KindSortOrder = int.MaxValue`). |
| `Manual = 1` | Manuell angelegt. |
| `Instruction = 2` | Aus SCM-Trigger-Ereignis angelegte Anweisungsaufgabe. |
| `PullRequest = 3` | Aus PR-Ereignis angelegt. |
| `Alert = 4` | Aus SCM-Alert angelegt. |
| `IssuePreparation = 5` | Automatische Issue-Aufbereitung (wird nach Zustellung `Instruction`). |

## `ScmIncomingEventStatus` (statische Konstantenklasse, kein Enum)

Datei: `src/Softwareschmiede/Domain/Entities/ScmIncomingEventStatus.cs`

`ScmIncomingEvent.Status` ist ein `string`; alle Vergleiche/Zuweisungen verwenden diese Konstanten.
`ScmIncomingEventStatusTests` hält die Literalwerte fest.

| Konstante | Literal | Bedeutung |
|-----------|---------|-----------|
| `Aufgenommen` | `"Aufgenommen"` | Neu registriert, noch nicht zugestellt (Default). |
| `Verzögert` | `"Verzögert"` | Zustellung ruht persistiert bis `NextAttemptUtc` (Verzögerungsdirektive); zählt in `RunningAutomationsCount` als ausstehende Automatisierung. |
| `Wartend` | `"Wartend"` | Wartet auf Bedingung/Korrektur; `Reason` erklärt den Grund. Mit `NextAttemptUtc == long.MaxValue` = Hard-Stop (Auth-/Berechtigungs-/Konfigurationsfehler) — bewegt sich ohne Benutzereingriff nicht weiter, bleibt aber **blockierend** (nicht in `NonBlocking`). |
| `ZustellungVorbereitet` | `"ZustellungVorbereitet"` | Versuchskanal angelegt, Prompt noch nicht geschrieben. |
| `Zugestellt` | `"Zugestellt"` | Prompt in die CLI geschrieben; Annahme steht aus. |
| `ZustellungUngewiss` | `"ZustellungUngewiss"` | Schreibversuch begonnen, Erfolg nicht bestätigt — **terminal, nur manuell klärbar**. |
| `InBearbeitung` | `"InBearbeitung"` | Korrelierte Annahme eingetroffen; Abschluss steht aus. |
| `VerarbeitungUngeklärt` | `"VerarbeitungUngeklärt"` | Terminaler Diagnose-Status ohne automatischen Neuversand — **terminal, nur manuell klärbar**. |
| `Verarbeitet` | `"Verarbeitet"` | Final: Annahme + bestätigter Abschluss. |
| `Abgebrochen` | `"Abgebrochen"` | Final: vom Anwender abgebrochen. |

Freigabelisten:

- `NonBlocking` (Zeilen 58–59): `[Verarbeitet, Abgebrochen, VerarbeitungUngeklärt, ZustellungUngewiss]` —
  gibt die Abschlussprüfung der Aufgabe und die Zustellung nachfolgender Ereignisse frei.
- `StartSlotFreeing` (75–76): `[Aufgenommen, Verzögert, Wartend, ZustellungUngewiss, VerarbeitungUngeklärt, Verarbeitet, Abgebrochen]` —
  Statusmenge, die den Startplatz der Ausführungsbegrenzung freigibt.

Für die Prioritätsstaffel relevant: `ZustellungUngewiss` und `VerarbeitungUngeklärt` sind die
**manuell klärbaren Klärungsstati** — identisch mit der `CanResend`-Menge des `ScmEventQueueItem`
(`ScmEventQueueViewModel.cs:393`). Der Hard-Stop-Fall `Wartend` mit
`NextAttemptUtc == long.MaxValue` ist ebenfalls manuell zu klären, aber nicht `CanResend`-fähig
(Offene Frage 1 des Requirements).
