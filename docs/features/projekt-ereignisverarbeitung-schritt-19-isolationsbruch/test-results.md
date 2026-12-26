# Test-Ergebnisse

Stand: 2026-12-26

## Ergebnis

**Status:** Feature-Nachweis bestanden; Regressionsnachweise beider Lanes ausgeführt und ausgewertet.
Alle schrittbezogenen Tests sind bestanden; die beiden nicht-schrittbezogenen Einzelfehler der
parallelen OS-Interface-Lane sind isoliert bestanden und als Umgebungs-/Parallelitäts-Flakiness
eingeordnet (aktiv genutzte Maschine, Eingabe-/Timing-Interferenz).

## Ausführungsnachweise

| Nachweis | Selbst ausgeführter Befehl | Ergebnis |
|---|---|---|
| Vollständiger Build | `dotnet build Softwareschmiede.slnx` | Exit 0, 0 Warnungen, 0 Fehler |
| Fokussierte Feature-Unit-/Host-Tests | `dotnet test … --filter "FullyQualifiedName~OrchestrationErrorEscalationPolicyTests\|…InspectorTests\|…DevinNativeExecutableResolverTests\|…ProjectOrchestrationHostEscalationTests\|…ProjectDetailOrchestrationEscalationTests"` (Endstand) | **44 erfolgreich, 0 Fehler**, Dauer 7 s |
| Resolver+Host-Eskalation inkl. neuem Reset-Test (Endstand) | `--filter "…ProjectOrchestrationHostEscalationTests\|…DevinNativeExecutableResolverTests"` | **20 erfolgreich, 0 Fehler**, Dauer 9 s |
| Reguläre Lane, Zwischenlauf | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test … --filter "Category!=OsInterface"` | **4023 erfolgreich, 0 Fehler, 3 übersprungen, 4026 gesamt**, 7 min 30 s, Exit 0 |
| Reguläre Lane, Endlauf (finaler Codestand) | derselbe Befehl nach den Verifikationskorrekturen | siehe Abschnitt „Endlauf" unten |
| OS-Interface-Lane | `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test … --filter "Category=OsInterface"` | **117 erfolgreich, 2 fehlgeschlagen, 12 übersprungen, 131 gesamt**, 30 min 27 s — Einordnung unten |
| Fokussierte reale Feature-Abnahme mit Screenshots | `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR=<feature>/screenshots dotnet test … --filter "…ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E"` (Endstand inkl. Heilungs-Sichtnachweis) | **bestanden, 0 Fehler**, Dauer 2 min 58 s |
| Kompagnon-Abnahme (erster konsolidierter Orchestrierungs-E2E) | `--filter "…ProjectDetail_OrchestrationSessionPromptPauseAndAudit_E2E"` | **bestanden, 0 Fehler**, Dauer 30 s |
| Isolierte Nachprüfung OS-Lane-Fehler 1 | `--filter "…E2E_RepositoryInitializationConfigTests.InitializationscriptConfiguration"` | **bestanden**, Dauer 13 s |
| Isolierte Nachprüfung OS-Lane-Fehler 2 | `--filter "…End2EndTest.General_BaseAndSettings_E2E"` | **bestanden**, Dauer 1 min 44 s |
| Formatprüfung | `dotnet format Softwareschmiede.slnx --verify-no-changes --no-restore` | Exit 0, keine Abweichungen |

## Endlauf der regulären Lane (finaler Codestand)

`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"` auf dem finalen Codestand (inklusive aller Verifikationskorrekturen und Test-Härtungen):

**Bestanden — 4024 erfolgreich, 0 Fehler, 3 übersprungen, 4027 gesamt, Dauer 7 min 35 s, Exit 0.**

Verlaufstransparenz der Lane-Läufe auf dem Endstand-Zweig:

| Lauf | Ergebnis | Einordnung |
|---|---|---|
| Zwischenlauf (vor den Verifikationskorrekturen) | 4023 erfolgreich, 0 Fehler, 4026 gesamt | grün |
| Endlauf 1 | 1 Fehler: `DevinControlledCompletion_DrainsInflight…` — `IOException` beim exklusiven Lesen der prozessgeschriebenen `prompts.log` in einer Poll-Abfrage | pre-existenter testseitiger Dateizugriffs-Wettlauf, schrittunabhängig; minimal gehärtet (IOException-tolerante Poll-Abfrage), danach bestanden |
| Endlauf 2 | 1 Fehler: `UserPromptEnqueueTests.DeletePendingAsync_RemovesOnlyPendingPrompts` — der reale Harness-Host übernahm den wartenden Prompt zeitabhängig in die Zustellung, bevor der Test löschte | pre-existenter Host-Race des Tests (EnqueueAsync weckt echt den Host); minimal gehärtet (direkte durable Herstellung der Ausgangszustände ohne Host-Weckruf), danach bestanden |
| Endlauf 3 (final) | **4024 erfolgreich, 0 Fehler** | grün |

