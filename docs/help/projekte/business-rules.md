← [Zurück zur Übersicht](index.md)

# Projekte — Business Rules

## Projekt-Anlage und -Speicherung

**Beschreibung:** Unterschiedliches Verhalten je nachdem, ob ein Projekt neu angelegt oder bereits vorhanden ist.

**Bedingungen:**
- Wenn `ProjectId == Guid.Empty`: Neuanlage-Modus
- Wenn `ProjectId != Guid.Empty`: Bearbeitungsmodus

**Verhalten:**
- **Neuanlage-Modus (leere ID):**
  - Der "Speichern"-Button ruft `ProjectService.CreateAsync()` auf
  - Ein neues Projekt wird mit dem angegebenen Namen und der optionalen Beschreibung angelegt
  - Projektname ist Pflichtfeld (Button deaktiviert wenn leer)
  - Nach erfolgreichem Speichern: ProjectListViewModel wird benachrichtigt (`RefreshProjectListCallback`), Navigation zurück zur Projektübersicht
  - Aufgaben-Kachel ist im Anlage-Modus nicht sichtbar (nur Projekt-Kachel sichtbar)

- **Bearbeitungsmodus (ID vorhanden):**
  - Der "Speichern"-Button ruft `ProjectService.UpdateAsync()` auf
  - Nach erfolgreichem Speichern: Projekt wird neu geladen mit `LoadAsync()`, um sicherzustellen, dass die UI mit DB-Daten synchron ist
  - ProjectListViewModel wird benachrichtigt
  - Aufgaben-Kachel ist sichtbar

**Umsetzung:** `ProjectDetailViewModel.SaveProjectAsync()` prüft `_projectId == Guid.Empty` und ruft entsprechend `CreateAsync` oder `UpdateAsync` auf

## Projekt-Löschung mit Bestätigung

**Beschreibung:** Löschvorgänge erfordern explizite Benutzerbestätigung.

**Bedingungen:**
- Benutzer klickt "Löschen"-Button
- `ConfirmDialog` wird aufgerufen (überschreibbar in Tests)

**Verhalten:**
- Eine `MessageBox` mit Text "Soll das Projekt wirklich gelöscht werden?" wird angezeigt
- Buttons: "Ja" und "Nein"
- Bei "Ja": `ProjectService.DeleteAsync()` wird aufgerufen, Projekt wird gelöscht (inklusive aller zugeordneten Aufgaben durch Cascade-Delete)
- Bei "Nein": Löschung wird abgebrochen, Projekt bleibt erhalten
- Nach erfolgreicher Löschung: ProjectListViewModel wird benachrichtigt, Navigation zurück zur Projektübersicht

**Umsetzung:** `ProjectDetailViewModel.ConfirmDialog` ist ein `Func<bool>`, das bei Tests durch Mock ersetzt werden kann. Standard: `MessageBox.Show()`

## Repository-Zuweisung aus Vorrat

**Beschreibung:** Repositories können nur aus der Liste bereits bekannter Repositories zugewiesen werden, nicht neu erstellt.

**Bedingungen:**
- Der Repository-Zuweisung-Dialog wird geöffnet
- `ProjectService.GetAllRepositoriesAsync()` lädt alle vorhandenen Repositories
- Benutzer wählt eines aus und klickt "Zuweisen"

**Verhalten:**
- Der Dialog zeigt alle verfügbaren Repositories mit Name und URL
- Der Benutzer muss ein Repository auswählen (ConfirmCommand ist sonst deaktiviert)
- Nach "Zuweisen": `ProjectService.AddRepositoryAsync()` wird mit den Daten des ausgewählten Repository aufgerufen
- Das Repository wird dem Projekt zugeordnet
- Das Projekt wird neu geladen, um die neuen Repositories anzuzeigen
- Ein Projekt kann mehrere Repositories haben

**Umsetzung:** `ProjectDetailViewModel.RepositoryZuweisenAsync()` öffnet `RepositoryAssignDialog` modal und wartet auf Bestätigung; `RepositoryAssignDialog` verwaltet die Auswahl über `RepositoryAssignViewModel`

## Arbeitsverzeichnis im Repository

