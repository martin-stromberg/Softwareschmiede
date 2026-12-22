# Unabhängige Test- und Lizenz-Verifikation — Schritt 3 (Zuverlässiger Abruf)

Verifiziert am 2026-12-21 durch unabhängigen Verifikationsagenten, HEAD `74de803a1a4236c750565bd510cfafbe0a9e1fdd`, Branch `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`, Vergleichsbasis `projekt-ereignisverarbeitung...HEAD`. Keine Codeänderungen, keine Commits.

## Teil 1 — Lizenz-Prüfung

**Befund: keine neuen Abhängigkeiten.**

- `git diff projekt-ereignisverarbeitung...HEAD` enthält **keinerlei** Änderungen an `*.csproj`, `*.props`, `*.targets`, `packages.config` oder `*.json` (geprüft über `--stat` und `--name-only` mit Filter). Der Diff umfasst 46 Dateien, ausschließlich C#-Quellcode/Tests sowie Projekt-Dokumentation.
- Da keine neuen Pakete/Abhängigkeiten hinzukamen, entfällt eine Lizenzprüfung im engeren Sinne; der Bestand ist unverändert.

## Teil 2 — Test-Verifikation

### 1. Voller Solution-Build

`dotnet build Softwareschmiede.slnx` — **0 Warnungen / 0 Fehler**, alle Projekte (inkl. App und Tests) erfolgreich. Behauptung **bestätigt**.

### 2. Stabile Lane

Kommando (synchron, vollständig abgewartet):
`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "Category!=OsInterface"`

Echtes Ergebnis (TRX: `src/Softwareschmiede.Tests/TestResults/stable-lane-verify.trx`):

| Metrik | Behauptet | Gemessen | Urteil |
|---|---|---|---|
| Bestanden | 3838 | **3838** | exakt |
| Fehlgeschlagen | 0 | **0** | exakt |
| Übersprungen | 3 | **3** | exakt |
| Gesamt | 3841 | **3841** | exakt |
| Dauer | — | 6 min 43 s | — |

Die 3 Übersprungenen sind plattformbedingte Nicht-Windows-Skips (`ResolveShutdownCommand_Linux/MacOS_RemainsUnchanged`, `Open_OnNotWindows_ThrowsPlatformNotSupportedException`) — erwartbar und unauffällig. `outcome="Failed"` kommt im TRX **0-mal** vor.

### 3. Stichproben aus dem realen Lauf (TRX-geprüft, alle `Passed`)

- **Credential-Auflösung:** `SmartTokenCoexistenceClientTests.CredentialResolution_ResolvesBothTokensIndependentlyWithoutFallback` → **Passed**. Die Klasse hat 3 Tests im Lauf, alle bestanden (`CredentialResolution_…`, `RelayClientInterface_IsConsumerKindAgnostic`, `SmartPullProbe_WithBothTokensStored_TransmitsSmartTokenWithSmartDeclaration`).
- **SmartOrchestrationPullProbeTests** (8/8 Passed): u. a. `ProbeAsync_BothTokensStored_UsesSmartTokenNotMainToken`, `ProbeAsync_MainTokenWithoutSmartToken_IsNotConfiguredWithProvisioningGuidance`, `ProbeAsync_Unauthorized_IsPermanent`, `ProbeAsync_ServerErrorAndNetworkFailure_AreTransient`, `ProbeAsync_ConsumerKindConflict_IsPermanentWithServerDetail`, `ProbeAsync_ProtocolVersionMismatch_IsPermanentWithDistinctDetail`.
- **Eskalationstests** (`ScmSmartWorkOrderPullServiceTests`, 2/2 Passed): `RunOnceAsync_PermanentRejection_EscalatesInsteadOfMinutelyRetry`, `RunOnceAsync_AfterCorrection_HealsAndResetsEscalation`.
- **Pull-Probe-Gate** (`ValidateSmartActivation_*`, 5/5 Passed): inkl. `TransientPullProbeFailure_DeniesWithDistinctReason`, `PermanentPullProbeFailure_DeniesWithCauseAndGuidance`, `PullProbeSkipped_WhenCheapChecksAlreadyDeny`.

