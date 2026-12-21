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

Ergebnis: **bestanden** — 3831 erfolgreich, 0 fehlgeschlagen, 3 übersprungen (plattformbedingte Skips: Linux/macOS-Shutdown-Auflösung, Nicht-Windows-Verzeichnisöffnung), 3834 gesamt, Dauer 6 min 46 s. Die Übersprungenen sind vorab bekannte, plattformbedingte Skips ohne Bezug zu diesem Schritt. `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` ist der für diese Sandbox vorgeschriebene Schalter (ConPTY-Isolation funktioniert hier nachweislich nicht — Umgebungsbeschränkung, kein Codebefund).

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