**Beschreibung:** Ein Projekt-Repository kann mit einem relativen Arbeitsverzeichnis innerhalb des Repositories gespeichert werden.

**Bedingungen:**
- Benutzer weist ein Repository zu oder bearbeitet das Arbeitsverzeichnis eines bereits zugewiesenen Repositories
- Die Remote-Verzeichnisstruktur kann erfolgreich geladen werden, oder der Dialog wechselt in den manuellen Eingabemodus

**Verhalten:**
- Bei erfolgreichem Strukturabruf wird eine Auswahlbox angezeigt. Sie enthält immer `"."` für das Repository-Root und danach die gefundenen Unterverzeichnisse.
- Ein erfolgreicher leerer Strukturabruf bleibt Auswahlmodus mit nur `"."`.
- Bei technischem Fehler, deaktiviertem Strukturabruf oder nicht unterstütztem Plugin wird eine manuelle TextBox angezeigt.
- Im Zuweisungsdialog startet die manuelle Eingabe mit `"."`.
- Im Bearbeiten-Dialog startet die manuelle Eingabe mit dem aktuell gespeicherten Arbeitsverzeichnis, damit vorhandene Werte nicht verloren gehen.
- Leere manuelle Eingaben werden als `"."` normalisiert.
- Absolute Pfade, Pfade mit `..`-Segmenten und Pfade mit ungültigen Zeichen werden abgelehnt.

**Umsetzung:** `DirectoryStructureBrowserService.GetDirectoryLoadResultAsync()` liefert einen `RepositoryStructureLoadResult`; `DirectoryStructureLoadHelper` übersetzt diesen in Auswahlmodus oder manuellen Eingabemodus. `RepositoryAssignViewModel` und `WorkingDirectoryEditViewModel` synchronisieren gültige manuelle Eingaben nach `SelectedWorkingDirectory`, bevor `ProjectService` speichert.

## Filter-Status ist flüchtig

**Beschreibung:** Der Aufgabenfilter wird nicht persistiert und wird bei jedem Öffnen der Ansicht zurückgesetzt.

**Bedingungen:**
- Benutzer setzt einen Filter (Alle / Aktiv / Archiviert)
- Benutzer navigiert weg von der Projektdetailansicht oder schließt die Anwendung
- Benutzer öffnet das Projekt erneut

**Verhalten:**
- Der gespeicherte Filter-Status wird auf den Standard "Alle" zurückgesetzt
- Alle Aufgaben werden angezeigt (kein Filter aktiv)
- Der Filter-Status ist nur für die aktuelle Sitzung relevant

**Umsetzung:** `ProjectDetailViewModel.WorkItemsFilter` wird als Property gespeichert, aber nicht in der Datenbank persistiert; beim Laden des Projekts wird der Filter immer auf `WorkItemFilterType.All` zurückgesetzt

## Aufgabenanzeige nach Abschlussstatus

**Beschreibung:** Die Projektdetailansicht trennt Aufgaben nach Abschlussstatus, damit laufende Arbeit direkt sichtbar bleibt und abgeschlossene Arbeit die Ansicht nicht dominiert.

**Bedingungen:**
- Aufgabe hat Status `New`, `Started` oder `Waiting`: nicht beendete Aufgabe
- Aufgabe hat Status `Completed`: beendete Aufgabe
- Aufgabe hat Status `Archived`: nicht Teil der offenen oder beendeten Projektdetail-Aufgabenlisten

**Verhalten:**
- Nicht beendete Aufgaben werden in der Aufgaben-Kachel direkt sichtbar angezeigt.
- Beendete Aufgaben werden im Register „Beendete Aufgaben" angezeigt.
- Das Register „Beendete Aufgaben" ist beim Öffnen der Projektdetailansicht initial zugeklappt.
- Das Register bleibt auch bei leerer Liste vorhanden und kann aufgeklappt werden.
- Die Trennung basiert auf dem Aufgabenstatus und ersetzt nicht den flüchtigen Aufgabenfilter.

**Umsetzung:** `ProjectDetailViewModel` baut aus der geladenen Aufgabenquelle getrennte Collections für nicht beendete und beendete Aufgaben auf; `ProjectDetailView.xaml` bindet diese an die direkt sichtbare Aufgabenliste und den Expander für beendete Aufgaben.

