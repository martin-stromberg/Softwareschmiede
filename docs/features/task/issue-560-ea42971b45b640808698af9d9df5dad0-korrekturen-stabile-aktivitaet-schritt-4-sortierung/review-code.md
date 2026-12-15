# Code-Review: Stabile Aktivitätssortierung im Datums-Modus

**Status: Keine Befunde**

Hinweis: Review im selben Agentenlauf (keine Unteragenten-Infrastruktur verfügbar); der vollständige Diff gegen den Basisbranch wurde durchgesehen.

## Geprüfte Aspekte

- **Exakte Ordnung:** Der Default-Zweig (Datums-Modus) in `CreateSortDescriptors` beginnt mit `SortTimestamp` Descending, dann `Priority`/`Title`/`Id` aufsteigend — entspricht exakt der geforderten Ordnung. Die drei gruppierten Zweige sind unverändert (Vorgehensentscheidung 3).
- **Einzige Mapping-Stelle:** `ActiveWorkItemPanelItem` wird ausschließlich in `MainWindowViewModel.MapActiveWorkItemPanelItem` erzeugt — kein zweiter Mapping-Pfad, der am alten Schema hängen könnte.
- **Datenquelle:** `OrderByDescending(a => a.LastActivityUtc ?? a.CreatedAt)` ist EF-übersetzbar (COALESCE), durch SQLite-Integrationstest belegt; Übrige Konsumenten (`CliUpdateSafetyService`, `RunningAutomationsCount`) sind ordnungsunabhängig.
- **Stabilitätsgarantien:** `LastActivityUtc` wird seit Schritt 3 nur bei bestätigter Prompt-Übergabe atomar monoton fortgeschrieben; Statuswechsel, Heartbeats, Prozessende schreiben ihn nicht — damit kann keine der verbotenen Umsortierungen auftreten. Der E2E belegt dies zusätzlich sichtbar.
- **Dokumentationskonsistenz:** Kein verbliebener Verweis auf „letzte Ausführung"/CLI-Start als Sortierdatum in XML-Kommentaren, Tooltips oder Hilfedoku (Repo-weite Suche durchgeführt); die Konsolen-Eingabe-Ausnahme ist an allen geforderten Stellen dokumentiert.
- **Tests:** Keine Coverage-Reduktion — die alten Assertions wurden durch stärkere ersetzt (Prioritäts-Inversion, widersprüchliche CLI-Startzeitpunkte, Tie-Break-Matrix); FlaUI-Methodenzahl unverändert (konsolidiert).
- **Formatierung:** `dotnet format --verify-no-changes` wird vor dem Abschluss geprüft.

## Befunde

Keine.
