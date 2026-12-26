# Code-Review — Schritt 19 (Isolationsbruch / Dauerfehler-Eskalation)

**Stand:** 2026-12-26
**Prüfmodus:** Die Prüfung wurde in dieser Fortsetzungssession selbst an jedem geänderten/Hinzugefügten
Artefakt durchgeführt (Diff-Lektüre plus gezielte Gegenproben an den Aufrufstellen). Die vom Lifecycle
bevorzugte Delegation an einen frischen Unteragenten war in dieser Session technisch nicht verfügbar;
die Befunde sind deshalb mit den selbst ausgeführten Verifikationskommandos belegt.

## Geprüfte Artefakte und Befunde

### 1. `OrchestrationUserEnvironmentInspector` (neu)

- Segmentweiser Vergleich (`IsSessionInternalPath`, OrdinalIgnoreCase über `Path.GetFullPath`-normalisierte
  Segmente) — verifiziert durch `Resolve_LookAlikeDirectoryIsNotTreatedAsSessionInternal` und die
  Inspector-Tests; ein Substringvergleich hätte `orchestration-sessions-backup` fälschlich getroffen. **Korrekt.**
- Nicht normalisierbare Einträge gelten nicht als session-intern (fail-safe Richtung: keine falsche
  Abhilfeempfehlung auf unbeteiligte Benutzerpfade). **Korrekt.**
- Alle Registry-/Prozesszugriffe ausnahmegekapselt, niemals schreibend — Lektüre verifiziert; es existiert
  kein Schreibzugriff in der Datei (Suchmuster `SetEnvironmentVariable|Registry` über die Datei: kein Treffer). **Korrekt.**
- Kleinigkeit: Doc-Kommentar Zeile 31 enthält Leerzeichen in `( OrdinalIgnoreCase )` — kosmetisch, kein Handlungsbedarf.

### 2. `DevinNativeExecutableResolver`

- Filterung ausschließlich bei `IsAutomaticPathCandidate` (PATH-Suche und bare-configured PATH-Suche);
  explizite Wege strikt — verifiziert durch `Resolve_ExplicitlyConfiguredPathIsNeverFiltered`
  (konfigurierter Pfad unterhalb `orchestration-sessions` wird **nicht** gefiltert). **Korrekt.**
- Bare-configured PATH-Suche (`devin` als blanker Name) erfährt dieselbe Filterung — bewusst korrekt:
  die Verschmutzung wirkt über PATH unabhängig davon, wer die Suche auslöst. **Korrekt.**
- `SessionInternalCandidates` dient als Diagnosefakt im Auflösungsergebnis und in der
  Nicht-gefunden-Meldung. **Korrekt.**
- Verifizierte Besonderheit: Wird der Kandidat gefiltert, bevor `Path.GetFullPath` greift, ist die
  Liste deduplikationsrein — die Auflösung dedupliziert `natives` separat; die Diagnoseliste kann
  im Mehrfachfall Dubletten desselben Pfads über mehrere PATH-Einträge enthalten. Impact: nur
  Anzeigetext, vernachlässigbar.

### 3. `OrchestrationErrorEscalationPolicy` + `ProjectOrchestrationSessionHost`

- Signatur = redigierter Fehlertext — verifiziert, dass deterministische Konfigurationsfehler
  (Mehrdeutigkeits-/Nicht-gefunden-Texte des Resolvers) über Neustarts hinweg exakt identisch sind;
  transiente Fehler variieren typischerweise. Hinweis: Fehlertexte mit eingebetteten flüchtigen
  Werten (etwa GUID-artige Session-Ids) würden nie als identisch erkannt — die Eskalation bliebe
  dann aus (fail-safe Richtung: kein falscher Eskalationsalarm, nur kein Backoff-Vorteil). **Bewusst tragbar.**
- Zählerstände: `NextIdenticalCount` beginnt bei Signaturwechsel mit 1 — verifiziert durch Policy-Tests. **Korrekt.**
- Backoff-Kappen stufig 5/15/60 min; der exponentielle Anteil wächst weiter — der Neustart-Takt
  verlängert sich monoton, Selbstheilung bleibt möglich. **Korrekt.**
