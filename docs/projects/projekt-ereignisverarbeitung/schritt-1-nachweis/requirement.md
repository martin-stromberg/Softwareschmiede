# Übersetzte Anforderung: Per-Projekt-Schalter für die smarte Orchestrierung (Vorlauf)

## Anforderungstyp

`Feature-Wunsch`

## Fachliche Zusammenfassung

Jedes Projekt erhält einen persistierten Schalter zum Aktivieren/Deaktivieren der smarten Orchestrierung (FA-7). Deaktivierte Projekte werden von der Verarbeitung ausgenommen: Ihre eingehenden SCM-Ereignisse lösen weder Orchestrierung noch Aufgabenstart aus. Die Ablehnung wird nachvollziehbar ausgewiesen (Audit) statt lautlos verworfen und erzeugt keine endlose Wiederholungsschleife. Der Schalter ist ein projektbezogener Filter an der bestehenden Ingestion-Stelle (`SmartOrchestrationIngestionService`). Bestandsprojekte und neu angelegte Projekte starten mit deaktiviertem Schalter (sicherer Default); die Aktivierung ist bewusster Opt-in des Anwenders je Projekt.

## Fachlicher Scope

- **Verarbeitungseinheit:** Ein einzelnes Projekt (`Project`) mit seinen zugeordneten Git-Repositories; gefiltert wird je eingehendem smartem SCM-Arbeitsauftrag (Transportauftrag der Consumer-Art `SmartOrchestration`).
- **Auslösende Ereignisse:** (a) Nutzeraktion: Anwender aktiviert/deaktiviert den Schalter in der Projekt-Detailansicht; (b) Systemereignis: Eingehender smarter SCM-Arbeitsauftrag im Pull-Dienst, der einem Projekt zugeordnet wird.
- **Erwartete Wirkung:** Bei deaktiviertem Projekt wird kein Ereignis in den projektbezogenen Orchestrierungsspeicher aufgenommen, keine Orchestrierung angestoßen und keine Aufgabe gestartet; die Ablehnung ist im Orchestrierungs-Audit des Projekts nachvollziehbar sichtbar. Der Transportauftrag endet kontrolliert ohne Endlos-Wiederholung. Bei aktiviertem Projekt verhält sich die Aufnahme wie bisher. Der Wechsel des Schalters wirkt ohne App-Neustart.
- **Umgang mit fehlenden Objekten:** Der Schalter existiert als persistiertes Feld am `Project`-Datensatz — er kann zur Laufzeit nicht fehlen (Datenbank-Default). Bestandsprojekte erhalten durch die Migration den sicheren Default „deaktiviert".
- **Scope-Ausschlüsse:**
  - Die endgültige transportseitige Endbehandlung abgelehnter Ereignisse (Zusammenhang mit dem `NotApplicable`-Endverhalten) wird erst in Schritt 5 des Gesamtprojekts konsistent geklärt. Dieser Schritt begnügt sich mit einer erkennbaren, nicht endlosschleifenden Behandlung mit Vermerk (Präzedenzfall `PolicyRejected`). — Status: bestätigt (durch Auftraggeber in der Schrittbeschreibung festgelegt, 2026-12-21)
  - ~~Bereits vor dem Deaktivieren durable aufgenommene, noch nicht zugestellte Ereignisse eines Projekts werden nicht rückwirkend verworfen; der Schalter wirkt als Filter an der Ingestion auf neue eingehende Ereignisse.~~ — Status: **überstimmt durch Anwenderentscheidung 2026-12-20** (nach erster Abnahme): Der Schalter wirkt vollständig — downstream bei Batch-Bildung, Zustellung, Hoststart, Rescan und Session-Wiederherstellung. Deaktivieren pausiert die gesamte Projekt-Orchestrierung; durable Ereignisse bleiben erhalten und werden bei Reaktivierung weiterverarbeitet; laufende Turns werden nicht hart abgebrochen; Zwischenprompts (Anwenderaktionen) bleiben zustellbar.

