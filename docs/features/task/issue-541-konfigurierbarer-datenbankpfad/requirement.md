# Übersetzte Anforderung: Konfigurierbarer Datenbankpfad

**Quelle:** GitHub-Issue #541
**Branch:** `task/issue-541-konfigurierbarer-datenbankpfad`

## Fachliche Zusammenfassung

Der Datenbankpfad der SQLite-Datenbank (`softwareschmiede.db`), der heute ausschließlich automatisch über `DatabasePathResolver.ResolvePath` aus der Release-Art (produktiver Tag vs. RC/versionslos, klassifiziert via `UpdatePathChannelResolver.ResolveChannelForTagName`) abgeleitet wird, soll in den Einstellungen konfigurierbar werden. Der Anwender kann wählen zwischen (a) der bisherigen automatischen Trennung je nach Release-Art und (b) einem explizit angegebenen, spezifischen Datenbankpfad. Bei einem Wechsel des wirksamen Pfads prüft die Anwendung, ob im Zielpfad bereits eine Datenbankdatei liegt: Falls ja, wird diese ohne weitere Abfrage verwendet; falls nein, fragt die Anwendung, ob die bisherige Datenbankdatei dorthin kopiert werden soll — bei Ablehnung startet der neue Pfad mit einer frischen, leeren Datenbank. Der Pfadwechsel wird erst nach einem Neustart der Anwendung wirksam, den die Anwendung dabei selbst auslöst. Ziel: In der Testversion (RC) wahlweise mit einem separaten Datenbestand arbeiten oder auf den produktiven Bestand (`%LocalAppData%\Softwareschmiede\softwareschmiede.db`) zugreifen.

## Fachlicher Scope

- **Verarbeitungseinheit:** Die *Konfiguration des wirksamen Datenbankpfads einer Installation* (Einstellwert + daraus resultierender Datenbankdatei-Pfad) sowie der einmalige *Wechselvorgang des Datenbankpfads* inklusive optionaler Übernahme (Kopie) der bisherigen Datenbankdatei `softwareschmiede.db` in den neuen Pfad.
- **Auslösende Ereignisse:**
  - Nutzeraktion: Ändern der Datenbankpfad-Konfiguration in den Einstellungen (Umschalten automatische Trennung ↔ spezifischer Pfad bzw. Ändern des spezifischen Pfads) und Bestätigen der Änderung.
  - Nutzeraktion im Wechseldialog: Beantwortung der Abfrage „bisherige Datenbank in den neuen Pfad übernehmen?" (nur wenn im Zielpfad keine Datenbankdatei existiert).
  - Systemereignis: Der von der Anwendung ausgelöste Neustart, bei dem der neue Pfad erstmals wirksam aufgelöst wird.
- **Erwartete Wirkung:** Nach dem Neustart arbeitet die Anwendung sichtbar mit der Datenbank am neuen wirksamen Pfad: Bei übernommener/vorhandener Datenbank sind der bisherige Datenbestand (Projekte, Repositories, Aufgaben etc.) verfügbar; bei abgelehnter Übernahme startet die Installation mit leerem Bestand. Ohne Pfadwechsel bleibt das bisherige Verhalten (automatische Trennung produktiv/RC über `DatabasePathResolver`) unverändert.
- **Umgang mit fehlenden Objekten:**
  - *Zielpfad-Verzeichnis existiert nicht:* beim Wechsel erzeugen (analog zum heutigen `Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!)` in `App.xaml.cs`/`ConfigureServices`).
  - *Datenbankdatei im Zielpfad existiert nicht:* Abfrage an den Anwender — bei Zustimmung Kopie der bisherigen Datei erzeugen; bei Ablehnung keine Datei erzeugen, die frische Datenbank entsteht beim nächsten Start durch den bestehenden Migrationslauf (`db.Database.MigrateAsync()` in `App.xaml.cs`).
  - *Datenbankdatei im Zielpfad existiert bereits:* wiederverwenden — keine Abfrage, keine Kopie.
  - *Konfigurationswert fehlt (Erstinstallation/nie geändert):* wiederverwenden des Bestandsverhaltens — automatische Trennung ist der Default.
