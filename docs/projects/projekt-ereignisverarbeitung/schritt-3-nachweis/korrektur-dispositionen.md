# Schritt 3 — Dispositionen der Korrekturiteration (2026-12-21)

Antwort auf die vier unabhängigen Reviews (Code, Plan, Usability, Testverifikation).
Jeder Befund ist entweder korrigiert oder begründet dokumentiert.

## Schwere Befunde (Code-Review)

| Befund | Disposition |
|--------|-------------|
| **W1** Eskalation nur am Pending-Endpunkt, auftragsbezogene Ablehnungen uneskaliert | korrigiert — Eskalation gilt für den Smart-Pull-Pfad als Ganzes (Pending, Claim/Release/Completion, Protokollversion); Test `RunOnceAsync_OrderLevelPermanentRejection_EscalatesAcrossCyclesDespiteSuccessfulPending` |
| **W2** Eskalations-Reset bereits durch erfolgreichen Pending-Abruf trotz andauernder Auftragsablehnungen; mehrere Stufen pro Zyklus | korrigiert — Reset erst bei protokollkompatiblem Pending-Erfolg UND zyklusweit ohne permanente Ablehnung; maximal eine Stufe pro Zyklus; Tests `..._EscalatesAcrossCyclesDespiteSuccessfulPending`, `RunOnceAsync_MultiplePermanentOrderFailuresInOneCycle_EscalatesOnlyOncePerCycle` |
| **W3** HTTP 404 des Pending-Endpunkts als transient fehlklassifiziert | korrigiert — Pending-404 strukturell permanent (Probe und Laufzeit), getrennt vom Auftrags-404; Tests `RunOnceAsync_PendingEndpointNotFound_IsPermanentWithUrlGuidance`, `ProbeAsync_PendingEndpointNotFound_IsPermanentWithUrlGuidance` |
| **W4** Erfolgreicher Pending-Abruf eines Folgebatches verdeckt die Zyklusdiagnose | korrigiert — erst ein vollständig fehlerfreier Zyklus löscht den sichtbaren Fehlerzustand (zyklusinterne Fehlerregistrierung, kein per-Batch-`Clear()` mehr) |

## Kleinere Befunde (Code-Review)

| Befund | Disposition |
|--------|-------------|
| **M1** `InvalidOperationException` bei Nicht-Objekt-Fehler-JSON maskiert die eigentliche Diagnose | korrigiert — `ReadErrorDetailAsync` lehnt Nicht-Objekt-JSON vor `TryGetProperty` ab; Test `GetPendingAsync_NonObjectErrorBody_ThrowsClassifiableApiException` |
| **M2** Server-kontrollierte Fehlerdetails unbegrenzt/unbereinigt in UI und Logs | korrigiert — Kontrollzeichen entfernt, 300-Zeichen-Kappe mit Kürzungsmarker; Test `GetPendingAsync_ServerErrorDetail_IsLengthCappedAndControlStripped` |
| **M3** Halbpersistierter Zustand beim Token-Speichern | dokumentiert — dem Haupttoken-Muster entsprechende, bewusst akzeptierte Unschärfe: erneutes Speichern nach der Fehlermeldung heilt den Zustand vollständig, ein inkonsistenter Endzustand entsteht nicht (Kommentar in `SettingsViewModel.SaveAsync`) |
| **M4** Klassischer Pull-Service mit eigener Fehlerklassifizierungs-Privatkopie | korrigiert — zentrale `ScmWorkOrderPullErrorClassification.IsPullCommunicationError` überall |
| **M5** Nicht parsebares Erfolgs-JSON entgeht der Klassifizierung | korrigiert — `JsonException`/`NotSupportedException` werden in `ScmWorkOrderPullApiException` gekapselt; Test `GetPendingAsync_MalformedSuccessBody_ThrowsClassifiableApiException` |
| **M6/M7** 404-/429-Semantik der Klassifizierung undokumentiert | korrigiert — XML-Dokumentation der Klassifizierung unterscheidet Pending-404/Auftrags-404 und begründet die fehlende Retry-After-Auswertung |
| **M8** Token-Entfernen in der UI nicht erkennbar/dokumentiert | korrigiert — Entfernen-Hinweis an beiden Token-Feldern (XAML) und in der Hilfe (`remote-uebersicht.md`); Token-Redaction zusätzlich: beide Tokens werden prozesslebenlang im `OrchestrationSecretRedactor` registriert, Test `GetPendingAsync_ServerMirrorsToken_IsRedactedAtSource` |

## Usability-Befunde

| Befund | Disposition |
|--------|-------------|
| **B1** „Remote-Status-Einstellungen" ≠ tatsächlicher Abschnittsname | korrigiert — durchgehend „Remote-Übersicht" (Gate, Probe, Laufzeit, Hilfe, Release Notes) |
| **B2** Voraussetzungstext ohne Smart-Token/Probe-Erwähnung | korrigiert — `SmartOrchestrationGateText` nennt das Smart-Token in der „Remote-Übersicht" mit gelingendem Probe-Abruf |
| **B3** „Haupt-Relay-Token" als technischer Begriff | korrigiert — neutrale Formulierung; Gate-Test assertiert das Fehlen des Begriffs |
| **B4** „Consumer-Art" laienunverständlich | korrigiert — als Zweckbestimmung des Tokens in der Server-Verwaltung erklärt (Probe, Gate, Laufzeit) |
| **B5** Keine Zusicherung zum unberührten Relay-Token | korrigiert — in Probe-, Gate- und Laufzeit-Führungstexten |
| **B6** Lange Fließtext-Anleitung im Aktivierungs-Gate | korrigiert — nummerierte Schritte 1-4 |

## Plan-Review

| Befund | Disposition |
|--------|-------------|
| **R1-R3** (Konsistenz/Eskalation/Dokumentation) | durch W1-W4- bzw. M-/B-Korrekturen abgedeckt; Hilfe und Release Notes aktualisiert (`remote-uebersicht.md`, `orchestrierung-betrieb.md`, `ablauf-anwender.md`, `RELEASE_NOTES.md`) |

## Testverifikation

| Feststellung | Disposition |
|--------------|-------------|
| Fehlender Screenshot-Nachweis der Smart-Token-UI | korrigiert — `CaptureEvidence` im konsolidierten `General_BaseAndSettings_E2E` (Smart-Token-Bereich wird per Mausrad-Scroll sichtbar gemacht); Ergebnis: `screenshots/smart-orchestration-token-section.png` |
| Übrige Verifikation (Lane-Zahlen, E2E) | aktualisierte Zahlen in `docs/features/projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf/test-results.md` |