## Betroffene Klassen und Komponenten

- Datenmodell: `Project` (neues persistiertes Feld, z. B. `SmartOrchestrationEnabled`), EF-Migration
- Logik: `SmartOrchestrationIngestionService` (Filter an der Ingestion), ggf. `ProjectOrchestrationService` (Setzen des Schalters), `ProjectOrchestrationAuditService` (Ablehnungsvermerk)
- Enums/Records: `SmartIngestionResult` (Erweiterung um Erkennungsmerkmal der projektbedingten Ablehnung)
- UI: `ProjectDetailView.xaml` / `ProjectDetailViewModel` (Schalter im Orchestrierungsbereich)
- Backup: Benutzer-Backup-DTOs des Projekts, falls im Projekt vorhanden (zu prüfen)
- Tests: Unit-/Integrationstests der Ingestion, FlaUI-E2E-Test des Schalters, `EnumCoverageTests` falls neue Enum-Mitglieder

## Implementierungsansatz

- Neues `bool`-Feld am `Project` mit Default `false` (sicherer Default; Bestands- und Neuprojekte deaktiviert). Neuanlage-Dialogstrecke prüfen: Der Default greift ohne explizite Setzung.
- EF-Migration per `dotnet ef migrations add` erzeugen.
- In `SmartOrchestrationIngestionService.IngestAsync` nach erfolgreicher Projektzuordnung (eindeutiger Kandidat) und vor der durable Aufnahme: Ist der Schalter deaktiviert, wird das Ereignis nicht aufgenommen; stattdessen Audit-Eintrag (ablehnend, mit Grund) und transportseitiger Abschluss nach dem Präzedenzfall der Absender-Policy-Verwerfung (`Completed` mit Erkennungsflag) — kein Endlos-Retry, keine stille Verwerfung.
- UI: Schalter im Orchestrierungsbereich der Projekt-Detailseite, an das vorhandene Bedienmuster der projektbezogenen Pause angelehnt; Wirksamkeit ohne Neustart, weil die Ingestion den Schalter pro Ereignis aus der Datenbank liest.
- Backup-Vollständigkeit: falls ein Benutzer-Backup des Projekts existiert, Aufnahme des Feldes mit Default-Wert für alte Backups.

## Konfiguration

Pro Datensatz (projektbezogen), persistiert in der SQLite-Datenbank; kein Eintrag in den Anwendungseinstellungen.

## Akzeptanzkriterien (aus der verbindlichen Schrittbeschreibung)

1. Die smarte Orchestrierung ist pro Projekt einzeln aktivier- und deaktivierbar; bei deaktiviertem Projekt wird kein Ereignis orchestriert und keine Aufgabe gestartet — nachvollziehbar ausgewiesen statt lautlos verworfen und ohne endlose Wiederholungsschleife.
2. Bestandsprojekte (und neu angelegte Projekte) starten mit deaktiviertem Schalter — der sichere Default ist umgesetzt und dokumentiert; die Aktivierung ist bewusster Anwender-Opt-in je Projekt; der Wechsel des Schalters wirkt ohne App-Neustart auf die Verarbeitung.
3. Der Schalter greift unabhängig vom Aktivierungszustand der globalen smarten Orchestrierung: Selbst bei aktiviertem Smart-Modus wird ein deaktiviertes Projekt niemals verarbeitet.

## Offene Fragen

Keine — die Festlegungen der Schrittbeschreibung (sicherer Default, Filter an der Ingestion, Präzedenzfall `PolicyRejected` für diesen Schritt) sind verbindlich vorgegeben. Der einzige verbleibende Klärungspunkt ist der oben als Scope-Ausschluss markierte Umgang mit bereits vorgehaltenen Ereignissen (konservativ: kein rückwirkender Verwurf).