- **Scope-Ausschlüsse:**
  - Keine Migration/Zusammenführung zweier bestehender Datenbankinhalte — die Übernahme ist eine reine Dateikopie in einen Pfad, in dem noch keine Datenbank liegt.
  - Kein Verschieben (Move) der bisherigen Datenbank: Die Quelldatei wird kopiert, nicht gelöscht; die bisherige Datenbank bleibt am alten Pfad erhalten (Annahme aus „übernommen (kopiert)" im Issue-Zusatzkontext).
  - Kein Wechsel zur Laufzeit ohne Neustart — der Neustart ist ausdrücklich Teil der Anforderung.
  - Keine Berücksichtigung laufender Hintergrundarbeit beim Neustart über die bestehenden Beendigungsmechanismen hinaus (kein spezielles Warten auf laufende Aufgaben; Annahme — siehe Offene Fragen).
  - Der Testinfrastruktur-Override `SOFTWARESCHMIEDE_TEST_DB_PATH` behält höchste Priorität und wird von der neuen Konfiguration nicht verdrängt (Annahme — bestehendes Verhalten soll nicht gebrochen werden).

## Betroffene Klassen und Komponenten

### Bestehende, voraussichtlich zu ändernde Artefakte

- `src/Softwareschmiede/Infrastructure/Data/DatabasePathResolver.cs` — zentrale Auflösung des wirksamen Pfads. Muss zusätzlich zur Release-Art-Klassifikation einen konfigurierten Modus (automatisch vs. spezifischer Pfad) und den konfigurierten Pfad berücksichtigen. Da die Auflösung synchron und vor dem DI-Aufbau in `ConfigureServices` läuft, kann die Konfiguration nicht aus der Datenbank gelesen werden (Henne-Ei-Problem) — die Pfadkonfiguration muss aus einer dateibasierten Bootstrap-Quelle stammen (z. B. Konfigurationsdatei neben `version.json`/im Anwendungsverzeichnis oder unter `%LocalAppData%\Softwareschmiede`; konkrete Wahl ist Teil der Planung).
- `src/Softwareschmiede.App/App.xaml.cs` — `ConfigureServices` (Zeilen ~179–200): Übergabe der aufgelösten Konfiguration an `DatabasePathResolver.ResolvePath`; ggf. Protokollierung des wirksamen Pfads und Modus.
- `src/Softwareschmiede.App/ViewModels/SettingsViewModel.cs` — neue Einstellungsgruppe „Datenbank" (voraussichtlich im Tab „Allgemein"): Auswahl Modus (automatische Trennung / spezifischer Pfad), Pfad-Eingabe inkl. Verzeichnisauswahl (bestehender `DirectoryStructureBrowserService` bzw. Dialogmechanismen der Settings-Seite als Referenz), Validierung, Wechsel-Erkennung (wirksamer Pfad vorher/nachher), Auslösung der Übernahme-Abfrage und des Neustarts.
- `src/Softwareschmiede.App/Views/SettingsView.xaml` (+ `SettingsView.xaml.cs`) — UI für die neue Einstellungsgruppe, Bestätigungsdialoge (Übernahme-Abfrage, Neustart-Hinweis) über den bestehenden Dialogmechanismus (`IDialogService`/`WpfDialogService`, `src/Softwareschmiede.App/Services/`).
- `src/Softwareschmiede/App.xaml.cs`-nahe Shutdown-/Neustart-Infrastruktur: `WpfApplicationShutdownService` (`IApplicationShutdownService`) beendet heute nur; für den Neustart ist ein Mechanismus nötig, der die eigene exe erneut startet und anschließend `Shutdown` auslöst (vgl. Update-Pfad: `UpdateService.StartPreparedUpdateAsync` startet ein Skript und ruft `_shutdownService.Shutdown()` — ein vergleichbares, aber einfacheres Muster ohne Update-Skript).
- `src/Softwareschmiede/Application/Services/AppSettingService.cs` — nur bedingt: Die Pfadkonfiguration selbst kann wegen des Henne-Ei-Problems *nicht* in der SQLite-DB (`AppSettings`-Tabelle) liegen. Denkbar ist, die Datei-Bootstrap-Konfiguration als neue Infrastrukturkomponente (z. B. `DatabasePathConfigurationStore`) zu etablieren; `AppSettingService` bliebe dann unverändert.

