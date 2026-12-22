# Ergebnis Schritt 9b: GitHub-Schreibwerkzeuge im Orchestrierungs-MCP-Vertrag

## Status: Abgeschlossen (mit registrierter externer Verifikation)

## Gelieferter Umfang

1. **Vier SCM-Schreibwerkzeuge** im internen MCP-Vertrag v1 (additive, abwärtskompatible Erweiterung — kein v2): `comment_add`, `reaction_add` (ohne Schranke), `issue_body_update`, `issue_assign` (ausschließlich Selbstzuweisung, nur Issues) — projekt- und sessiongebunden, dreistufiges Ereigniskontext-Gate plus Pausensteuerung, einmalige payloadgebundene Bestätigungsschranke für die drei öffentlich sichtbaren Schreibvorgänge, deterministische serverseitige Aktions-IDs mit marker-/zustandsbasiertem Provider-Reconcile (kein sichtbares Duplikat bei Wiederholung oder ungewissem Ausgang), typisierte Fehler `SCM_PERMISSION_DENIED`/`SCM_PROVIDER_ERROR` mit `failureKind`, `outcomeUncertain` und `retryAfterUtc`.
2. **Providerfähigkeit** `IScmIssueAssignmentWriter` mit GitHub-Implementierung (Identitätswächter, CanWrite-Prüfung, zustandsbasierte Idempotenz).
3. **Additiv erweiterter normalisierter Ereignisvertrag** (`contentNodeId`/`contentDatabaseId`) für Kommentar-Reaktionsziele; Auflösung der numerischen Provider-Kennung aus ingestierten Ereignissen statt Rohpayload-Parsing; Serialisierungspfad Statusserver → App → durable Nutzlast durchgehend verifiziert.
4. **Persistentes Ereignis-Ledger** (drei Werkzeuge, EF-Migration rein additiv, Unique-Index Projekt+EventKey, serverseitig erzwungene Statusmenge) ersetzt die mit dem Sandbox-Vertrag kollidierende Tabellendatei.
5. **RawPayload-Korrektur**: `includeRawPayload=false` entfernt eingebettete Rohpayloads rekursiv — auch bei historisch persistierten Alt-Ereignissen; inhaltsfreie Hash-/Trunkierungsnachweise bleiben dokumentiert erhalten.
6. **Delegations-Vertragsarbeit** (nachträglicher Scope, verbindliche Nutzerentscheidung): korrigierte Werkzeugbeschreibungen der drei `start_*_task`-Werkzeuge und `send_prompt`, neuer Systemprompt-Abschnitt „KI-Sessions steuern und Aufgabenausführungen delegieren", Skill-Regelwerk — ausdrücklich **kein** Host-Automatismus, **keine** Event-Kopplung.
7. **Skill** `softwareschmiede-scm-events` an beiden Ablagen inhaltsgleich aktualisiert (Delegation + Ledger).
8. **Dokumentation**: Vertragsdoku mit Vertragsgeschichte, Hilfeseite `orchestrierung-betrieb.md`, README, Release Notes.

## Testnachweis

Stabile Lane synchron im Vordergrund mit `SOFTWARESCHMIEDE_SKIP_CONPTY_TESTS=1` und vollem Build zuvor (0 Warnungen/0 Fehler): **3927 erfolgreich, 0 Fehler, 3 übersprungen, gesamt 3930**. Formatierung per `dotnet format` fixiert.

## E2E-Befund (Nutzerentscheidung umgesetzt)

`ProjectDetail_OrchestrationPluginSwitchCopilotToDevin_E2E` war in isolierten Einzelläufen rot — identisch auf dem Basiscommit ohne 9b-Änderungen nachgewiesen (git-stash-Gegenprobe). Ursache sind die in `CLAUDE.md` beschriebenen Korruptionsbedingungen dieser Sandbox bei hintergründeten Testläufen; in der finalen sauberen Vordergrund-Lane ist derselbe Test grün. Feststellung: **pre-existing/umgebungsbedingt, kein Blocker** (verbindliche Nutzerentscheidung) — und im Abschlussnachweis tatsächlich bestanden.

## Offene externe Verifikation (registriert, kein versteckter Verzicht)

- **Echte GitHub-Fernwirkung der vier Schreibwerkzeuge** ist noch nicht gegen den produktiven Provider nachgewiesen. Voraussetzung: Installation des Fixes in der produktiven Testinstallation plus ein frisches, natürlich eingehendes Issue. Verantwortlicher Verifikationsschritt: authentischer Vollautomatik-Lauf (Webhook → Orchestrierer → Delegation per `send_prompt` → Worker-Bearbeitung → sichtbare SCM-Aktionen) — der Live-Lauf wird bewusst **nicht** manuell angestoßen, damit die Beweiskraft des Vollautomatik-Nachweises erhalten bleibt (verbindliche Nutzerentscheidung in `requirement.md`).
- Die Vertrags- und Verarbeitungslogik ist bis dahin durch echte HTTP-`tools/call`-Protokolltests und Service-Tests mit schreibfähigem Test-Provider abgenommen.

## Dokumentierte Abweichungen vom Lifecycle

1. **Keine Unteragenten:** Diese Instanz ist selbst ein Devin-Subagent ohne Werkzeug zum Start weiterer Subagenten. Sämtliche Lifecycle-Schritte inklusive Reviews wurden von derselben Instanz mit den jeweiligen Skill-Prüfperspektiven (`review-plan`, `review-code`, `license-check`, `review-usability`) durchgeführt; die eingeschränkte Unabhängigkeit der Reviews ist in jedem Artefakt vermerkt.
2. **Planwortlaut §6 (RawPayload):** inhaltsfreie Nachweisfelder bleiben in `normalizedEvent` erhalten — in `review.md`, Vertragsgeschichte und Release Notes konsistent begründet.
3. **Gleichlautende Korrektur aller drei `start_*_task`-Beschreibungen** statt nur `start_issue_task` — der diagnostizierte Defekt ist mechanismusidentisch; eine Korrektur nur eines der drei Werkzeuge hätte den Vertrag inkonsistent belassen.

## Retrospektive (kurz)

Die wichtigste Lehre des Schritts: Der Produktivdefekt des fehlenden Initialprompts war kein Implementierungsfehler, sondern eine implizite Quersubvention — das System „funktionierte" historisch nur, weil klassische Trigger zufällig Prompts lieferten. Die verbindliche Nutzerentscheidung, die Delegation beim Orchestrierer zu belassen statt einen Host-Automatismus zu bauen, hält die Architektur ehrlich: Erklärbarkeit des Vertrags statt versteckter Kopplung. Zweitens hat sich die Hintergrund-Korruption der Sandbox als wiederkehrende Fehlerquelle falscher Rotläufe erwiesen — der endgültige Nachweis gehört immer in eine saubere Vordergrund-Lane.
