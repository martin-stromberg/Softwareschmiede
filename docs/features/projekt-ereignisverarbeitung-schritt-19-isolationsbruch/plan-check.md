# Planprüfung — Schritt 19 (Isolationsbruch / Dauerfehler-Eskalation)

**Geprüftes Artefakt:** `plan.md` gegen `requirement.md` (AK-1..AK-5) und den Implementierungs-Endstand.
**Stand:** 2026-12-26, nach Abschluss der Implementierung (nachträgliche Verifikationsprüfung).

## Abdeckung der Akzeptanzkriterien

| AK | Planungsdeckung | Umsetzungsdeckung (verifiziert) |
|---|---|---|
| AK-1 Erkennung + durable Meldung + Abhilfe | Abschnitt A (Inspector) + E (proaktive Erkennung) | `OrchestrationUserEnvironmentInspector` (segmentweiser Vergleich, niemals schreibend), proaktive Prüfung beim Hoststart mit Log + Audit (`session-path-pollution-detected`), Verschmutzungswarnung in der Projektansicht (`Orch_PathPollutionWarningFormat` de/en) — **erfüllt** |
| AK-2 Resolver-Robustheit | Abschnitt B | Filterung ausschließlich automatischer PATH-Kandidaten, explizite Konfiguration strikt; `SessionInternalCandidates` im Auflösungsnachweis; Abhilfe in Mehrdeutigkeits- **und** Nicht-gefunden-Meldung (letztere über den Plan hinaus ergänzt, positiv) — **erfüllt** |
| AK-3 Backoff-Eskalation + Selbstheilung | Abschnitt C | Signaturvergleich am redigierten Fehlertext, Schwelle 3, Kappen 5→15→60 min, Transkript-Disziplin, Reset in `MarkDeliverySucceeded` — **erfüllt**; Selbstheilung zusätzlich E2E-nachgewiesen |
| AK-4 externe Verifikation | Szenario 8, bewusst extern | beim Anwender; **offen/pending** — kein Closing-Keyword, Issue #604 bleibt offen. Hinweis: Der HKCU-Benutzer-PATH war bei der Abschlussprüfung am 26.12. bereits unverschmutzt (vermutlich bereits bereinigt); die kontrollierte produktive Wiederholung obliegt weiterhin dem Anwender |
| AK-5 zentrale Sichtbarkeit de/en | Abschnitt D | `Orch_ErrorEscalatedFormat` + `Orch_PathPollutionWarningFormat` in `UiStrings.resx` und `UiStrings.en.resx`; E2E-Sichtnachweis mit Screenshot — **erfüllt** |

## Geprüfte Akzeptanzszenarien des Plans

| Szenario | Nachweis | Stand |
|---|---|---|
| 1 Resolver-Hauptrichtung | `Resolve_IgnoresSessionInternalCopyAndResolvesProductiveNative` | bestanden |
| 2 fail-closed bei echter Mehrdeutigkeit | `Resolve_StillFailsClosedForTwoGenuineInstallations` + `...AmbiguityErrorNamesExplicitConfigurationRemediation` | bestanden |
| 3 explizite Striktheit | `Resolve_ExplicitlyConfiguredPathIsNeverFiltered` | bestanden |
| 4 Segment- statt Substringvergleich | `OrchestrationUserEnvironmentInspectorTests` + `Resolve_LookAlikeDirectoryIsNotTreatedAsSessionInternal` | bestanden |
| 5 Eskalation ab 3 identischen Fehlschlägen | `IdenticalDeliveryFailures_ShouldEscalateAfterThreshold`, Transkript-Disziplin-Test, Policy-Tests | bestanden |
| 6 Reset nach erfolgreicher Zustellung | `IdenticalDeliveryFailures_ShouldResetEscalationAfterSuccessfulDelivery` (im Verlauf der Verifikation ergänzt — die ursprüngliche Testmatrix enthielt ihn nicht explizit) + E2E-Selbstheilung | bestanden |
| 7 UI-Rahmung de/en | `ProjectDetailOrchestrationEscalationTests` + resx-Konsistenz | bestanden |
| 8 externe Verifikation | anwenderseitig | **offen** |

## Abweichungen vom Plan (bewusst, dokumentiert)

1. **Schlankerer Backend-Fehlertext**: Der eskalierte `_lastUnhandledError` trägt technische Details
   und Abhilfe, aber nicht mehr die vollständige handlungsleitende Rahmung — diese liegt allein in
   der darstellenden Schicht (`Orch_ErrorEscalatedFormat`). Grund: Bei der Verifikation wurde die
   andernfalls doppelte Rahmung (identische Sätze in Rahmung und Detail) als Usability-Mangel
   erkannt und behoben. Der Wiederholungszähler verbleibt als technischer Fakt im Detailtext.
2. **Schlüsselnamen der UI-Texte** weichen von den im Plan skizzierten ab
   (`Orch_ErrorEscalatedFormat`/`Orch_PathPollutionWarningFormat` statt vier Einzelschlüssel) —
   dieselbe Abdeckung in der etablierten Format-String-Form der Fehlerbausteine.
3. **Nicht-gefunden-Fehlermeldung des Resolvers** nennt verworfene session-interne Kandidaten und
   die Bereinigungsabhilfe zusätzlich — über den Plan hinaus, exakt die Diagnoselücke des Vorfalls.

## Restfragen / negative Fälle

- **Kein automatisierter Registry-Eingriff**: bewusste Scope-Entscheidung (Benutzer-PATH gehört
  nicht ausschließlich der Anwendung) — im Plan begründet, in der Abhilfeanleitung konsequent
  geführt.
- **Hersteller-Eskalation Devin-Updater** bleibt externer offener Punkt (kein Produktcode).
- **Kind-PATH-Neuaufbau (Whitelist statt Erbe)** bleibt bewusst ausgenommen (Funktionsrisiko);
  die Filterung im Resolver mildert die Auswirkung stattdessen produktseitig.
- Negativfall „Inspektion wirft niemals" ist implementiert (best-effort gekapselt) und durch
  die Host-Tests mit abgedeckt; ein gezielter Test mit nicht lesbarer Registry ist auf Windows
  nicht ohne weiteres herstellbar — als Restrisiko dokumentiert, Impact gering (best effort).

## Ergebnis

Der Plan deckt alle Akzeptanzkriterien; die Umsetzung deckt alle Akzeptanzszenarien. AK-4 bleibt
als einzige externe Verifikation registriert offen — kein stiller Verzicht, sondern dokumentierte
Anwenderaktion mit vorbereitetem Reparaturskript.