### 4. E2E-Lane (betroffene UI)

Kommando (synchron, vollständig abgewartet):
`SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1 dotnet test src/Softwareschmiede.Tests/Softwareschmiede.Tests.csproj --filter "FullyQualifiedName~General_BaseAndSettings_E2E"`

Ergebnis: **1/1 bestanden, 0 fehlgeschlagen, Dauer 1 min 46 s** (TRX: `e2e-settings-verify.trx`). Der Test enthält die neuen Schritt-3-Assertions zum Zwei-Token-Modell (Smart-Token-PasswordBox aktiviert/gesperrt, „bereits hinterlegt"-Indikator über echten `WindowsCredentialStore` mit Preserve/Restore des real hinterlegten Tokens). Behauptung **bestätigt**.

### 5. Format-Gate

`dotnet format Softwareschmiede.slnx --verify-no-changes` — **Exit-Code 0, keine Verstöße**. Behauptung **bestätigt**.

### 6. Screenshot-Konvention (visuelle Nachweise)

Repo-Konvention aus den Schritten 1/2: FlaUI-E2E-UI-Features werden mit Screenshots belegt (`CaptureEvidence`, nur aktiv bei gesetztem `SOFTWARESCHMIEDE_E2E_SCREENSHOT_DIR`), die Bilder werden in den jeweiligen `schritt-N-nachweis/screenshots/`-Ordner kopiert und **visuell gesichtet** (Sichtprüfung).

Befund für Schritt 3:

- Der E2E-Diff (`E2E_RemoteStatusSettings.cs`, `SettingsView.cs`) fügt **keinen** neuen `CaptureEvidence`-Aufruf für die Smart-Token-UI hinzu — im Diff keinerlei Screenshot-/PNG-Bezug (geprüft). Die im selben Test vorhandenen `CaptureEvidence`-Aufrufe stammen aus früheren Schritten (Beobachtungsmodus, Migrationsdiagnose).
- Im Branch-Diff ist **keine** `.png`-Datei enthalten; ein `schritt-3-nachweis/screenshots/`-Ordner existiert nicht.
- In `steps.md` und `schritt-3-entscheidungen.md` ist keine explizite Screenshot-Pflicht für Schritt 3 festgeschrieben (kein Treffer für „screenshot"/„Sichtprüfung"/„visuell").

**Einordnung:** Formal gibt es für Schritt 3 keine dokumentierte Screenshot-Pflicht in den Plandokumenten; die Schritt-3-UI-Änderung ist vergleichsweise klein (eine zusätzliche PasswordBox + Indikator im bestehenden Einstellungs-Expander) und wird behaviorell (Enabled-Zustand, Stored-Hint-Sichtbarkeit, Persistenz) statt visuell abgenommen. Wer die Schritt-1/2-Konvention („jedes UI-Feature mit Screenshot + Sichtprüfung") als verbindlichen Standard liest, findet hier eine **Lücke**: kein visueller Nachweis der neuen Smart-Token-UI. Die Sichtprüfung selbst war nicht Teil dieses Auftrags — die Entscheidung, ob ein Screenshot nachgefordert wird, liegt beim Abnehmenden.

## Gesamturteil

**Alle quantitativen Behauptungen exakt bestätigt** (Build 0/0; stabile Lane 3838/0/3 von 3841; E2E 1/1; Format-Gate sauber). Alle Stichproben-Tests (Credential-Auflösung, SmartTokenCoexistence, PullProbe, Eskalation, Activation-Gate) existieren und sind im realen Lauf bestanden. Keine neuen Abhängigkeiten, Lizenzlage unverändert. Einziger offener Punkt: kein visueller Screenshot-Nachweis der neuen Smart-Token-UI — je nach Auslegung der Projekt-Konvention eine Nachforderung wert, in den Plandokumenten des Schritts aber nicht gefordert.
