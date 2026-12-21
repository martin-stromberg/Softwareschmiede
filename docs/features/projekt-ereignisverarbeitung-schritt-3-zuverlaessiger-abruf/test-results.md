# Testergebnisse — Schritt 3: Zuverlässiger Abruf und ehrliche Aktivierung

Ausgeführt am: 2026-12-22
Branch: `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`

## Ergebnis

**Status: Bestanden** (soweit in dieser Sandbox durchführbar). Voller Build fehlerfrei (0 Warnungen, 0 Fehler), stabile Testlane vollständig grün, Server-Testlane vollständig grün, Format-Verify sauber. Die externe Verifikation AK6 (produktive Testinstallation) ist in dieser Sandbox nicht durchführbar und in `docs/projects/projekt-ereignisverarbeitung/pending-verification.md` registriert.

## Build

```text
dotnet build Softwareschmiede.slnx
```

Ergebnis: **erfolgreich**, 0 Warnungen, 0 Fehler.

## Stabile Testlane (Client)

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis: **bestanden** — 3850 erfolgreich, 0 fehlgeschlagen, 3 übersprungen (plattformbedingte Skips: Linux/macOS-Shutdown-Auflösung, Nicht-Windows-Verzeichnisöffnung), 3853 gesamt, Dauer 8 min 28 s (aktualisierte Zahlen der Korrekturiteration vom 2026-12-21; vor der Korrektur: 3831/3834 in 6 min 46 s). Die Übersprungenen sind vorab bekannte, plattformbedingte Skips ohne Bezug zu diesem Schritt. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ist der für diese Sandbox vorgeschriebene Schalter (ConPTY-Isolation funktioniert hier nachweislich nicht — Umgebungsbeschränkung, kein Codebefund).

## Server-Testlane

```text
dotnet test server/Softwareschmiede.StatusServer.Tests/Softwareschmiede.StatusServer.Tests.csproj
```

Ergebnis: **bestanden** — 609 erfolgreich, 0 fehlgeschlagen, 4 übersprungen, 613 gesamt, Dauer 21 s. Die Übersprungenen sind die bewusst umgebungsabhängigen `GitHubDiscoveryLiveProtocolTests` (Live-GitHub-Zugang), ohne Bezug zu diesem Schritt.

## Format

```text
dotnet format Softwareschmiede.slnx --verify-no-changes
```

Ergebnis: **sauber** (Exit-Code 0, keine Abweichungen).

## Abdeckung der Akzeptanzszenarien