## Fokusmanagement in Projekt-Kachel

**Beschreibung:** Der Fokus wird automatisch auf das Projek**t-Name-Textfeld gesetzt.

**Bedingungen:**
- Projektdetailansicht wird geladen
- View ist vollständig initialisiert (`Loaded` Event)

**Verhalten:**
- Das `ProjectNameTextBox` Textfeld erhält automatisch den Fokus
- Benutzer kann sofort mit der Eingabe beginnen, ohne zuerst ein Textfeld anklicken zu müssen

**Umsetzung:** `ProjectDetailView.xaml.cs` im `Loaded` Event-Handler wird `ProjectNameTextBox.Focus()` aufgerufen

## Projektbezogener Schalter der smarten Orchestrierung

**Beschreibung:** Die smarte Orchestrierung ist je Projekt einzeln freizugeben. Der Schalter ist bewusster Opt-in und verhindert, dass allein der globale Smart-Modus sämtliche Projekte automatisch verarbeitet.

**Bedingungen:**
- `Project.SmartOrchestrationEnabled` ist ein persistiertes Pflichtfeld mit sicherem Default `false`.
- Bestandsprojekte erhalten `false` durch die Migration `20261220190810_AddProjectSmartOrchestrationEnabled`; neu angelegte Projekte nutzen ebenfalls den CLR-/Datenbank-Default `false`.
- Der Schalter ist in der Oberfläche nur im Orchestrierungsbereich sichtbar, der ausschließlich im globalen Verarbeitungsmodus `SmartOrchestration` existiert.

**Verhalten:**
- Bei `false` lehnt `SmartOrchestrationIngestionService.IngestAsync` ein neu eingehendes Ereignis nach eindeutiger Projektzuordnung und nach der retention-festen Idempotenzmarke, aber vor der Absender-Policy und durable Aufnahme ab: Es entstehen kein `ProjectOrchestrationEvent`, kein Stream-Watermark, keine Session-Benachrichtigung und kein Aufgabenstart.
- Die Ablehnung wird als Audit-Eintrag `ingestion_project_disabled` mit `Outcome = "rejected"` und handlungsanweisendem Fehlercode sichtbar; das Ingestion-Ergebnis ist transportseitig `Completed` mit `ProjectDisabled = true` und vermeidet dadurch eine Endlos-Wiederholung.
- Bei `true` bleibt die Aufnahme unverändert und durchläuft Absender-Policy, durable Speicherung und Host-Benachrichtigung.
- Der Schalter wirkt ohne Neustart, weil Ingestion, Batch-Zustellung und die Wiederanstoß-/Wiederherstellungspfade ihn jeweils frisch aus der Datenbank lesen. Bei `false` ist die automatische Verarbeitung des Projekts ausgeschaltet: Bereits vorgehaltene Ereignisse werden weder gebündelt noch zugestellt, und es wird für ereignisgetriebene Arbeit weder ein Host noch eine Session erzeugt oder über Rescan/Anwendungsneustart wiederhergestellt — aber auch nichts verworfen. Bei erneuter Aktivierung wird der Bestand ohne Neustart fortgesetzt; laufende Turns werden niemals hart abgebrochen, und Benutzer-Zwischenprompts bleiben als ausdrückliche Anwenderaktionen zustellbar — konsistent auch über Rescan, Pluginwechsel-Merkliste und Anwendungsneustart hinweg. Die projektbezogene Pause (`OrchestrationPaused`) bleibt davon getrennt die vorübergehende, feinere Steuerung bei grundsätzlich aktiviertem Projekt.
- Die Zwischenprompt-Ausnahme ist deterministisch auf Zwischenprompt-Arbeit begrenzt: Sessions, die bei deaktiviertem Projekt nur wegen Zwischenprompt-Arbeit starten, erhalten die eingeschränkte Initialprompt-Variante ohne Ereignisbewertungs- und Ereignisrekonstruktions-Anweisungen, und das Vertragswerkzeug `list_project_events` — der einzige Kanal, über den der Agent Ereignisse außerhalb zugestellter Batches entdecken könnte — verweigert bei deaktiviertem Projekt mit `ORCHESTRATION_DISABLED` ohne jede Ereignisdaten-Exposition (je Aufruf frisch geprüft; bei Reaktivierung sofort wieder offen). Die mutierenden Werkzeuge werden bewusst nicht gefiltert, damit vom Anwender beauftragte Zwischenprompt-Arbeit möglich bleibt.
- Wartende Benutzer-Zwischenprompts sind einzeln löschbar, solange ihr durable Zustand `Pending` ist. Löschung und Host-Claim erfolgen jeweils als atomarer statusbedingter Datenbankzugriff: Entweder gewinnt die Pending-only-Löschung und der Prompt wird niemals zugestellt, oder der Host gewinnt den `Pending`→`Processing`-Claim und die Anwendung meldet ehrlich, dass der Prompt nicht mehr entfernt werden konnte. Bereits zugestellte/verarbeitete Prompts, durable vorgehaltene Orchestrierungsereignisse und fachliche Auswirkungen sind nicht rückwirkend entfernbar; Ereignisse besitzen in der Warteschlange bewusst keine Löschbedienung.
- Ein fehlender Projekt-Datensatz wird fail-safe wie `false` behandelt; `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` wirft bei unbekannter Projekt-Id eine `InvalidOperationException`.