Beide Härtungen betreffen ausschließlich Testcode außerhalb des Schritt-Diffs und sind als
separater, dokumentierter Commit abtrennbar (Verifikations-Blocker, keine Produktivänderung).

## Einordnung der OS-Interface-Lane-Befunde

Zwei Fehler in der parallelen Lane, beide nachweislich nicht schrittbedingt:

1. `E2E_RepositoryInitializationConfigTests.InitializationscriptConfiguration` — Timeout in
   `ConfigureLocalDirectoryPlugin` (Element nicht in 20 s gefunden), fehlgeschlagen nach 28 s im
   Startsturm der Lane; **isoliert bestanden** (13 s). Diff-Berührung: keine (Initialisierungsskript-
   Konfiguration liegt vollständig außerhalb des Schritt-Diffs).
2. `End2EndTest.General_BaseAndSettings_E2E` — Timeout in `SettingsView.SetIdePluginEnabled`;
   **isoliert bestanden** (1 min 44 s). Diff-Berührung: keine.

Gegenprobe gemäß Projektregel: Das App-Log des Laufzeitraums enthält **keine** Startup-Exception
(`grep "MainWindow konnte nicht angezeigt"` und `XamlParse`/`MissingManifestResource` — kein Treffer),
die Fenster starteten sauber; die Timeouts sind Element-/Eingabe-Timing der parallel laufenden Lane
auf einer aktiv genutzten Maschine (der Bildschirm zeigte während der Läufe interaktive Sitzungen;
Tastatur-Interferenz war im selben Zeitraum zweimal direkt beobachtbar: verstümmelte Tastatureingabe
bei der Projekterstellung — `Pluginwechselh ` statt `Pluginwechsel ` bzw. Fremdtext im Eingabefeld,
jeweils ohne Wiederholung im folgenden Versuch).

### Build-Delta-Bewertung der OS-Lane

Die OS-Lane lief auf dem Build vor zwei späten Verifikationskorrekturen (schlanker Eskalations-
Detailtext; Abhilfe-Ergänzung der Resolver-Nicht-gefunden-Meldung). Das Verhalten dieser beiden
Deltas wird ausschließlich im eskalierten Fehlerzustand wirksam, den kein anderer OS-Lane-Test
erreicht; der einzige betroffene Test (`ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E`)
wurde auf dem Endstand fokussiert erneut bestanden (inklusive der in derselben Korrektur
verstärkten Heilungs-Sichtprüfung). Die übrigen Änderungen seit der Lane sind test-only
(Reset-Host-Test, E2E-Heilungsnachweis, kontrollierter-Abschluss-Test-Härtung).

## E2E-Abdeckung der Akzeptanzkriterien

| Akzeptanzkriterium | Nachweis | Ergebnis |
|---|---|---|
| AK-1 Verschmutzungserkennung + durable Meldung + Abhilfe | `OrchestrationUserEnvironmentInspectorTests` (Segment-Vergleich, Prozess-/persistierter PATH, nie schreibend); Hoststart-Audit `session-path-pollution-detected`; UI-Warnung über `ProjectDetailOrchestrationEscalationTests` | Bestanden |
| AK-2 Resolver sperrt nicht mehr durch session-interne Kopien; Mehrdeutigkeit bleibt fail-closed; explizite Konfiguration strikt | 7 Resolver-Tests inkl. Hauptrichtung, Gegenrichtung, Bare-Name, Look-alike, Abhilfetexte | Bestanden |
| AK-3 Eskalation deterministischer Dauerfehler + Selbstheilung | Policy-Tests (Schwelle/Kappen), Host-Tests (Eskalation, Transkript-Disziplin, Reset), **reale Abnahme**: eskalierende Rahmung im Fehlerbereich sichtbar (Polling + geometrische Assertion), danach Selbstheilung auf DB- **und** UI-Ebene | Bestanden |
| AK-4 externe Verifikation | anwenderseitig — `pending-verification.md` | Offen (registriert) |
| AK-5 zentrale Sichtbarkeit de/en | ViewModel-Tests + resx-Konsistenz + Screenshot `orch-escalation-visible.png` | Bestanden |