### Neu zu erstellende Artefakte (Vorschlag, keine feste Vorgabe)

- Dateibasierter Konfigurationsspeicher für die Datenbankpfad-Einstellung (Modus + spezifischer Pfad), synchron lesbar vor dem Host-Aufbau.
- Service für den Wechselvorgang: Prüfung „Datenbank im Zielpfad vorhanden?", Dateikopie der bisherigen `softwareschmiede.db` (inkl. Fehlerbehandlung bei gesperrter/unlesbarer Datei), Orchestrierung von Abfrage → Kopie → Neustart.
- Enum für den Auflösungsmodus (z. B. `DatabasePathMode.Automatic` / `.Custom`) — Benennung orientiert sich an den Bestandskonventionen (`UpdateChannel`, `ScmAccountMode` etc.).

### Tests

- Unit-Tests für die erweiterte Pfadauflösung (Modus automatisch produktiv/RC unverändert, Modus spezifisch, Test-Override unverändert prioritär, fehlende/kaputte Bootstrap-Konfiguration fällt auf automatisch zurück).
- Unit-/Integrationstests für den Wechselvorgang: Zielpfad mit vorhandener DB (keine Abfrage, keine Kopie), Zielpfad ohne DB + Zustimmung (Kopie liegt vor), Zielpfad ohne DB + Ablehnung (keine Kopie), nicht existierendes Zielverzeichnis wird angelegt.
- E2E-/UI-Tests nach den bestehenden Konventionen der Settings-Seite, konsolidiert in möglichst wenige FlaUI-Testmethoden; die vorhandene Update-E2E-Testinfrastruktur (`UpdateE2ETestConfiguration`, `SOFTWARESCHMIEDE_TEST_DB_PATH`) darf durch die Änderung nicht brechen.

## Implementierungsansatz

- **Erweiterungspunkt `DatabasePathResolver.ResolvePath`:** Die statische, DI-freie Auflösung erhält zusätzliche Eingaben (Modus + konfigurierter Pfad aus der Bootstrap-Konfigurationsdatei). Prioritäten (Annahme, in Planung zu bestätigen): `SOFTWARESCHMIEDE_TEST_DB_PATH` > spezifischer konfigurierter Pfad > automatische Trennung nach Release-Art. Die Release-Klassifikation bleibt bei `UpdatePathChannelResolver.ResolveChannelForTagName` und wird nicht dupliziert.
- **Bootstrap-Konfiguration:** Da `AppSettingService` seine Werte in der SQLite-Datenbank selbst speichert, scheidet er für diese Einstellung als Speicher aus. Die Konfiguration muss als Datei an einem installationsbezogenen, vor der DB-Auflösung bekannten Ort liegen (Kandidaten: neben `version.json` im Basisverzeichnis oder unter `%LocalAppData%\Softwareschmiede`; zu beachten: Update-/Installationszyklen dürfen die Datei nicht ungewollt zurücksetzen — konkrete Wahl in der Planung).
- **Wechselvorgang in der UI:** Beim Speichern/Übernehmen der geänderten Einstellung ermittelt die UI den neu wirksamen Zielpfad. Unterscheidet er sich vom aktuell wirksamen Pfad: (1) Existenzprüfung der Zieldatei, (2) falls nicht vorhanden: Abfragedialog „bisherige Datenbank übernehmen?" mit den Auswahlmöglichkeiten Kopieren/Frisch starten (Abbrechen der Änderung als dritte Option ist in der Planung zu prüfen), (3) ggf. Dateikopie, (4) Neustart der Anwendung: Start einer neuen Instanz der eigenen exe und kontrolliertes `Shutdown` der laufenden Instanz.
- **Abhängigkeiten:** `UpdatePathChannelResolver` (Release-Klassifikation, unverändert), `App.xaml.cs`/`ConfigureServices` (Auflösung + `Directory.CreateDirectory` + `UseSqlite`), `WpfDialogService`/`IDialogService` (Abfragen), `WpfApplicationShutdownService`/`IApplicationShutdownService` (Beenden), `DirectoryStructureBrowserService` (Pfadwahl in der UI), `ILogger`/`LogService` (Nachvollziehbarkeit des wirksamen Pfads).
- **Kein Eingriff** in `SoftwareschmiedeDbContext`, Migrationen oder das Datenmodell selbst — die Datenbankdatei ist und bleibt schema-identisch, es ändert sich nur ihre Lage.

