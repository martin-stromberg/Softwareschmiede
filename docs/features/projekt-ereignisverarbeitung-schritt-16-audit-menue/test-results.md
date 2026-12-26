# Test-Ergebnisse

Stand: 2026-12-26

## Ergebnis

**Status:** Feature- und Regressionsnachweis bestanden. Die reguläre Gesamtlane ist vollständig grün. Die OS-Interface-Lane erreichte im finalen Lauf **116 erfolgreiche Tests bei 12 Überspringungen**; der einzige Fehlschlag war der nicht featurebezogene Update-/FlaUI-Timing-Test `General_UpdateStartvarianten_E2E`, der anschließend isoliert ohne Last grün lief. Die schrittbezogene reale Orchestrierungsabnahme ist sowohl innerhalb dieser OS-Interface-Lane als auch fokussiert erneut bestanden.

Der verbleibende OS-Lane-Einzelfehler betrifft das Schließen eines Update-Fortschrittsdialogs in den Update-Einstellungen. Er steht in keinem Codepfad dieses Schritts: Schritt 16 ändert ausschließlich Projekt-Ribbon, Projektansicht, Orchestrierungs-Audit-Dialog und deren Tests. Der App-Log enthält keinen Startabsturz (`MainWindow konnte nicht angezeigt werden`) und keine `XamlParseException`; die gestarteten Fenster wurden real bedient. Der Fehler trat in der Zeit auf, in der parallel eine reguläre Testlane des Worktrees `softwareschmiede-wt-schritt-15` CPU-/IO-Last auf derselben Sandbox erzeugte. Die isolierte Wiederholung desselben Tests endete mit **1/1 bestanden in 3 min 34 s**.

## Ausführungsnachweise

| Nachweis | Selbst ausgeführter Befehl / geprüftes Artefakt | Ergebnis |
|---|---|---|
| Vollständiger Build | `dotnet build Softwareschmiede.slnx --nologo` | Exit 0; **0 Warnungen, 0 Fehler**, Dauer 5,75 s |
| Reguläre stabile Lane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface" --nologo` | Exit 0; **3982 erfolgreich, 0 Fehler, 3 übersprungen, 3985 gesamt**, Dauer 7 min 27 s |
| Finale OS-Interface-Lane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category=OsInterface" --nologo` | Exit 1 wegen eines nicht featurebezogenen Timing-Fehlers; **116 erfolgreich, 1 Fehler, 12 übersprungen, 129 gesamt**, Dauer 22 min 27 s |
| Fokussierte neue ViewModel-Tests | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~ProjectOrchestrationAuditDialogViewModelTests" --nologo` | Exit 0; **4 erfolgreich, 0 Fehler, 0 übersprungen**, Dauer 1 s |
| Reale konsolidierte FlaUI-Abnahme | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR='D:\Repositories\softwareschmiede-wt-schritt-16\artifacts\schritt16-final' dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E" --nologo` | Exit 0; **1 erfolgreich, 0 Fehler, 0 übersprungen**, Dauer 27 s |
| Isolierte Wiederholung des einzigen OS-Lane-Fehlers | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~General_UpdateStartvarianten_E2E" --nologo` | Exit 0; **1 erfolgreich, 0 Fehler, 0 übersprungen**, Dauer 3 min 34 s |
| Formatprüfung | `dotnet format Softwareschmiede.slnx --verify-no-changes` | Exit 0, keine Ausgabe |
| Lokalisierungsgleichstand | eigene XML-Auswertung beider resx-Dateien | `UiStrings.resx` und `UiStrings.en.resx`: jeweils **145/145 eindeutige Schlüssel**, keine Duplikate, keine fehlenden Schlüssel in beiden Richtungen; alle neuen Audit-Schlüssel vorhanden |

## E2E-Abdeckung