## Reale End-to-End-Abnahme und Sichtprüfung der Abnahme-Screenshots

Die Abnahme lief gegen real gestartete `Softwareschmiede.App.exe`-Instanzen mit testmode-gesteuertem
Aufzeichnungs-Backend; die Eskalation wurde über mehrfach armierte identische
`communication-error`-Faults erzeugt (Fault-Multiplizität des Aufzeichnungs-Backends).
Alle **18** erzeugten Screenshots wurden einzeln mit dem Bildlesewerkzeug geöffnet und visuell geprüft;
sie liegen unter `screenshots/`:

- `orch-escalation-visible.png` — **Kernnachweis AK-3/AK-5:** Status „Fehlerhaft", Aktivitätszeile
  „Deterministischer Dauerfehler — eskalierter Neustart-Takt, Ursachenbehebung erforderlich", rote
  Rahmung „Dauerhafte Verarbeitungsunterbrechung … inzwischen 3 Mal in Folge … Technische Details
  und Abhilfe: …". Text bricht sauber in der Containerbreite um, nichts beschnitten.
- `orch-escalation-healed.png` — **Selbstheilungsnachweis:** Status „Aktiv", „Wartet auf Ereignisse",
  keine Fehleranzeige mehr; Transkript im Projektchat zeigt die Eskalationshistorie ohne Flut.
  Vollständiges, unbeschnittenes Layout.
- `orch-switch-fault-visible.png` — **Kontrastnachweis:** dieselbe Fehlerfläche zeigt im transienten
  Fall weiterhin die transitorische Sessionfehler-Rahmung („Die Session wird automatisch kontrolliert
  neu aufgebaut …") — die Eskalationsrahmung erscheint ausschließlich im Dauerfehler.
- `orch-01-hidden-classic.png` bis `orch-08-smart-toggle-disabled.png`, `orch-02-before-project-chat.png`,
  `orch-02-session-history.png`, `orch-02b-smart-toggle-active.png`, `orch-03-intermediate-prompt.png`,
  `orch-04-project-prompt.png` (64-KiB-Ablehnung), `orch-05*`-Serie (Pause/Warteschlange),
  `orch-06-resumed-batch.png`, `orch-07a/b`-Audit-Dialog inkl. Filter, `orch-switch-devin-active.png`,
  `orch-switch-recovered.png` — sämtlich vollständige Layouts ohne Beschnitt, ohne Überlauf, lesbare
  Texte im dunklen Theme; geometrische Assertionen sind zusätzlich CI-seitig im Test verankert.

### Iterationsbefund der Abnahme (transparent)

Eine erste Fassung des Heilungs-Screenshots zeigte den Fehlerzustand noch (Momentaufnahme vor der
UI-Aktualisierung) und einen beschnittenen Ausschnitt. Der Test wurde daraufhin verstärkt
(UI-Verschwinden der Rahmung wird aktiv abgewartet, Ansicht vor der Aufnahme an den Bereichsanfang
gescrollt) und die Abnahme auf dem Endstand erneuert — die obigen Befunde beziehen sich auf die
finale Fassung.

## Umgebungsbefund während der Verifikation

Die Verifikationsmaschine war während der Läufe interaktiv in Benutzung (mehrere sichtbare
Fenster, aktive Tastatureingaben). Drei E2E-Versuche scheiterten an verstümmelter Tastatureingabe
in der Projekterstellung (Fremdtext bzw. Buchstabendubletten); Wiederholungsläufe ohne Interferenz
bestanden jeweils. Die Maschine war zudem zum Prüfzeitpunkt bereits **unverschmutzt**
(HKCU-Benutzer-PATH ohne `orchestration-sessions`-Einträge, selbst ausgelesen) — die
produktive Beleganzeige der Verschmutzungswarnung ist daher nicht bebildert (siehe review-usability.md).

## Release-Notes-Bewertung

Schritt 19 ändert anwendersichtbares Verhalten (neue Warnung, neue Eskalationsmeldung, geänderte
Backoff-Kappen im Dauerfehlerfall) — die Einträge in `docs/RELEASE_NOTES.md` (de/en) und
`changes.log` sind vorhanden und formulieren produktseitig korrekt ohne Schluss-Overclaiming
(„produktseitig abgesichert"; das Issue bleibt wegen AK-4 offen).