| Szenario | Nachweis | Ergebnis |
|----------|----------|----------|
| **AS1** Happy Path Aktivierung — erfolgreiche Probe fügt keinen Verweigerungsgrund hinzu | `ScmProcessingModeServicePullProbeGateTests.ValidateSmartActivation_SuccessfulPullProbe_AddsNoReason` + `SmartOrchestrationPullProbeTests.ProbeAsync_Success_DeclaresSmartConsumerKind` (belegt zugleich die Smart-Deklaration im Probe-Aufruf) | bestanden |
| **AS2** #586-Originalbefund bei Aktivierung — 400/consumerKind → Verweigerung mit konkreter Ursache + Handlungsanleitung | `ValidateSmartActivation_PermanentPullProbeFailure_DeniesWithCauseAndGuidance` + `ProbeAsync_ConsumerKindConflict_IsPermanentWithServerDetail` + `ProbeAsync_Unauthorized_IsPermanent` | bestanden |
| **AS3** Server nicht erreichbar bei Aktivierung — transiente Verweigerung mit unterscheidbarem Grund | `ValidateSmartActivation_TransientPullProbeFailure_DeniesWithDistinctReason` + `ProbeAsync_ServerErrorAndNetworkFailure_AreTransient` | bestanden |
| **AS4** Laufzeit permanente Ablehnung — Ursache + Handlungsanleitung, eskalierte statt minütlicher Wiederholung | `ScmSmartWorkOrderPullServiceTests.RunOnceAsync_PermanentConsumerKindRejection_ReportsCauseAndGuidance` + `RunOnceAsync_PermanentRejection_EscalatesInsteadOfMinutelyRetry` (FakeTimeProvider, HTTP-Aufrufzählung im Harness als „nicht im Minutentakt"-Nachweis; Staffel 2→4→8→…→60 min) | bestanden |
| **AS5** Laufzeit transiente Störung — „nicht erreichbar", Minutentakt bleibt, Heilung bei Erfolg | `RunOnceAsync_TransientFailure_ReportsUnreachableAndRetriesMinutely` | bestanden |
| **AS6** Heilung nach Korrektur — Eskalation vollständig zurückgesetzt, regulärer Takt läuft wieder | `RunOnceAsync_AfterCorrection_HealsAndResetsEscalation` | bestanden |
| **AS7** Koexistenz — dasselbe Smart-registrierte Token bedient Push und Smart-Pull gleichzeitig | Serverseitig: `SmartTokenCoexistenceTests.SmartToken_ServesSnapshotPushAndSmartPull_Simultaneously` (echte SignalR-Hub-Verbindung + Pull mit demselben Token) und `SmartToken_ClassicPullRemainsFailClosed` (Negativbeleg der verbleibenden Pull-Trennung); clientseitig: `SmartTokenCoexistenceClientTests.SharedRelayToken_SmartPullProbe_TransmitsSameTokenWithSmartDeclaration` + `RelayClientInterface_IsConsumerKindAgnostic` | bestanden |

Ergänzende Nachweise:

- `ProbeAsync_WithoutConfiguration_IsNotConfiguredWithoutHttpCall` — NotConfigured-Ausgang ohne Netzaufruf.
- `ProbeAsync_ProtocolVersionMismatch_IsPermanentWithDistinctDetail` — Protokollversion-Mismatch als permanenter Befund mit eigener Ursache.
- `ValidateSmartActivation_NotConfiguredPullProbe_DeniesWithConfigurationReason` — Gate-Verweigerung bei unvollständiger Verbindungskonfiguration.
- `ValidateSmartActivation_PullProbeSkipped_WhenCheapChecksAlreadyDeny` — die Probe läuft nur, wenn die billigen Vorprüfungen nicht bereits verweigern (Reihenfolge-Garantie).
- Die 24 fokussierten Tests der neuen/geänderten Einheiten (`SmartOrchestrationPullProbeTests`, `ScmProcessingModeServicePullProbeGateTests`, `SmartWorkOrderPullServiceTests`) sowie die 2 Koexistenztests jeder Seite wurden zusätzlich isoliert ausgeführt: jeweils vollständig bestanden.

## E2E/UI

Keine neue Oberfläche: Die neuen Verweigerungsgründe erscheinen im bestehenden, bereits abgedeckten Gate-Gründe-Anzeigepfad der Einstellungen; die neuen Laufzeit-Statustexte erscheinen im bestehenden, bereits abgedeckten Statuselement. Ein neuer Benutzerfluss entsteht nicht, daher sind keine neuen FlaUI-E2E-Szenarien erforderlich; die OS-Interface-Lane ist nicht Teil der stabilen Lane und wurde in dieser Sandbox nicht ausgeführt (Sandbox-Beschränkung, unverändert zum Ausgangszustand).

## Nicht durchführbar — externe Verifikation (AK6)

Die reale End-to-End-Abnahme gegen den produktiven Server (Aktivierung + Pull in der produktiven Testinstallation, AK6) ist in dieser Sandbox **nicht durchführbar**: Sie erfordert das produktive Server-Deployment (selbst noch offene externe Verifikation aus Schritt 2), die Testinstallation des Nutzers und mindestens ein als „Smarte Orchestrierung" registriertes Token. Registriert in `docs/projects/projekt-ereignisverarbeitung/pending-verification.md` (Schritt-3-Zeile, inkl. Abhängigkeit von der eskalierten AK4-Anwenderentscheidung, siehe `docs/projects/projekt-ereignisverarbeitung/schritt-3-entscheidungen.md`).

## Umgebungshinweise

- Kein `Softwareschmiede.App.exe`-Prozess wurde beendet oder angefasst (Self-Hosting-Regel vollständig eingehalten).
- Die temporäre Datei `escalation-tests-snippet.txt` (Arbeitsartefakt der Testcode-Generierung) wurde aus dem Repo-Stamm entfernt; sie war nie committet.

---

# Nachtrag AP7 — Zwei-Token-Modell (Anwenderentscheidung 2026-12-22)

Ausgeführt am: 2026-12-22, gleicher Branch.

## Build

`dotnet build Softwareschmiede.slnx` — **erfolgreich, 0 Warnungen, 0 Fehler**.

## Stabile Testlane (Client)

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"
```

Ergebnis: **bestanden** — 3838 erfolgreich, 0 fehlgeschlagen, 3 übersprungen (dieselben plattformbedingten Skips wie im Hauptlauf), 3841 gesamt, Dauer 6 min 47 s. Zuwachs gegenüber dem Hauptlauf (3834): die 7 neuen AP7-Tests.

## Format

`dotnet format Softwareschmiede.slnx --verify-no-changes` — **sauber** (Exit-Code 0).

## Abdeckung der neuen Akzeptanzszenarien (AP7)

| Szenario | Nachweis | Ergebnis |
|----------|----------|----------|
| **AS8** Auflösungstrennung — Probe/Pull übertragen das Smart-Token trotz abweichendem Haupttoken; kein Fallback in keine Richtung | `SmartTokenCoexistenceClientTests.SmartPullProbe_WithBothTokensStored_TransmitsSmartTokenWithSmartDeclaration` + `CredentialResolution_ResolvesBothTokensIndependentlyWithoutFallback` + `SmartOrchestrationPullProbeTests.ProbeAsync_BothTokensStored_UsesSmartTokenNotMainToken` + `SmartWorkOrderPullServiceTests.RunOnceAsync_ShouldTransmitSmartToken_WhenBothTokensStored` | bestanden |
| **AS9** Aktivierung ohne Smart-Token — ehrliche Verweigerung mit Provisionierungspfad, kein Netzaufruf | `SmartOrchestrationPullProbeTests.ProbeAsync_MainTokenWithoutSmartToken_IsNotConfiguredWithProvisioningGuidance` + `ScmProcessingModeServicePullProbeGateTests.ValidateSmartActivation_NotConfiguredPullProbe_DeniesWithConfigurationReason` (aktualisiert auf das Zwei-Token-Gate) | bestanden |
| **AS10** Laufzeit ohne Smart-Token — eigene ehrliche Diagnose, kein Haupttoken-Netzaufruf | `SmartWorkOrderPullServiceTests.RunOnceAsync_ShouldReportMissingSmartToken_WhenOnlyMainTokenStored` | bestanden |
| **AS11** UI-Persistenz — Smart-Token hinterlegen/entfernen unabhängig vom Haupttoken in beiden Richtungen; „bereits hinterlegt"-Indikator | Unit: `SettingsViewModelTests_RemoteStatus.SaveAsync_PersistsRemoteStatusSettingsAndToken` (erweitert), `SaveAsync_EmptySmartToken_DeletesOnlySmartCredential`, `SaveAsync_EmptyMainToken_KeepsSmartCredential`, `LoadAsync_WithSavedValues_PopulatesAllFields` (erweitert); E2E konsolidiert in `Settings_RemoteStatusSection_TogglesAndPersists_E2E` innerhalb `General_BaseAndSettings_E2E` (kein eigener Testprozess) | Unit bestanden; E2E siehe unten |

## E2E/OsInterface (geänderte UI)

```text
SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~General_BaseAndSettings_E2E"
```

Siehe Abschnitt „E2E-Verlauf" unten.

## E2E-Verlauf

- Erster Lauf **fehlgeschlagen** an der neuen Smart-Token-Indikator-Assertion — echte Testlogik-Ursache, keine Umgebungsflakiness: Die Navigation von den Einstellungen zu den Einstellungen löst kein Neuladen aus, sodass das ViewModel das extern hinterlegte Credential nie las. Korrektur: Umweg über das Dashboard (erzwingt das Neuladen), zugleich wurden vorhandene echte Smart-Tokens der Entwicklungsinstallation um den Test herum preserve/restore-abgesichert.
- Zweiter Lauf **bestanden** — 1 erfolgreich, 0 fehlgeschlagen, Dauer 1 min 47 s. Der Lauf deckt die konsolidierten AP7-Aspekte mit ab: Smart-Token-PasswordBox gesperrt/bedienbar je nach Schalterzustand, „bereits hinterlegt"-Indikator nach echtem Neuladen, Persistenz des bestehenden Remote-Übersichts-Bereichs unverändert.

Hinweis: Der produktive End-to-End-Nachweis gegen einen realen Status-Server (AK6) bleibt extern und ist in `pending-verification.md` registriert — mit der Aktualisierung, dass die AK4-Token-Entscheidung am 2026-12-22 gefallen ist (Zwei-Token-Modell).

## Korrekturiteration (2026-12-21, nach konsolidierter Vierfach-Review)

Die vier unabhängigen Reviews (Code, Plan, Usability, Testverifikation) unter `docs/projects/projekt-ereignisverarbeitung/schritt-3-nachweis/` ergaben konsolidiert 4 schwere Befunde (W1-W4), 8 kleinere (M1-M8) und 6 Usability-Befunde (B1-B6) plus fehlenden Screenshot-Nachweis. Die Korrekturen dieser Iteration:

- **W1/W2 Eskalationssemantik:** Die Eskalation beschreibt jetzt die permanente Ablehnung des Smart-Pull-Pfads als Ganzes (Pending-Endpunkt, auftragsbezogene Endpunkte, Protokollversion-Mismatch). Pro Zyklus maximal eine Eskalationsstufe; Reset erst bei einem Zyklus mit protokollkompatiblem Pending-Erfolg UND ohne jede permanente Ablehnung; sofortiger Reset bei Konfigurationskorrektur oder Modus-Reaktivierung (zyklusinterner Fingerprint aus Aktivierungsflag/URL/Token-Identität, nur im Speicher, niemals protokolliert).
- **W3 Pending-404:** 404 auf dem Pending-Endpunkt ist strukturell permanent (Schnittstelle existiert nicht — falsche URL/alter Server), getrennt vom einzelauftragsbezogenen 404-Fachfall.
- **W4 Fehlerverdeckung:** Ein erfolgreicher Pending-Abruf eines Folgebatches verdeckt nicht mehr die im selben Zyklus gemeldete auftragsbezogene Diagnose — erst ein vollständig fehlerfreier Zyklus löscht den sichtbaren Fehlerzustand (zyklusinterne Fehlerregistrierung).
- **M1:** `ReadErrorDetailAsync` lehnt Nicht-Objekt-JSON ab, bevor `TryGetProperty` eine `InvalidOperationException` auslösen kann.
- **M2:** Server-kontrollierte Fehlerdetails werden kontrollzeichenbereinigt, auf 300 Zeichen begrenzt (mit Kürzungsmarker) und bereits an der Quelle durch den `OrchestrationSecretRedactor` geführt.
- **M5:** Nicht parsebares Erfolgs-JSON (`JsonException`/`NotSupportedException`) wird in `ScmWorkOrderPullApiException` gekapselt und damit der Klassifizierung zugeführt.
- **M3:** Token-Persistenz-Halbzustand als bekannte, dem Haupttoken-Muster entsprechende Unschärfe dokumentiert (kein inkonsistenter Endzustand, erneutes Speichern heilt).
- **M4:** Der klassische Pull-Service nutzt die zentrale `ScmWorkOrderPullErrorClassification` statt einer eigenen Privatkopie.
- **M6/M7:** Klassifizierungs-Dokumentation unterscheidet Pending-404 von Auftrags-404 und begründet die bewusst fehlende 429/Retry-After-Sonderbehandlung.
- **M8/Token-Redaction:** Beide Relay-Tokens werden bei jeder Auflösung prozesslebenlang im `OrchestrationSecretRedactor` registriert, damit auch eine serverseitige Spiegelung des Tokens niemals unmaskiert in UI/Logs gelangt.
- **B1-B6 Usability:** „Remote-Übersicht" statt „Remote-Status-Einstellungen" in allen Texten; „Consumer-Art" laienverständlich als Zweckbestimmung des Tokens in der Server-Verwaltung erklärt; „Haupt-Relay-Token" durch neutrale Formulierung ersetzt; durchgehende Zusicherung, dass das Relay-Token unberührt bleibt; nummerierte Handlungsschritte im Aktivierungs-Gate; Hinweis zum Token-Entfernen (Feld erst befüllen, dann vollständig leeren) an beiden Token-Feldern.
- **Screenshot-Nachweis:** `CaptureEvidence` im konsolidierten `General_BaseAndSettings_E2E` (Smart-Token-Bereich wird per Mausrad-Scroll in den sichtbaren Bereich gebracht), Ergebnis in `docs/projects/projekt-ereignisverarbeitung/schritt-3-nachweis/screenshots/smart-orchestration-token-section.png` — zeigt beide Token-Felder mit „bereits hinterlegt"-Indikator und Entfernen-Hinweis.

Neue/erweiterte Tests der Korrekturiteration (alle bestanden):

| Test | Nachweis |
|------|----------|
| `RunOnceAsync_OrderLevelPermanentRejection_EscalatesAcrossCyclesDespiteSuccessfulPending` | W1/W2/W4: auftragsbezogene Ablehnung eskaliert über Zyklen hinweg trotz erfolgreichem Pending-Abruf; der erfolgreiche Pending-Abruf allein heilt nicht; Fehler bleibt sichtbar |
| `RunOnceAsync_MultiplePermanentOrderFailuresInOneCycle_EscalatesOnlyOncePerCycle` | W2: maximal eine Eskalationsstufe pro Zyklus |
| `RunOnceAsync_TokenCorrection_ResetsEscalationImmediately` | Konfigurationskorrektur setzt Eskalation sofort zurück |
| `RunOnceAsync_ModeReactivation_ResetsEscalation` | Modus-Reaktivierung setzt Eskalation sofort zurück |
| `RunOnceAsync_PendingEndpointNotFound_IsPermanentWithUrlGuidance` | W3: Pending-404 eskaliert als permanente Ablehnung |
| `RunOnceAsync_ProtocolVersionMismatch_EscalatesInsteadOfMinutelyRetry` | Protokollversion-Mismatch eskaliert statt Minutentakt |
| `ScmWorkOrderPullClientTests` (5 neue) | M1/M2/M5: Nicht-Objekt-Fehler-JSON, Kontrollzeichen/Längenbegrenzung der Details, JsonException-Kapselung |
| `SmartOrchestrationPullProbeTests.ProbeAsync_PendingEndpointNotFound_IsPermanentWithUrlGuidance` | W3 auf Probe-Ebene |
| Gate-Tests (aktualisiert) | B1/B4/B5/B6: nummerierte Schritte, „Remote-Übersicht", Consumer-Art-Erklärung, Relay-Token-Zusicherung, kein „Haupt-Relay-Token" |

Fokussierter Lauf der Korrekturiteration: **57 erfolgreich, 0 fehlgeschlagen** (SmartWorkOrderPullServiceTests, SmartOrchestrationPullProbeTests, ScmWorkOrderPullClientTests, ScmProcessingModeServicePullProbeGateTests, ScmWorkOrderPullServiceTests, SmartTokenCoexistenceClientTests).

E2E/OsInterface: `General_BaseAndSettings_E2E` mit `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR` — **bestanden** (1/1, ca. 2 min). Hinweis zum Verlauf: Zwei vorherige Läufe scheiterten an jeweils unterschiedlichen, seit langem bestehenden UI-Automatisierungs-Zeitrennen in Schritten ohne jeden Bezug zu diesem Schritt (KI-Plugin-Speichern, Trigger-Keyword-Sichtbarkeit) — das App-Log belegt in beiden Fällen einwandfreien Start und erfolgreiche Verarbeitung; unter paralleler Build-Last reproduzierbar, im unbelasteten Lauf stabil grün.

Vollständige stabile Lane der Korrekturiteration: **3850 erfolgreich, 0 fehlgeschlagen, 3 übersprungen, 3853 gesamt, 8 min 28 s** (siehe Abschnitt „Stabile Testlane" oben). Format-Verify (`dotnet format Softwareschmiede.slnx --verify-no-changes`): **sauber** (Exit-Code 0). Server-Testlane: von dieser clientseitigen Korrektur nicht berührt.

