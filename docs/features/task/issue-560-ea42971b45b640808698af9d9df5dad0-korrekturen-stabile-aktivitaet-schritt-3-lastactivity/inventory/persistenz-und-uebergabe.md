# Detailinventar: Persistenz und Übergabevertrag

- `WorkItem` (`src/Softwareschmiede/Domain/Entities/WorkItem.cs`) besitzt `CreatedAt`, `LastHeartbeatUtc`, `LastCliStartUtc`, aber noch kein `LastActivityUtc`.
- `SoftwareschmiedeDbContext` speichert Zeitstempel als Unix-Millisekunden (`long`) und pinnt historische Tabellen-/Spaltennamen. Die Aufgabentabelle heißt `Aufgaben`; `LastCliStartUtc` ist als `LetzterCliStartUtc`, `CreatedAt` als `ErstellungsDatum` persistiert.
- `WorkItemService` bündelt vorhandene Aufgaben-Schreibpfade und besitzt bereits prozessweite Run-Gates, aber noch keine atomare Maximum-Aktualisierung für Aktivität.
- `CliPromptSubmission` trennt `Handover` und `TurnCompletion`; `Handover` ist der verbindliche Übergabepunkt. Synchrone Vorprüfungs-/Busy-Ausnahmen bedeuten keine bestätigte Übergabe.
- `ICliSession.WritePromptAsync`/`IAcpSession.SendPromptAsync` liefern diesen Vertrag modeübergreifend.
- Die technische Session-Infrastruktur darf die Aktivität nicht selbst setzen, damit SCM-Kanalproben und Steuerinteraktionen ausgeschlossen bleiben.