| Szenario aus `plan.md` / Akzeptanzmatrix | Test / Nachweis | Ergebnis |
|---|---|---|
| Keine permanente Audit-Liste und kein permanenter Audit-Filter in der Projektansicht | `ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E`, Negativprüfung vor und nach Dialognutzung auf `OrchestrationAuditList`/`OrchestrationAuditFilter` im Hauptfenster | Bestanden |
| Ribbon-Aufruf im vorhandenen Menüsystem öffnet die Audit-Einsicht | Klick auf `OpenOrchestrationAudit`; modales Fenster `Audit-Einsicht` wird per UI-Automation gefunden | Bestanden |
| Projektbezug im Dialog | Assertion auf `AuditDialogProject` mit dem realen Projektnamen | Bestanden |
| Chronologische Auditdaten mit Werkzeug-/Ergebniseinträgen | `audit-tool-alpha`, `audit-tool-beta`, Fehlercode, Repository- und Batch-/Korrelationsdetails im Dialog | Bestanden |
| Produktiv geformte Absenderprüfungs-Ablehnung | Fixture-Eintrag `ingestion_sender_policy`/`rejected`; sichtbar als „Ereignis-Absenderprüfung" und „abgelehnt" | Bestanden |
| Filter wirkt während der Eingabe | Filter `audit-tool-alpha` positiv/negativ; danach Filter `absender` positiv/negativ ohne Anwenden-Schaltfläche | Bestanden |
| Dialog schließbar, Projektansicht bleibt auditfrei | Klick auf `CloseAuditDialog`, Warten auf Fensterende, erneute Negativprüfung im Hauptfenster | Bestanden |
| Status, Projektchat, Zwischenprompts, Prompt-Editor, 64-KiB-Ablehnung, Pause/Fortsetzung und Deaktivierung bleiben funktional | unveränderte Abschnitte desselben konsolidierten E2E in einer realen App-Instanz | Bestanden |
| Dialog-ViewModel lädt echte SQLite-Auditdaten chronologisch und übersetzt | `AuditDialog_InitialLoad_ShowsChronologicalMappedEntries` | Bestanden |
| Live-Filterung nutzt dieselbe Datenquellenfilterung inklusive übersetzter Begriffe | `AuditDialog_FilterTextChange_ReloadsAndFiltersEntries` | Bestanden |
| Schnellfolge-Filtereingaben gehen nicht verloren | `AuditDialog_RapidSuccessiveFilterChanges_KeepLatestInput` | Bestanden |
| Ladefehler bleibt verständlich sichtbar | `AuditDialog_LoadFailure_ShowsUnderstandableError` | Bestanden |

## Reale End-to-End-Abnahme und Sichtprüfung

Die reale FlaUI-Abnahme lief gegen eine gestartete `Softwareschmiede.App.exe` mit realer Testdatenbank. Sie erzeugte elf Screenshots; alle wurden selbst geöffnet und visuell geprüft. Die finalen Bilder sind im Feature-Verzeichnis unter `acceptance/` abgelegt:

- `orch-01-hidden-classic.png` — klassische Ansicht ohne Orchestrierungsbereich,
- `orch-02-before-project-chat.png`, `orch-02b-smart-toggle-active.png`, `orch-02-session-history.png` — Aktivierung und Projektchat,
- `orch-03-intermediate-prompt.png`, `orch-04-project-prompt.png` — Zwischenprompt- und Promptbedienung,
- `orch-05-paused.png`, `orch-06-resumed-batch.png` — Pause und gebündelte Fortsetzung,
- `orch-07a-audit-dialog.png` — ungefilterter modaler Audit-Dialog mit Projektbezug, Aktualisieren, Liste und Schließen,
- `orch-07b-audit-dialog-filter.png` — wirksamer Filter `absender` mit übersetzter Ablehnung „Ereignis-Absenderprüfung: abgelehnt", Repository und technischen Kennungen,
- `orch-08-smart-toggle-disabled.png` — Projektansicht nach Schließen des Dialogs: Audit-Schaltfläche im Ribbon sichtbar, keine permanente Audit-Liste und kein toter Inline-Bereich.

Die Sichtprüfung bestätigt insbesondere: dunkle Stitch-Oberfläche konsistent, Texte lokalisiert und verständlich, Filter direkt bedienbar, Listeninhalte lesbar, keine abgeschnittene Restfläche in der Projektansicht. Im ungefilterten Dialog führt das bestehende Endfolge-Scrollverhalten ans aktuelle Ende; ältere Einträge bleiben über die sichtbare Scrollleiste erreichbar.

## Analyse der OS-Interface-Läufe

### Erster, verworfener Lauf

Der erste OS-Interface-Lauf endete mit **106 erfolgreich, 11 Fehlern, 12 übersprungen**. Er ist nicht als fachlicher Endstand gewertet, weil während des Laufs ein separater Testprozess aus dem parallelen Worktree `softwareschmiede-wt-schritt-15` gestartet wurde. Die ersten Fehler traten zeitlich ab diesem Überlappungspunkt auf; mehrere Fehlertexte enthielten den FlaUI-Hinweis `HitPID ... other process`, also Klicks/Treffer auf Fenster eines anderen Prozesses. Die betroffenen Tests waren überwiegend featureferne Basis-, Repository-, Einstellungs-, Konsolen- und Navigations-E2Es. Dieser Lauf wurde deshalb vollständig wiederholt statt die kaskadierenden Fensterüberschneidungen als Produktfehler zu interpretieren.

### Finaler Lauf

Der finale OS-Interface-Lauf endete mit:

```text
Fehler: 1, erfolgreich: 116, übersprungen: 12, gesamt: 129, Dauer: 22 m 27 s
```

Einziger Fehlschlag:

- `Softwareschmiede.Tests.E2E.End2EndTest.General_UpdateStartvarianten_E2E` — `TimeoutException` in `UpdateProgressDialogView.Close`: „Element verschwand nicht innerhalb von 20s".

Einordnung:

1. Der Test gehört zu den Update-Einstellungen und benutzt weder Projektdetail, Ribbon, Orchestrierung noch Audit-Code.
2. Der Fehler trat während parallel laufender regulärer Tests des Schritt-15-Worktrees auf; die Sandbox führte also gleichzeitig zwei .NET-Testhosts aus. Nach Ende dieser Parallelität blieben die weiteren UI-E2Es weitgehend stabil.
3. Der App-Log zeigt keinen Startabsturz und keine XAML-Ladeausnahme. Die vorhandenen Fehler-/Warnzeilen im selben Zeitraum gehören zu erwarteten Testfixture-Szenarien (z. B. simulierte Prozess-/Ladefehler und bewusst abgelehnte überlange Prompts).
4. Die fokussierte Wiederholung desselben Tests ohne parallele OS-Lane war grün (**1/1**, 3 min 34 s). Damit ist der Befund ein nicht reproduzierbarer UI-Timing-/Umgebungs-Flake und keine Schritt-16-Regression.

## Lokalisierungs- und Oberflächenprüfung

Die eigene XML-Auswertung ergab:

```text
UiStrings.resx    unique 145 total 145 dups 0
UiStrings.en.resx unique 145 total 145 dups 0
missing in en []
missing in de []
```

Die neuen Schlüssel `Common_Close`, `Orch_AuditMenu`, `Orch_AuditDialogProjectFormat`, `Orch_AuditEmpty`, `Orch_AuditLoading` und `Orch_AuditLoadErrorFormat` sind in beiden Ressourcen vorhanden. Der Dialogtitel nutzt den bereits vorhandenen Schlüssel `Orch_AuditTitle`; ein redundanter Dublettenschlüssel wurde entfernt. Die neue Dialog-XAML enthält keine hartkodierten sichtbaren Fachtexte; der Doppelpunkt im komponierten Eintragslayout ist Satzzeichenstruktur, kein lokalisierbarer Fachtext.

## Testabdeckung

Keine separate Coverage-Instrumentierung war für diesen Schritt erforderlich; der verbindliche Plan verlangte die reguläre Lane, die OS-Interface-Lane, den fokussierten realen E2E, die ViewModel-Tests, Formatprüfung und Sichtprüfung. Diese Nachweise liegen vor. Die neuen zentralen Pfade sind direkt abgedeckt:

- `ProjectOrchestrationAuditDialogViewModel` durch vier SQLite-/Fehlerpfad-Tests,
- Ribbon- und Dialogintegration durch den realen FlaUI-E2E,
- Entfernung der permanenten Projektansichtsdaten durch Negativprüfungen im selben E2E,
- unveränderte Audit-Datenquelle durch die unverändert weiterlaufenden bestehenden Datenquellen- und Mapping-Tests in der regulären Lane.

## Bewusst transparente fachliche Einschränkung

Die automatischen Permission-Entscheidungen unbeaufsichtigter Sessions liegen in der bestehenden Produktarchitektur als kuratierte hostgenerierte Transkript-/Projektchat-Ereignisse vor, nicht als Zeilen der unveränderten Audit-Tabelle. Der Projektplan verlangt für diesen Schritt ausdrücklich, Datenquelle, Datenerfassung und Filtersemantik der Audit-Einsicht nicht zu verändern. Deshalb wurde keine neue Mischquelle oder nachträgliche Rekonstruktion aus lokalisierten Transkripttexten erfunden. Diese Trennung besteht bereits vor Schritt 16, wurde durch die Menüverlagerung nicht verändert und ist im Abschlussbericht als Residuum/Interpretationspunkt zu benennen.

## Zusammenfassung

- Reguläre Lane: **3982/3982 ausführbar bestanden** (zusätzlich 3 plattformbedingt übersprungen), 0 Fehler.
- OS-Interface-Lane: **116/117 ausführbar bestanden**; einziger Fehlschlag nicht featurebezogen und isoliert grün.
- Schrittbezogene reale Abnahme: **1/1 bestanden** in 27 s.
- Neue ViewModel-Tests: **4/4 bestanden** in 1 s.
- Build und Formatprüfung: fehlerfrei.

Damit ist die Schritt-16-Umsetzung nachweisbar funktionsfähig; der verbleibende Gesamtlane-Flake ist transparent analysiert und nicht als Produktregression eingestuft.
