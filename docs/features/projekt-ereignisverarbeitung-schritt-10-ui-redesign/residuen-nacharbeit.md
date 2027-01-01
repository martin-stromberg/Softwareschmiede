# Residuen-Nacharbeit Schritt 10 (Abnahme)

Nacharbeit der Abnahme-Residuen M1–M4 auf dem Branch `projekt-ereignisverarbeitung-schritt-10-ui-redesign`.

## M1 — Transcript-Titel lokalisiert

`ProjectDetailView.xaml` (Verlaufs-Überschrift) bindet nun `{loc:Loc Orch_TranscriptTitle}` statt des
hartkodierten Textes. Der resx-Wert wurde auf den bisher sichtbaren Text angehoben:
de „Session-Verlauf (chronologisch)", en „Session transcript (chronological)" — das sichtbare
Ergebnis bleibt also unverändert.

## M2 — ViewModel-Orchestrierungstexte lokalisiert

Alle sichtbaren Texte des Orchestrierungsbereichs in `ProjectDetailViewModel.cs` stehen jetzt in
`UiStrings.resx` (de, neutral) und `UiStrings.en.resx` (en), Zugriff über `UiStrings.Get`:

- Feldinitialisierer (`Orch_StatusNoActiveSession`, `Orch_PauseNone`)
- Pausensteuerung (`Orch_PauseStart`, `Orch_PauseEnd`, `Orch_PauseUntilFormat`, `Orch_PauseIndefinite`)
- SmartToggle (`Orch_SmartEnabledText`, `Orch_SmartDisabledText`, `Orch_SmartToggleActivate`, `Orch_SmartToggleDeactivate`)
- Statuszeile (`Orch_StatusActive`, `Orch_StatusPaused`, `Orch_StatusFaulted`, `Orch_StatusControlledCompletion`)
- Plugin-Laufzeitzeile (`Orch_PluginStatusActiveFormat`, `Orch_PluginStatusReadyFormat`, `Orch_PluginStatusFaultedFormat`)
- Werkzeug-Inventar-Präfix, Aktivitätszeile (`Orch_UserToolingInventoryPrefix`, `Orch_ActivityFormat`)
- Ladefehler (`Orch_LoadErrorFormat`)
- Zwischenprompt-Verfügbarkeit (`Orch_InterPromptUnavailableNoSession`, `…Quarantine`, `…Completion`)
- Quarantäne (`Orch_QuarantineTextFormat` plus drei Reason-Schlüssel; Datumskomponente jetzt
  kulturrichtig über das „G"-Format statt hartkodiert `dd.MM.yyyy`)
- Fehlertexte (`Orch_ErrorMissingRulebook`, `Orch_ErrorSessionFormat`, `Orch_ErrorUserPromptFormat`)
- Operationsmeldungen (`Orch_OpPromptSaved`, `Orch_OpPromptReset`, `Orch_OpInterPromptEnqueued`,
  `Orch_OpPauseStarted`, `Orch_OpPauseEnded`, `Orch_OpSmartActivated`, `Orch_OpSmartDeactivated`,
  `Orch_OpSmartContinuationHint`)

Nebenbei behoben: Die Reset-Erkennung prüfte vorher auf die Teilzeichenfolge „gespeichert"
(kulturfragil); sie vergleicht jetzt gegen den lokalisierten Schlüsselwert selbst.

Vollständigkeitsprüfung: Im Orchestrierungsbereich des ViewModels verbleibt kein hartkodierter
deutscher sichtbarer String. Bewusst ausgenommen (kein Orchestrierungsbereich, vorbestehend,
nicht Teil des Auftrags): der Mehrfachzuordnungs-Konflikthinweis der Repository-Kachel
(`BuildRepositoryConflictWarning`), Projekt-Löschbestätigung und Alert-Konvertierungsmeldungen.

Ebenfalls bewusst ausgenommen und als verbleibende Residue dokumentiert:
`ProjectOrchestrationAuditDisplayNames` (Werkzeug-/Ergebnisnamen der Audit-Einsicht) liegt in der
Application-Schicht (`Softwareschmiede`) und kann die App-eigenen resx-Ressourcen nicht referenzieren.
Eine Lokalisierung erfordert einen Architekturgriff (z. B. Übergabe einer Übersetzungsfunktion aus
der App-Schicht oder Verlagerung der Abbildung in die App-Schicht); die fachliche Abbildung wird
zusätzlich vom Audit-Freitextfilter des Application-Dienstes verwendet, sodass ein einseitiger
Umzug Filter und Anzeige auseinanderlaufen ließe. Das ist eine eigenständige, größere Maßnahme
außerhalb dieses Residuen-Auftrags. Gleiches gilt für `insight.RuntimeActivity` aus der
Infrastructure-Schicht (Host-Aktivitätstext).

## M3 — OrchestrationDisplayItems lokalisiert

- Fehlercode-Text des Audit-Eintrags über `Orch_AuditErrorCodeFormat` (de „ — Fehlercode {0}",
  en „ — error code {0}").
- Datumsformat des Datumstrenners über `Orch_DateHeaderFormat` aus den Ressourcen
  (de „dddd, dd.MM.yyyy" — sichtbar unverändert; en „dddd, MMMM d, yyyy").

## M4 — Entscheidungen zu den 6 toten resx-Schlüsseln

| Schlüssel | Entscheidung | Begründung |
|---|---|---|
| `Orch_TranscriptTitle` | **verwendet** | Jetzt in der Verlaufs-Überschrift gebunden (M1); Wert auf den bisherigen sichtbaren Text angehoben. |
| `Orch_TranscriptSubtitle` | **gelöscht** | Der Titel trägt die Chronologie-Aussage seit M1 bereits selbst („(chronologisch)"); ein Untertitel „Chronologisch" wäre reine Dopplung und entspricht nicht der umgesetzten kompakten Kopfzeile. |
| `Orch_InterPromptPlaceholder` | **gelöscht** | WPF-TextBox kennt keinen nativen Platzhalter; die Anwendung besitzt an keiner Stelle einen Placeholder-/Watermark-Mechanismus. Der Eingabebereich wird stattdessen über den Titel darüber und den Verfügbarkeitshinweis darunter erklärt — ein nachträglich simulierter Watermark entspräche nicht dem etablierten Designvokabular der Anwendung. |
| `Orch_AuditFilterPlaceholder` | **gelöscht** | Gleiche Begründung; der Filter wird durch den unmittelbar darüberstehenden, bereits lokalisierten Hinweistext (`Orch_AuditFilterHint`) erklärt. |
| `Scm_CliSessionFormat` | **gelöscht** | Totes Duplikat: Die SCM-Ereignisansicht verwendet das etablierte `Scm_CliSessionPrefix` (Run-basierte Kopierung der Kennung); ein zweites Format für denselben Sachverhalt ist überflüssig. |
| `Set_ClassicModeBadge` | **gelöscht** | Das Designkonzept eines separaten Modus-Badges wurde zugunsten der umgesetzten Inline-Kennzeichnung verworfen: Jeder klassische Anhang trägt den Zusatz „(wirkt nur im klassischen Modus)" direkt in seiner Feldbezeichnung — das ist eindeutiger als ein entkoppelter Badge (abgesichert durch `OrchestrationPromptUiTextTests`). |
