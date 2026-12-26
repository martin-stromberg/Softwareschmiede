# Review — Schritt 19 (Isolationsbruch / Dauerfehler-Eskalation)

**Stand:** 2026-12-26
**Prüfmodus:** Selbst durchgeführte Anforderungsreview in dieser Fortsetzungssession (Delegation an
frische Unteragenten war technisch nicht verfügbar; die Einzelnachweise sind in `plan-check.md`,
`review-code.md`, `review-usability.md`, `license-check.md` und `test-results.md` mit selbst
ausgeführten Kommandos belegt).

## Anforderungsabdeckung (requirement.md / Issue #604, Schritt 19)

| AK | Ergebnis |
|---|---|
| AK-1 Verschmutzung der Benutzerumgebung wird zuverlässig erkannt, durable gemeldet und mit Abhilfe geführt | **erfüllt** — Inspector (segmentweise, niemals schreibend), proaktive Erkennung beim Hoststart (Log + Audit `session-path-pollution-detected`), Verschmutzungswarnung in der Projektansicht de/en, Abhilfe in allen Resolver-Fehlermeldungen |
| AK-2 Executable-Auflösung sperrt nicht mehr fail-closed durch session-interne Kopien | **erfüllt** — Filterung automatischer PATH-Kandidaten, explizite Konfiguration strikt, echte Mehrdeutigkeit bleibt fail-closed; 7 Resolver-Tests |
| AK-3 deterministische Dauerfehler eskalieren statt endlos im gleichen Takt zu laufen; Selbstheilung bleibt | **erfüllt** — Signaturzählung, Schwelle 3, Kappen 5/15/60 min, Transkript-Disziplin, Eskalations-Audit, Reset nach Erfolg; Host-Tests + E2E mit Sichtnachweis und Selbstheilungsnachweis |
| AK-4 produktive Bereinigung und kontrollierter Neustart durch den Anwender | **extern/offen** — beim Anwender; Reparaturskript liegt vor (`repair-orchestration-path.ps1` auf dem Desktop). Beobachtung 26.12.: HKCU-Benutzer-PATH bereits unverschmutzt. Issue #604 bleibt geöffnet (kein Closing-Keyword) |
| AK-5 zentrale Sichtbarkeit in der Projektansicht, de/en | **erfüllt** — `Orch_ErrorEscalatedFormat` + `Orch_PathPollutionWarningFormat` in beiden resx; ViewModel-Tests; E2E-Sichtnachweis mit Sichtprüfung |

## Verifikationsnachweise (Kurzfassung, Details in test-results.md)

- Reguläre Lane zweimal grün (Zwischenstand 4023/4026; finaler Lauf auf dem Endstand siehe test-results.md).
- OS-Interface-Lane: 117 bestanden, 2 fehlgeschlagen — beide Fehler (`InitializationscriptConfiguration`,
  `General_BaseAndSettings_E2E`) fachfremd zum Diff und **isolat bestanden**; Ursache Parallel-Lauf-/
  Eingabe-Interferenz der aktiv genutzten Maschine, dokumentiert.
- Fokussierte Feature-Abnahme: `ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` mit
  Screenshot-Erzeugung bestanden (2m58s) inklusive Eskalations-Sichtbarkeit, geometrischer Assertion
  und Selbstheilung (DB **und** UI-Verschwinden der Rahmung).
- 18/18 Abnahme-Screenshots einzeln sichtgeprüft, keine Layoutmängel.
- `dotnet format --verify-no-changes`: sauber.
- Lizenzprüfung: keine Abhängigkeitsänderungen.

## Bewusste Scope-Entscheidungen und Residuen

1. Kein automatischer Registry-Eingriff des Produkts — Erkennung + geführte manuelle Abhilfe.
2. Hersteller-Eskalation (Devin-Updater schreibt in isolierten Sessions in die reale Benutzer-Registry)
   bleibt externer Punkt des Issues.
3. Kind-PATH-Neuaufbau (Whitelist statt Erbe) bleibt ausgenommen; die Resolver-Filterung mildert
   produktseitig.
4. Eskalation erkennt nur exakt identische redigierte Fehlertexte (fail-safe: nie falscher Alarm).
5. Die Verschmutzungswarnung ist test- und textseitig belegt, aber nicht produktiv bebildert
   (Maschine zum Prüfzeitpunkt bereits unverschmutzt).

## Ergebnis

**Erfüllt mit ausstehender externer Verifikation (AK-4).** Der Merge in den Projektbranch ist mit
registriertem Pending-Nachweis zulässig; das Issue bleibt bis zur Anwender-Verifikation offen.
