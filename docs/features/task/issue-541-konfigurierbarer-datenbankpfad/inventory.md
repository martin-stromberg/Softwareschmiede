# Bestandsaufnahme: Konfigurierbarer Datenbankpfad

Analyse des bestehenden Codes bezogen auf die Anforderung aus `requirement.md` (GitHub-Issue #541): Der heute rein automatisch aus der Release-Art abgeleitete SQLite-Datenbankpfad soll konfigurierbar werden, inklusive optionalem Übernahme-Kopiervorgang und anwendungsgesteuertem Neustart.

## Zusammenfassung

**Vorhanden:**

- `DatabasePathResolver.ResolvePath(baseDirectory, testDbPathOverride)` — statische, DI-freie Auflösung **synchron vor dem Host-Aufbau** in `App.ConfigureServices` (`App.xaml.cs:182–184`); Priorität heute: `SOFTWARESCHMIEDE_TEST_DB_PATH` > produktive `version.json` → `%LocalAppData%\Softwareschmiede\softwareschmiede.db` > RC/versionslos/kaputt → `{BaseDirectory}\softwareschmiede.db`. Release-Klassifikation zentral in `UpdatePathChannelResolver.ResolveChannelForTagName` („-rc"-Infix).
- `Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!)` existiert bereits im Startprozess (`App.xaml.cs:193`) — das Erzeugen fehlender Zielverzeichnisse ist damit etabliert; die frische DB entsteht durch `db.Database.MigrateAsync()` (`App.xaml.cs:98`).
- Dialoginfrastruktur `IDialogService`/`WpfDialogService` (u. a. Ja/Nein-`ConfirmDialog`), Shutdown-Infrastruktur `IApplicationShutdownService`/`WpfApplicationShutdownService` sowie das Neustart-Vorbild `UpdateService.StartPreparedUpdateAsync` (externer Prozess → `Shutdown()`), bei dem ein PowerShell-Skript die exe nach dem Update neu startet.
- Vollständige Unit-Testabdeckung der heutigen Auflösung (`DatabasePathResolverTests`, 7 Facts/Theories) und eine starke E2E-Infrastruktur: konsolidierte FlaUI-Tests (`End2EndTest` in `MainTest.cs` + Partials), `WpfTestBase` mit `LaunchApp` (Env-Var-Durchreiche inkl. `SOFTWARESCHMIEDE_TEST_DB_PATH`), **`RestartAppPreservingDatabase` (DB-erhaltender Neustart als Testhilfe bereits vorhanden)**, `UpdateE2EFixture` (simuliertes Installationsverzeichnis mit eigener `version.json` — steuert die Release-Art) und protokollbasierte Nachweise statt Timeouts.

**Nicht vorhanden (offensichtliche Lücken):**

- **Kein dateibasierter Bootstrap-Konfigurationsmechanismus**: `AppSettingService` (und alle anderen Einstellungs-Services wie `WorkingDirectorySettingsService`) speichern ausschließlich in der SQLite-Datenbank selbst (`AppSetting`-Tabelle) — für die Pfadkonfiguration wegen des Henne-Ei-Problems ungeeignet. Die einzige vorhandene Datei-Konfiguration ist `version.json`, ein reines Lese-Artefakt des Release-/Update-Prozesses ohne benutzerdefinierbare Werte. Auch kein `appsettings.json` o. ä. im App-Projekt.
- Kein konfigurierbarer Auflösungsmodus, kein Enum für den Modus, kein Einstellungsschlüssel für einen Datenbankpfad.
- **Keine Datenbank-Kopier- oder Pfadwechsel-Logik** — die DB-Datei wird nirgends kopiert/verschoben; das Update-Skript kopiert nur Programmdateien.
- **Kein Selbst-Neustart-Mechanismus** (eigene exe erneut starten): `WpfApplicationShutdownService` kann nur beenden; der einzige Neustart läuft indirekt über das externe Update-Skript.
- **Keine Drei-Wege-Abfrage** (Kopieren/Frisch/Abbrechen) — `ConfirmDialog` ist nur Ja/Nein.
- **Kein Verzeichnis-Auswahldialog** (Folder-Browser) im gesamten Produktivcode; `DirectoryStructureBrowserService` ist entgegen der Annahme in der Anforderung kein lokaler Verzeichniswähler, sondern lädt Verzeichnisstrukturen **externer Git-Repositories** über Git-Plugins.
- Keine Gruppe „Datenbank" in den Einstellungen; der Tab „Allgemein" enthält heute nur Designmodus, Arbeitsverzeichnis, Updates und den Konsolentest-Button.
- Die Anwendung ist mehrinstanzfähig — es existiert kein Mutex/Instanz-Schutz, der einen Pfadwechsel bei laufenden Zweitinstanzen behandeln würde.

**Test-Ausgangszustand** (Details und Nachweise in [inventory/tests.md](inventory/tests.md)):
Regular-Lanes vollständig grün: `Softwareschmiede.Tests` (`Category!=OsInterface`) **3053 bestanden / 0 fehlgeschlagen / 3 übersprungen** (plattformbedingte Skips), `Softwareschmiede.IntegrationTests` **445/445**, `Softwareschmiede.StatusServer.Tests` **184/184**. OsInterface-Lane von `Softwareschmiede.Tests` (alle konsolidierten FlaUI-E2E-Tests, 17 m 49 s): **84 bestanden / 2 fehlgeschlagen / 5 übersprungen** — die 2 Fehlschläge (`General_UpdateStartvarianten_E2E`, `General_RepositoryAndWorkItems_E2E`, beide FlaUI-`TimeoutException`) sind als Ausgangslauf-Fehlschläge dokumentiert; 5 ConPTY-Testmethoden werden in dieser Sandbox sauber übersprungen (`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`). Verbleibende Lücke: OsInterface-Lane der IntegrationTests nicht ausgeführt; durch den Bündel-Abbruch nicht gelaufene E2E-Szenarien sind in tests.md aufgelistet.

## Details

- [Datenmodell](inventory/models.md) — `AppSetting`, `SoftwareschmiedeDbContext`, `version.json`
- [Logik](inventory/logic.md) — `DatabasePathResolver`, `App.xaml.cs`-Startprozess, `AppSettingService`, `UpdatePathChannelResolver`, `UpdateService`/Shutdown, Dialoge, Testkonfiguration
- [Enums](inventory/enums.md) — `UpdateChannel`, `UpdateMode` und Persistenzkonventionen
- [Interfaces](inventory/interfaces.md) — `IApplicationShutdownService`, `IDialogService`, `IUpdateService`, `IUpdateProcessLauncher`
- [UI](inventory/ui.md) — `SettingsView`/`SettingsViewModel`, Tab „Allgemein", Konventionen, fehlende Bausteine
- [Tests](inventory/tests.md) — Test-Ausgangszustand mit Nachweisen, bestehende Testklassen und Hilfsmethoden
