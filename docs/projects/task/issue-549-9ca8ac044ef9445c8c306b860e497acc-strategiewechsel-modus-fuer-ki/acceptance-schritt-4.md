# Abnahmeprüfung – Entwicklungsschritt 4

## Ergebnis

**Status:** Anforderung vollständig erfüllt

## Abweichungen

Keine.

## Hinweise

### Repository-Eindeutigkeit (erfüllt)

- **Kanonisierung:** `src/Softwareschmiede/Application/Services/RepositoryCanonicalizer.cs` bildet HTTPS-/SSH-SCP-/Kurzalias-Formen auf dieselbe host/pfad-förmige, kleingeschriebene Endform ab (`.git`-Suffix und trailing Slash entfernt, Großschreibung egal, Schema transportneutral, Legacy-Typ `GitHub` und Prefix `Softwareschmiede.GitHub` in einer Familie). `EnsureDefaultHost` stabilisiert die Endform pluginunabhängig (Kurzalias `owner/repo` → `github.com/owner/repo`), sodass der Schlüssel nicht davon abhängt, ob der Plugin-Normalisierer zur Laufzeit griff. Testbelegt in `RepositoryUniquenessTests.Canonicalize_MapsMixedFormsToSameKey` (Großbuchstaben, `.git`, trailing Slash, SCP-SSH) und in den Migrationstests mit HTTPS/SSH/Kurzalias-Mischformen.
- **DB-Ebene:** eigene normalisierte Spalte `CanonicalAddress` plus gefilterter Unique-Index `UX_GitRepositories_CanonicalAddress` (`[CanonicalAddress] IS NOT NULL AND [UniquenessConflict] = 0`, Migration `src/Softwareschmiede/Migrations/20261213053406_AddOrchestrationDataFoundations.cs`). Der Filter ist die korrekte Lösung des Plan-Konflikts „DB-Erzwingung" vs. „Migration darf an Altbestand-Mehrfachzuordnungen nicht scheitern": Zum Migrationszeitpunkt ist die Spalte überall NULL, der idempotente Start-Backfill (`App.xaml.cs`, nach `MigrateAsync`) kanonisiert und konfliktmarkiert atomar in einem SaveChanges.
- **Anwendungsebene:** `RepositoryUniquenessService.EnsureAssignableAsync` prüft über **alle** Zeilen inklusive konfliktmarkierter und archivierter Projekte; verständliche Meldung nennt Repository- und Projektnamen samt Auflösungsweg (`RepositoryAlreadyAssignedException`). Einziger persistierender Anlagepfad ist `ProjectService.AddRepositoryAsync` (beide Overloads konvergieren, Zeile ~188) — Importpfade sind damit zwingend eingeschlossen; der kanonische Vorabfilter in `GetUnassignedRepositoriesAsync` wird im Projektlisten-Importpfad (`ProjectListViewModel:188`) genutzt. Geprüft: `DevelopmentProcessService.cs:801` erzeugt nur einen transienten In-Memory-Fallback, keine Persistenz.
- **Archivierung gibt Adresse nicht frei:** testbelegt (`AddRepositoryAsync_RejectsDuplicate_WhenOwningProjectIsArchived`, Meldung enthält „archivierte").
- **Keine `candidates[0]`-Willkür:** `ScmWorkOrderEventIngestionService` (~Zeile 268–283) endet bei Mehrfachkandidaten oder konfliktmarkierten Zeilen mit verständlicher, redigierter Failed-Konfliktdiagnose; `candidates[0]` wird erst nach dem Eindeutigkeitsausschluss verwendet. Testbelegt in den 2 neuen `ScmWorkOrderEventIngestionServiceTests`.
- **UI:** Fehlerbanner der Projektdetailansicht (neu), Konflikt-Kachel mit Erklärung und Auflösungsweg, „Zuordnung entfernen" mit Rückbestätigung und service-seitiger Neubewertung (`ReevaluateConflictFlagsAsync` nach dem Entfernen).
- Einschränkung (nicht kriterienrelevant): Der Zuweisungsdialog (`RepositoryAssignViewModel:277`) nutzt den kanonischen Vorabfilter nicht — Dubletten werden dort weiterhin angeboten, aber beim Bestätigen verständlich abgelehnt (E2E-belegt); Check-then-act ohne Transaktion hat im theoretischen Rennfall den Unique-Index als Rückhalt (dann ohne verständliche Meldung — in einer Desktop-Einzelplatz-App praktisch irrelevant).

### Migrationen (erfüllt)

- `src/Softwareschmiede.IntegrationTests/Infrastructure/ProjectOrchestrationDataMigrationTests.cs`: echte Migrationskette (`MigrateAsync(PreviousMigration)` → `MigrateAsync(Migration)`) gegen reale SQLite-Dateien, Testdaten per Roh-SQL gegen das alte Schema — kein Selbsttest des aktuellen Modells. Belegt: Migration scheitert nicht an Mehrfachzuordnungen; Backfill kanonisiert HTTPS/SSH/Kurzalias einheitlich; Idempotenz; Konfliktauflösung hebt Markierung auf; gefilterter Index lehnt neue Duplikate ab; nichts wird gelöscht (Zerstörungsfreiheit explizit assertiert). Konventionen (Unix-Millis, Enums als Text, Legacy-Schema-Pinning deutscher Tabellennamen) sind im DbContext-Diff eingehalten.

### Projekt-Orchestrierungsdaten (erfüllt)

- `Projekte.OrchestrationSessionId` (max. 128), `OrchestrationPrompt` (unbegrenztes TEXT, keine Längenbegrenzung im Model), `OrchestrationPaused` — les-/schreibbar über `ProjectOrchestrationService` mit Roundtrip-Test (`ProjectOrchestrationData_RoundTrips_PromptSessionIdAndPause`). Leerer Projekt-Prompt = null = „kein zusätzlicher Prompt" (`EmptyPrompts_AreValid_AndMeanNoPrompt`).

### Prompt-Speicherarchitektur (erfüllt)

- Globale Entität `OrchestrationPrompts` nach `PromptTemplate`-Muster: unbegrenztes Textfeld, `UpdatedUtc` (Unix-Millis), SHA-256-Hash — nicht `AppSetting`. Test `GlobalPrompt_PersistsInOwnEntity_NeverInAppSettings` belegt den Nicht-AppSetting-Nachweis; `GlobalPrompt_ExceedsAppSettingLimit_WithoutProblem` speichert 20.000 Zeichen jenseits des 2000er-Limits.
- 64-KiB-Grenze als UTF-8-Bytegrenze in `OrchestrationPromptValidator` (für beide Prompts); Ablehnung mit verständlicher Meldung statt Trunkierung (`PromptTooLongException` benennt Größe und „wurde nicht gespeichert"); Tests bytegenau inkl. Multibyte und Werterhalt des Vorgängers (`ProjectPrompt_RejectsOversize_KeepingPreviousValue`).

### Ereignisspeicher (erfüllt)

- `ProjectOrchestrationEventStore`: durable Aufnahme in SQLite-Transaktion, EventKey-Dedup idempotent ohne Sequenzverbrauch, Neustarttest über zwei DbContext-Generationen gegen reale SQLite-Datei ohne Verlust (`IngestedEvents_SurviveRestart_WithUnmodifiedPayload`).
- **256-KiB-Trunkierung:** SHA-256 der vollständigen Originalpayload vor der Trunkierung; Multibyte-sicherer Schnitt (Fortsetzungsbyte-Rücklauf, kein Zeichenbruch) — testbelegt (`RawPayload_OverLimit_IsTruncatedWithPreTruncationHash`).
- **Lokale Zustellsequenz:** `MAX+1` innerhalb derselben Transaktion mit Unique-Index `(ProjectId, LocalSequence)` als Rückhalt — testbelegt strikt monoton, lückenlos 1..n je Projekt, eigenständiger Sequenzraum je Projekt, neustartfest. Zum skeptischen Prüfpunkt: Transaktionsabbrüche können **keine** Lücken erzeugen, weil die Sequenz nur bei erfolgreichem Commit verbraucht wird; Dedup verbraucht keine Sequenz (testbelegt `Ingest_DeduplicatesSameEventKey_WithoutGap`). Konkurrierende Ingests sind nicht testbelegt, können jedoch konstruktionsbedingt nur eine Unique-Verletzung (fehlgeschlagener Ingest vor Commit), niemals eine Lücke oder Doppeltvergabe erzeugen — vertragskonform, aber als Verhalten nicht explizit dokumentiert. Plangemäße Retention-Löschung (`DeleteCompletedBefore`, nur Abgeschlossene) erzeugt Lücken am unteren Ende — vom Plan in Schritt 9 so vorgesehen und für die `afterSequence`-Vorwärtsblätterung unschädlich.
- **Serversequenz als Herkunftsfeld:** `ServerSequence`-Spalte, Roundtrip testbelegt (`events[0].ServerSequence.Should().Be(4711)`).
- **Batch-Lifecycle:** vorgehalten/zugestellt/in Verarbeitung/abgeschlossen mit Batch-ID, `DeliveredUtc`/`CompletedUtc`, Zählstand je Status; 32er-Obergrenze service-erzwungen, Reihenfolge strikt nach lokaler Sequenz. Hinweis für Schritt 6: Die 1-MiB-normalisiertes-JSON-Batchgrenze wird hier noch nicht erzwungen (Batchbildung als Prompt-Bündelung ist Schritt-6-Gegenstand; Schritt 4 fordert nur den Lifecycle-Nachweis).

### Audit-Schema (erfüllt)

- `ProjectOrchestrationAuditEntries` enthält alle Plan-Pflichtfelder: `ProjectId` (FK), `CanonicalRepositoryAddress` als Pflichtfeld **und indiziert** (Migrationstest auf Spalten/Indizes), `RepositoryNodeId`, `SessionId`, `CliRunId`, `BatchId`, `EventId`, `ToolName`, `RequestId`, `RedactedParameters`, `ConfirmationId` + `ConfirmationUsed` (Bestätigungskennung samt Verwendungsvermerk), `Outcome`/`ErrorCode`, `TimestampUtc`, `CorrelationId`. Service validiert Pflichtfelder und 128-Zeichen-Kennungsgrenzen (testbelegt). Keine Geheimnisfelder im Schema; Parameter werden nur redigiert übergeben (konventionsgemäß, die befüllende Redaction ist Schritt 5). Die MCP-spezifischen Grenzen (1 MiB Toolpayload, JSON-Tiefe 16, unbekannte Felder) sind Werkzeugvertrags-Gegenstand des Schritts 5 und für Schritt 4 nicht anwendbar.

### FlaUI-E2E (erfüllt)

- Genau ein konsolidierter Test `E2E_RepositoryUniqueness.RepositoryUniqueness_Lifecycle` (1 Methode, 3 Phasen, ein echter App-Neustart) — minimale Methodenzahl ohne Abdeckungsreduzierung. Inhaltlich prüft er die **fachlichen** Kriterien, nicht Nebenbefunde: verständliche Ablehnung mit Assertion auf Meldungstext („bereits dem Projekt" + Projektname), Altbestand-Simulation mit DB-Verifikation der Backfill-Konfliktmarkierung, Sichtbarkeit der Konflikt-Kachel, Auflösung über die UI mit DB-Verifikation der Konfliktfreiheit, anhaltende Eindeutigkeit nach Auflösung. 4 Screenshots in `evidence/` vorhanden, in `test-results.md` referenziert und in `review-usability.md` dokumentiert sichtgeprüft (lesbare Banner, prominente Kachel, korrekte Projektbenennung). Dateinamen-Referenzen konsistent (kurze Dateinamen, keine Filename-too-long-Problematik).

### Scope / klassischer Modus (erfüllt)

- Diff enthält keine MCP-Server-/Session-/Modus-Implementierung (Schritte 5/6/7): Die neuen Orchestrierungs-Services sind Datenhaltungsbausteine, noch nicht in eine produktive Ingestion verdrahtet — schrittkonform, da die Akzeptanzkriterien Service-/Testebene fordern. Einzige Verhaltensänderung am klassischen Pfad ist die geforderte Konfliktdiagnose statt stiller Willkür.
- Grüne Bestandstests sind in `test-results.md` dokumentiert (3289/0 stable Lane, 472/0 Integrationstests, Format-Check sauber); die unabhängige Lauf-Verifikation obliegt dem parallel prüfenden Orchestrierer (diese Prüfung durfte keine Builds/Tests ausführen).