- Transkript-Disziplin: identische Wiederholungen jenseits der Schwelle werden nicht mehr einzeln
  ins Transkript geschrieben; Signaturwechsel bleiben sichtbar. Durch Host-Test
  `IdenticalDeliveryFailures_ShouldNotFloodTranscriptAfterEscalation` verifiziert. **Korrekt.**
- Eskalations-Audit `session-error-escalated` genau beim Übergang (Schwellen-Gleichheit). **Korrekt.**
- Reset aller Eskalationszustände in `MarkDeliverySucceeded` — zusätzlich zum E2E durch den in der
  Verifikation ergänzten Host-Test `IdenticalDeliveryFailures_ShouldResetEscalationAfterSuccessfulDelivery`
  belegt. **Korrekt.**
- Proaktive Verschmutzungserkennung beim Hoststart: einmalig je Host, best-effort gekapselt, Audit
  `session-path-pollution-detected`. **Korrekt.**
- **Behobener Review-Fund dieser Session:** Die ursprüngliche eskalierte Meldung doppelte die
  handlungsleitende Rahmung (Wiederholungszähler, Taktzusage, Selbstheilungszusage), die die
  Projektansicht ebenfalls ausgibt — der Anwender las jeden Satz zweifach. Behoben durch schlanken
  technischen Detailtext im Backend; Testerwartungen und E2E angepasst, Screenshot-Nachweis erneuert.

### 4. UI-Schicht (`ProjectDetailViewModel`, resx de/en)

- Eskalationsrahmen nur bei `IdenticalFailureEscalationCount >= EscalationThreshold` — verifiziert
  durch `ProjectDetailOrchestrationEscalationTests` (unterhalb der Schwelle transitorische Rahmung).
- Verschmutzungswarnung unabhängig vom Fehlerzustand sichtbar — bewusst korrekt: die Gefährdung
  besteht auch im fehlerfreien Lauf (nächster Neustart). **Korrekt.**
- resx de/en beide Schlüssel vollständig; XML validiert. **Korrekt.**

### 5. Test-Infrastruktur (`RecordingOrchestrationAgentBackend`)

- `TryConsumeFault` zählt Verbräuche gegen die armierte Anzahl (`armedCount` wird je Aufruf aus der
  aktuellen Steuerdatei ermittelt) — verifiziert: einfache Listung wirkt wie zuvor genau einmal,
  Mehrfachlistung armiert identische Wiederholungen. **Korrekt.**
- Die Verbrauchsverfolgung ist instanzbezogen (`RecordingOrchestrationTestControlState` je Backend,
  prozessweit innerhalb der aufgezeichneten App-Instanz) — der E2E armiert bewusst großzügig (5×),
  weil im selben Test bereits ein communication-error desselben Plugins verbraucht wurde. **Korrekt
  und im Test kommentiert.**

### 6. Out-of-Scope-Prüfung des Diffs

- `git status`/`git diff`-Lektüre: sämtliche Änderungen gehören zum Schritt-19-Themenkreis
  (Orchestrierung, Resolver, Eskalation, deren Tests und Doku). Keine fremden Aufräumarbeiten im Diff.
  Ausnahme bewusst dokumentiert: keine — die `nul`-Regel und Hook-Vorgaben wurden beachtet.

## Verbleibende, bewusst akzeptierte Punkte

1. Wiederholungszähler erscheint sowohl in der UI-Rahmung als auch im technischen Detailtext —
   bewusst belassen, damit der Detailtext für nicht-UI-Konsumenten (Log/Audit) selbsthaltend bleibt.
2. Kein gezielter Test für eine nicht lesbare Registry (auf Windows schwer herstellbar); der
   best-effort-Pfad ist defensiv implementiert und von den Host-Tests mit implizit abgedeckt.
3. Die Eskalation erkennt nur exakt identische Fehlertexte; variierende transiente Fehler eskalieren
   nie (fail-safe-Richtung, dokumentiert).

## Ergebnis

Keine offenen Korrekturen. Zwei während der Verifikation gefundene Mängel (doppelte Rahmung;
fehlender Reset-Host-Test als Plannachweis) wurden in dieser Session behoben bzw. ergänzt und sind
durch Tests belegt.