## Konfiguration

- **Ebene:** installationsweit, dateibasiert (Bootstrap-Konfiguration außerhalb der SQLite-Datenbank, siehe Implementierungsansatz) — begründet durch das Henne-Ei-Problem. Benutzerspezifisch vs. installationsbezogen ergibt sich aus der Wahl des Ablageorts und ist in der Planung zu entscheiden.
- **Steuerwerte (Vorschlag):** Modus „automatische Trennung nach Release-Art" (Default, entspricht heutigem Verhalten) vs. „spezifischer Pfad" plus Pfadwert. Anzeige in den Einstellungen (Tab „Allgemein", neue Gruppe „Datenbank"); hilfreich ist die zusätzliche reine Anzeige des aktuell wirksamen Pfads (Vorschlag, keine Anforderung).

## Offene Fragen

1. **Ablageort und Format der Bootstrap-Konfiguration:** neben `version.json` im Anwendungsverzeichnis oder unter `%LocalAppData%\Softwareschmiede`? Zu klären insbesondere vor dem Hintergrund der Update-Installation (wird das Anwendungsverzeichnis beim Update ersetzt und ginge eine dort liegende Konfiguration verloren?).
2. **Abbrechen-Option:** Darf der Anwender den Wechsel im Übernahme-Dialog noch abbrechen (Einstellung bleibt unverändert, kein Neustart), oder ist die Änderung zu diesem Zeitpunkt bereits verbindlich?
3. **Gesperrte Quelldatenbank:** Die laufende Instanz hält die SQLite-Datei selbst offen. Kann die Kopie zuverlässig aus der laufenden Instanz heraus erfolgen (z. B. SQLite-Backup-API statt roher Dateikopie), oder soll die Kopie erst während des Neustarts von der neuen Instanz/vor dem Öffnen vorgenommen werden (z. B. ausstehende Kopieroperation als Teil der Bootstrap-Konfiguration, die beim Start abgearbeitet wird)?
4. **Fehlerfälle beim Wechsel:** Was passiert bei ungültigem/nicht beschreibbarem Zielpfad, nicht erreichbarem Netzpfad oder beim Scheitern der Kopie — Abbruch mit Fehlermeldung und Beibehaltung der alten Konfiguration (Annahme: ja)?
5. **Mehrinstanzfähigkeit:** Die Anwendung ist mehrinstanzfähig (vgl. `issue-350`). Sind Wechsel bzw. Neustart zulässig/verboten, solange andere Instanzen laufen, insbesondere wenn der spezifische Pfad von mehreren Instanzen gleichzeitig genutzt würde (SQLite-Sperrverhalten)?
6. **Anzeige des wirksamen Pfads:** Soll die Einstellungsgruppe den aktuell wirksamen Datenbankpfad (auch im automatischen Modus) rein informativ anzeigen?
7. **Umgang mit der alten Datenbankdatei nach erfolgreicher Kopie:** verbleibt sie kommentarlos am alten Ort (Annahme: ja), oder soll dem Anwender optional das Löschen angeboten werden?