**Umsetzung:** `ProjectOrchestrationService.SetSmartOrchestrationEnabledAsync` persistiert den Schalter; `ProjectOrchestrationInsightService` projiziert ihn für die Anzeige. Verarbeitende Prüfstellen sind `SmartOrchestrationIngestionService.IngestAsync` (Neuaufnahme), `ProjectOrchestrationSessionManager` (`NotifyEventIngestedAsync`, `ResumeProjectIngestAsync`, `RunPendingWorkRescanAsync`, `RestoreSessionsAsync` — kein Hoststart/-wecken) sowie `ProjectOrchestrationSessionHost` (`PrepareNextDeliveryAsync` — keine Batchbildung/Zustellung; `DeliverPendingEventsAsync` — kein Sessionstart nur wegen durablem Bestand). `ProjectOrchestrationSessionManager.NotifyProjectReactivatedAsync` setzt den Bestand nach der Aktivierung gezielt fort. Der gemeinsame Ablehnungspfad der Ingestion liegt in `SmartOrchestrationIngestionService.RejectDeterministicAsync`; `ScmSmartWorkOrderPullService` unterdrückt die Host-Benachrichtigung über `result.ProjectDisabled`. Die prompt-only-Absicherung der Zwischenprompt-Ausnahme liegt in `OrchestrationPromptComposer.BuildInitialPrompt` (`userPromptOnly`-Variante samt `BuildUserPromptOnlyReinforcement`) und in `OrchestrationMcpToolService.ListProjectEventsAsync` (frischer Schalterlesezugriff je Aufruf, `ORCHESTRATION_DISABLED` fail-closed).

## Repository-Eindeutigkeit

**Beschreibung:** Ein Repository kann nur einem einzigen Projekt zugeordnet sein — geprüft über die kanonisierte Adresse, nicht die rohe Eingabe.

**Verhalten:**
- Schreibweisen wie `https://github.com/owner/repo.git`, `git@github.com:owner/repo.git` und `owner/repo` sind dieselbe Adresse; Groß-/Kleinschreibung ist unerheblich.
- Doppelte Zuordnungen werden bei Anlage, Suggestion und Import mit verständlicher Meldung abgelehnt — auch wenn die bestehende Zuordnung zu einem archivierten Projekt gehört.
- Historische Mehrfachzuordnungen aus Altbeständen werden beim Anwendungsstart kanonisiert und als sichtbarer Konflikt in der Projektdetailansicht erklärt; sie nehmen bis zur Auflösung nicht an der SCM-Ereignisverarbeitung teil.
- Auflösung über „Zuordnung entfernen": Sobald nur noch eine Zuordnung besteht, gilt sie automatisch wieder als eindeutig.

Details: [Repository-Eindeutigkeit und Orchestrierungs-Datenhaltung](repository-eindeutigkeit.md)
