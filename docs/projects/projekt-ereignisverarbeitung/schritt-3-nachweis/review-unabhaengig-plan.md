# Unabhängiger Plan-Review — Schritt 3: Zuverlässiger Abruf und ehrliche Aktivierung

**Prüfer:** unabhängiger Review-Prüfer (nicht an der Implementierung beteiligt)
**Datum:** 2026-12-23
**Branch:** `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf` (ausgecheckt, HEAD `74de803a`)
**Prüfgegenstand:** Projektplan Schritt 3, AK1–AK5 (AK6 extern, nicht Teil dieser Prüfung); implementierter Plan `docs/features/projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf/plan.md`; Anwenderentscheidungen `schritt-3-entscheidungen.md` (Zwei-Token-Modell, manuelle Provisionierung, automatische Diagnose genügt).
**Methode:** Reine Codeanalyse am realen Stand — keine Selbstauskünfte, keine Builds/Tests.

---

## AK1 — Probe-Abruf im Aktivierungs-Gate: **ERFÜLLT**

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/SmartOrchestrationPullProbe.cs` — Probe mit `maxCount=1`, deklarierter Art `SmartOrchestration` (Z. 94), vier Ausgänge als typisiertes Result.
- `src/Softwareschmiede/Application/Services/ScmProcessingModeService.cs:94-214` — Gate-Integration: Probe läuft nur, wenn die billigen Vorprüfungen nicht bereits verweigern (Z. 179), vor der teuren Pluginprobe; nicht auswertbare Probe-Ausnahmen werden fail-closed als `TransientFailure` behandelt (Z. 187-193), niemals als Erfolg.

**Seitenefektfreiheit — codeverifiziert echt:**
- Serverseitig ist `GET /pending` eine reine Lesabfrage: `server/Softwareschmiede.StatusServer/Endpoints/ScmWorkOrderEndpoints.cs:40-48` → `ScmWorkOrderStore.ListAvailableCoreAsync` (Z. 324-357) mit `AsNoTracking()`, ohne jede Mutation — kein Claim, keine Lease, keine Watermark-Veränderung.
- Auch die Tokenvalidierung ist schreibfrei: `server/Softwareschmiede.StatusServer/Security/RelayTokenValidator.cs:34-52` — reines `FirstOrDefaultAsync`, kein Last-Used-Update o. ä.

**Ehrliche Verweigerung in allen drei Fällen — unterscheidbar:**
- `NotConfigured` (Z. 199-203): eigener Grund inkl. fehlender Smart-Token-Hinterlegung und Einrichtungspfad.
- `PermanentFailure` (Z. 204-208): konkrete serverseitige Ursache + Handlungsanleitung (Consumer-Art umstellen/neuen Token hinterlegen).
- `TransientFailure` (Z. 209-212): von beiden klar unterscheidbarer Grund („derzeit nicht nachweisbar — später erneut versuchen").
- Es gibt keinen Erfolgspfad ohne nachgewiesene Abholfähigkeit; ein Warn-und-trotzdem-Pfad existiert im Gate-Ergebnistyp nicht (bewusster, dokumentierter Scope-Ausschluss — AK1 verlangt „fehlschlagen **oder** warnen", ersteres ist erfüllt).

## AK2 — Zentrale Klassifizierung permanent/transient: **ERFÜLLT** (mit zwei Residualbefunden, siehe R1/R2)

**Fundstellen:**
- `src/Softwareschmiede/Application/Services/ScmWorkOrderPullErrorClassification.cs` — zentrale Klassifizierung: 400/401/403 permanent, alles andere transient; fail-safe-Richtung (im Zweifel transient, keine Eskalation auf Vermutung).
- `ScmSmartWorkOrderPullService.cs` — alle Catch-Filter des smarten Dienstes (Z. 164, 241, 272, 315) nutzen ausschließlich die zentrale Klassifizierung; der alte pauschale `IsTransientCommunicationError` existiert nur noch im **klassischen** Dienst (`ScmWorkOrderPullService.cs:269`) — dokumentierter, ausdrücklich bestätigter Scope-Ausschluss.
- Stehende Meldung mit Ursache + Handlungsanleitung: `ReportPermanentRejection` (Z. 340-375) mit drei differenzierten Anleitungen (consumerKind-Konflikt / Token widerrufen / generisch); Deduplikation ohne Flattern in `SmartOrchestrationRuntimeStatus.ReportError` (gleiche Meldung behält ersten Sichtbarkeitszeitpunkt, kein Event-Flattern). Geheimnisfreiheit: `OrchestrationSecretRedactor.Redact` in `ReportError`.
- Transient/permanent im Laufzeitstatus ehrlich unterscheidbar: „nicht erreichbar … wird automatisch im Minutentakt wiederholt" (Z. 173-175) vs. „lehnt dauerhaft ab — dies ist keine vorübergehende Störung" (Z. 370-374).

**Residualbefund R1 (klein):** Ein nicht parsebarer Erfolg-Response (z. B. verstümmeltes JSON bei HTTP 200 — `JsonException` aus `ReadFromJsonAsync` in `ScmWorkOrderPullClient.SendAsync`) ist **kein** `IsPullCommunicationError` und entkommt der Klassifizierung vollständig: Er wird nur vom `PeriodicBackgroundService` ins Log geschrieben, erzeugt **keinen** Laufzeitstatus und wird im Minutentakt ohne Eskalation und ohne Anwendersichtbarkeit wiederholt. Praktisch unwahrscheinlich (der Server ist vertragskontrolliert; leere/ungültige Antworten werden als `ScmWorkOrderPullApiException` mit 2xx → transient korrekt behandelt), aber streng genommen ein unklassifizierter Pull-Fehlerpfad. Die AK2-Kernforderung (Server-Ablehnungen und Erreichbarkeit) ist davon nicht betroffen.

## AK3 — Eskalation exponentiell bis 60 min gekappt, Heilung ohne Neustart: **ERFÜLLT** (mit zwei Kleinstbefunden, R2/R3)

**Fundstellen:**
- `ScmSmartWorkOrderPullService.cs:37` — `MaximumEscalatedSuspension = 60 min`; `ComputeSuspension` (Z. 61-67): 2^n min ab Level 1 → Staffel 2, 4, 8, 16, 32, 60, 60 … exakt wie geplant und entschieden.
- Sperre ohne Netzaufruf: Z. 84-91 — `RunOnceAsync` kehrt während der Sperre ohne Server-Aufruf zurück; der 60-s-Takt selbst läuft weiter (natürlicher `PeriodicBackgroundService`-Mechanismus).
- Eskalationsstart in `ReportPermanentRejection` (Z. 344-348); die Meldung nennt den aktuellen eskalierten Rhythmus und die Stunden-Kappung (Z. 369-374).
- Heilung ohne Neustart: Z. 194-199 — erfolgreicher protokollkompatibler Abruf setzt `_permanentFailureLevel`/`_suspendedUntilUtc` vollständig zurück, `runtimeStatus.Clear()` heilt den sichtbaren Zustand. Transiente Fehler zählen nicht hoch und setzen nicht zurück (plangemäß). Neustart beginnt von vorn — bewusst dokumentierte Entscheidung (sofortige Re-Diagnose nach möglicher Konfigurationskorrektur), im Plan ausdrücklich begründet.
- Testnachweis mit `FakeTimeProvider` und HTTP-Aufrufzählung vorhanden: `ScmSmartWorkOrderPullServiceTests.cs:596` (`EscalatesInsteadOfMinutelyRetry`), Z. 686 (`AfterCorrection_HealsAndResetsEscalation`).

**Residualbefund R2 (klein):** Der **Protokollversion-Mismatch zur Laufzeit** (Z. 180-188) ist faktisch ein permanenter Zustand (heilt nie durch Wiederholung), wird aber **nicht** eskaliert — die Server-Aufrufe laufen im Minutentakt weiter. Die Meldung selbst ist ehrlich und stehend (Deduplikation), und in der Aktivierungsprobe wird derselbe Befund korrekt als permanent klassifiziert — die Laufzeitbehandlung ist damit intern inkonsistent. Streng genommen ist das ein Minuten-Hammering bei permanentem Befund; die AK3-Formulierung („permanente **Ablehnungen**") erfasst den Vertragsfall aber nur am Rand, daher Kleinstbefund statt Verletzung.

**Residualbefund R3 (sehr klein):** Treten permanente Ablehnungen bei mehreren Aufträgen desselben Batches auf (Release-/Complete-Pfade), inkrementiert jede einzelne den Eskalationslevel — die Staffel kann pro Zyklus schneller als einmal steigen. Begrenzt praktisch relevant (bei permanenter Ablehnung scheitert typischerweise bereits `GetPending`, bevor Aufträge verarbeitet werden).

## AK4 — Zwei-Token-Modell: **ERFÜLLT**

**Zentrale Auflösung ohne heimliche Fallbacks — codeverifiziert:**
- `RelayTokenCredentialResolution.cs` ist die einzige Zuordnungsstelle. Repoweiter Abgleich **aller** produktiven Credential-Zugriffe (grep über `RemoteStatusRelayTokenCredentialTarget` / `RemoteStatusSmartOrchestrationTokenCredentialTarget` / `ResolveMainToken` / `ResolveSmartOrchestrationToken` in `src/` ohne Tests):
  - Push (`RemoteStatusRelayService.cs:178`) → `ResolveMainToken` ✓
  - Klassischer Pull (`ScmWorkOrderPullService.cs:80`) → `ResolveMainToken` ✓
  - Admin-API (`GitHubAppAdminService.cs:145`) → `ResolveMainToken` ✓
  - Probe (`SmartOrchestrationPullProbe.cs:74`) → `ResolveSmartOrchestrationToken` ✓
  - Smarter Laufzeit-Pull inkl. Claim/Release/Complete (`ScmSmartWorkOrderPullService.cs:125`, Token im `ConnectionContext` für alle vier Endpunkte wiederverwendet) → `ResolveSmartOrchestrationToken` ✓
  - `SettingsViewModel` (Z. 1442-1444, 1989-2018) greift direkt zu — ausschließlich für **Persistenz** (Hinterlegen/Ersetzen/Entfernen/„bereits hinterlegt"-Indikator), nicht für den Verbrauch. Kein Verstoß.
- **Kein stiller Fallback in keine Richtung:** Bei fehlendem Smart-Token erfolgt niemals ein Netzaufruf mit dem Haupttoken — Probe meldet `NotConfigured` vor jeglichem HTTP (`SmartOrchestrationPullProbe.cs:80-84`), der Laufzeitdienst meldet die fehlende Hinterlegung als eigenen, von der Netzkonfiguration unterscheidbaren Zustand mit Handlungsanleitung und bricht vor dem Netzaufruf ab (`ScmSmartWorkOrderPullService.cs:131-135`). Umgekehrt wird das Smart-Token nirgends im Push-/Classic-/Admin-Pfad gelesen.

**Einstellungs-UI vollständig:** `SettingsView.xaml:1004-1023` — eigenes PasswordBox-Feld „Token für die smarte Orchestrierung" mit „bereits hinterlegt"-Indikator, Nie-wieder-anzeigen-Muster, leer = entfernen / Neueingabe = ersetzen (`SettingsViewModel.cs:2007-2028`), exakt das Haupttoken-Persistenzmuster; erklärender Hilfetext benennt den Provisionierungspfad und die verlustfreie Wechselbarkeit. E2E-abgedeckt im konsolidierten bestehenden Test (`E2E_RemoteStatusSettings.cs`, u. a. CredentialStore-Persistenz des Smart-Tokens) — konform zur FlaUI-Konsolidierungsregel.

**Bestandsinstallationen:** Keine destruktive oder kopierende Migration — das Haupttoken wird **niemals** automatisch in den Smart-Slot übernommen (verifiziert: es existiert kein Migrations-/Kopiercode). Bestandsinstallationen behalten ihr Haupttoken unverändert für Push/klassischen Pull; aktiviert jemand den smarten Modus ohne Smart-Token, greift sofort die ehrliche Diagnose (Gate-Verweigerung bzw. Laufzeitmeldung mit Handlungsanleitung). Das entspricht exakt der Anwenderentscheidung 4 („automatische Diagnose genügt"). **Vermischungsrisiken geprüft und ausgeschlossen:** Admin-API-Aufrufe nutzen durchgehend das Haupttoken; es gibt keinerlei Client-Code, der die serverseitige `consumer-kind`-Umstell-API automatisch aufruft (manuelle Provisionierung gemäß Entscheidung); Token-Rotation findet clientseitig nicht statt.

## AK5 — Koexistenz-Nachweis: **ERFÜLLT** (substanziell)

**Fundstellen:**
- **Serverseitig echt:** `server/Softwareschmiede.StatusServer.Tests/Relay/SmartTokenCoexistenceTests.cs` — der Test baut eine **echte SignalR-Hub-Verbindung** auf (`HubConnection` mit LongPolling über den `TestServer`-Handler, Z. 35-47), durchläuft Registrierung (`RegisterInstance` → `Accepted`) **und** `PushSnapshot` mit dem Smart-registrierten Token und ruft anschließend mit demselben Token `GET /pending` mit deklarierter Art `SmartOrchestration` erfolgreich ab (Z. 53-91) — beides in einem Test, also nachweislich gleichzeitig nutzbar. Ergänzt durch den Negativbeleg `SmartToken_ClassicPullRemainsFailClosed` (Z. 97-109): die Pull-Trennung bleibt fail-closed, betroffen ist nur der Pull, nie der Push. Das ist genau die ursprüngliche #586-Falle, serverseitig geschlossen.
- **Clientseitig:** `SmartTokenCoexistenceClientTests.cs` — Vertragstests des Zwei-Token-Modells mit HTTP-Harness: Smart-Token als Bearer im Probe-/Pull-Pfad trotz abweichendem Haupttoken (Z. 61-85), unabhängige Auflösung ohne Fallback in beide Richtungen inkl. Entfernen (Z. 91-112), Reflexionsbeleg der Consumer-Art-Agnostik der Push-Client-Abstraktion (Z. 119-128). Die Umstellung der ursprünglichen Ein-Token-Tests auf das Zwei-Token-Modell ist in `schritt-3-entscheidungen.md` ehrlich dokumentiert.
- Hinweis zur Einordnung: Der clientseitige Teil ist Harness-/Vertragsebene (kein echter Netzverkehr) — angemessen, weil die Koexistenzfrage eine Server-Semantik ist und der serverseitige Test die reale SignalR-/HTTP-Pipeline tatsächlich durchläuft. Der endgültige reale Nachweis gegen den produktiven Server ist bewusst AK6 (extern, in `pending-verification.md` Zeile 3 korrekt registriert inkl. Zwei-Token-Voraussetzung).

---

## Gesamtstatus: **SCHRITT 3 (AK1–AK5) VOLLSTÄNDIG UMGESETZT — drei kleine Residualbefunde, keiner davon ein Verstoß gegen die Akzeptanzkriterien**

| AK | Status | Anmerkung |
|----|--------|-----------|
| AK1 | **erfüllt** | Probe echt seitenefektfrei (serverseitig reine `AsNoTracking`-Lektüre, schreibfreie Tokenvalidierung); Gate verweigert ehrlich und unterscheidbar in allen drei Fällen; fail-closed auch bei nicht auswertbarer Probe |
| AK2 | **erfüllt** | Alle smarten Pull-Kommunikationsfehler zentral klassifiziert; stehende Meldung mit konkreter Ursache + Handlungsanleitung; Residualbefund R1: nicht parsebarer Erfolg-Response entkommt der Klassifizierung (nur Log, Minutentakt, unsichtbar) — klein, vertragsferner Fall |
| AK3 | **erfüllt** | Staffel 2→4→8→16→32→60 min gekappt codeverifiziert; Heilung ohne Neustart codeverifiziert; Kleinstbefunde R2 (Protokollversion-Mismatch zur Laufzeit nicht eskaliert — inkonsistent zur Probe-Behandlung) und R3 (Mehrfach-Inkrement innerhalb eines Batches) |
| AK4 | **erfüllt** | Zentrale Auflösung einzige Zuordnungsstelle; repoweiter grep belegt korrekte Verbraucherzuordnung ohne Ausnahme; kein Fallback in keine Richtung; UI vollständig; Bestandsinstallationen sicher nicht-migrierend mit ehrlicher Diagnose — exakt die Anwenderentscheidungen |
| AK5 | **erfüllt** | Serverseitig echte SignalR-Verbindung inkl. Register/Push + Pull mit demselben Token in einem Test, dazu Negativbeleg; clientseitig substanzielle Vertragstests |
| AK6 | außerhalb der Prüfung | korrekt in `pending-verification.md` registriert |

### Residualbefunde zur Kenntnis des Projektleiters (keine Blocker, keine AK-Verletzungen)

- **R1:** Nicht parsebare HTTP-Erfolgsantworten (JsonException) sind im smarten Pull weder klassifiziert noch im Laufzeitstatus sichtbar — stiller Minutentakt-Fehler nur im Log. Optional heilbar durch Erweiterung von `IsPullCommunicationError` bzw. Catch im Client.
- **R2:** Protokollversion-Mismatch zur Laufzeit erzeugt permanente Minuten-Netzaufrufe ohne Eskalation (die Meldung selbst ist stehend und ehrlich). Inkonsistent dazu, dass die Probe denselben Befund als permanent klassifiziert. Optional: Eskalationspfad auch für diesen Dauerbefund nutzen.
- **R3:** Eskalationslevel kann bei batch-internen Mehrfachfehlern mehrfach pro Zyklus steigen — praktisch kaum relevant.

### Positive Feststellungen zur skeptischen Prüffrage (Token-Vermischung/Migration)

- Kein Pfad gefunden, in dem Smart- und Haupttoken vermischt werden: Admin-API durchgehend Haupttoken; keine automatische Nutzung der serverseitigen Consumer-Art-Umstell-API; keine Token-Rotation clientseitig; keine Kopie des Haupttokens in den Smart-Slot bei bestehenden Installationen.
- Bestandsinstallationen migrieren sicher, weil sie gar nicht migrieren: kein destruktiver oder kopierender Migrationscode existiert; die ehrliche Diagnose (Gate-Verweigerung/Laufzeitmeldung mit Handlungsanleitung) fängt jede unvollständige Konstellation ab — exakt die getroffene Anwenderentscheidung 4.
