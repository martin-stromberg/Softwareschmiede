# Testergebnisse — Schritt 9: Koexistenz & Modusauswahl

## Build

- `dotnet build Softwareschmiede.slnx`: 0 Fehler, 0 Warnungen.

## Unit-/Integrationstests (stabile Lane)

- `dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` (mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1`):
  **3210 erfolgreich, 0 fehlgeschlagen, 3 übersprungen** (Insgesamt 3213, Dauer ~4 min).
- Darin enthalten die neuen Tests:
  - `ScmEventStoreCoexistenceTests` (6 Tests): Push/Pull-Dedup über identischen EventKey, „zuerst gewinnt" in beiden Einfügereihenfolgen, Rennfall gleichzeitiger Inserts (SQLite-Constraint 19 wird auf das bestehende Ereignis aufgelöst).
  - `ScmObservationModeServiceTests` (9 Tests): Moduswahl-Persistenz, konservative Entscheidung bei unvollständigem/unbestätigtem/unerreichbarem Setup, Abschaltung nur bei bestätigt vollständiger Einrichtung.

## E2E (OsInterface)

- `General_BaseAndSettings_E2E` (konsolidiert, enthält `Settings_RemoteStatusSection_TogglesAndPersists_E2E` mit der neuen Beobachtungsweg-Abdeckung): **bestanden** (1/1, 1 m 52 s), zweimal hintereinander (einmal ohne, einmal mit Screenshot-Nachweis).
- Nachgewiesen durch den Test: Standardauswahl „Bisheriger Abruf" mit neutralem Erklärtext; Wechsel auf „GitHub-App" zeigt bei fehlender bestätigter Einrichtung den verständlichen Warnhinweis („noch nicht bestätigt … bleibt … aktiv"); geometrische Assertion (Hinweis läuft nicht aus dem Fenster); Persistenz über Speichern + Neuöffnen in beide Richtungen; Rückstellung auf den Ursprungszustand.
- Visueller Nachweis: `artifacts/e2e-shots/scm-observation-mode-github-app-warning.png` — Auswahl „GitHub-App (GitHub meldet neue Ereignisse sofort)" im Abschnitt Remote-Übersicht direkt unter der GitHub-App-Einrichtung; Hinweistext durch Assertionen abgesichert. Sichtprüfung: keine abgeschnittenen Texte, keine Überlappungen, konsistente Darstellung.

## Umgebungsbefund während der Läufe (nicht produktcode-relevant)

- Zwei erste E2E-Versuche scheiterten an einem desktopweit dimmenden, hängengebliebenen `PickerHost`-Dialog „Windows-Sicherheit" (Fremdfenster, schluckte sämtliche Mausklicks) — kein Produkt- oder Testcodefehler; nach dem Schließen des verwaisten Dialogs lief der Test sofort grün.
- Robustheitsverbesserung der Testinfrastruktur: `ProcessWindowEnumeration.MakeTopmost` hebt Test-Hauptfenster in die Topmost-Band (in `WaitOnRealMainwindow` verdrahtet), damit maximierte Fremdfenster auf dem Entwickler-Desktop echte FlaUI-Mausklicks nicht mehr abfangen können; der Zustand endet mit dem Schließen der Testanwendung.

## Formatierung

- `dotnet format Softwareschmiede.slnx --verify-no-changes`: sauber.

## Abnahme gegen die Akzeptanzkriterien (requirement.md)

| Kriterium | Nachweis |
|---|---|
| Einmal-Verarbeitung bei Duplikaten ohne Führungsweg („zuerst gewinnt") | Unit-Tests beider Reihenfolgen + Rennfall-Test; Unique-Index auf EventKey. |
| Persistente Moduswahl | E2E-Persistenznachweis (Speichern/Neuöffnen); int-enum-Persistenz in `AppSettingService`. |
| Abschaltung nur bei bestätigt vollständigem Setup | `ScmObservationModeServiceTests` (alle negativen Fälle konservativ). |
| Kein Ereignisverlust | Konservative zyklische Entscheidung; Fallback bei Serverausfall getestet. |
| Keyword-Auslösung unverändert | Kein Eingriff in Triggerpfad; beide Wege speisen denselben Ereigniskern (volle Regression grün). |
| Dokumentierte Übergangsregel | `docs/help/plugins/github-ereignisse/ablauf-anwender.md`, `ablauf-technisch.md`, `docs/help/einstellungen/remote-uebersicht.md`, README, Release Notes. |

## Dokumentierte Entscheidung: Zeilenenden in der Schlüsselbildung

Beide Wege (Pull-Pfad und Webhook-Pfad) bilden den Body-Hash über SHA256 der identischen UTF-8-Rohbytes desselben GitHub-Textes; GitHub liefert auf beiden Kanälen denselben Rohtext, sodass eine Zeilenenden-Normalisierung nicht erforderlich ist. Konservative Annahme: Weicht ein Transportweg dennoch ab, entsteht kein Datenverlust, sondern höchstens ein zweites, fachlich gleiches Ereignis — die „zuerst gewinnt"-Regel bleibt davon unberührt.
