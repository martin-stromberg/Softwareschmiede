# Planprüfung — Schritt 17

**Geprüftes Artefakt:** `plan.md`
**Prüfperspektive:** unabhängige kritische Prüfung gegen `requirement.md` (Akzeptanzkriterien 1–5) und die verbindlichen Projektregeln. Ausführung durch die Leitinstanz in getrennter Prüfphase (Umgebung ohne startbare Unteragenten — dokumentierte Ausnahme laut `todo.md`).

## Prüffragen und Befunde

### 1. Deckt der Plan jedes Akzeptanzkriterium mit echtem Nachweis ab?

| Kriterium | Nachweis im Plan | Bewertung |
|---|---|---|
| 1. Orchestrierte Aufgabe in zentraler UND projektinterner Liste, aus beiden aufrufbar | Szenario A Schritte 4–5: echte `start_issue_task`-Erzeugung, Screenshot + Klick-Öffnen aus beiden Listen | **Ausreichend** — zentraler Nachweis über den echten Erzeugungspfad |
| 2. Geöffnete orchestrierte Aufgabe verhält sich wie klassische (eigene Prompts, Busy/Texterhalt, Permissions) | Szenario B Schritte 4–6 (ACP) + Szenario A Schritt 7 (Konsole) | **Ausreichend mit Einschränkung:** Die ACP-Detailansicht wird an einer per `start_cli`/`send_prompt` gesteuerten Aufgabe geprüft, nicht an einer per `start_issue_task` erzeugten. Begründung im Plan (Modus-Ausschluss der Testinfrastruktur) ist schlüssig, weil ab Sessionstart keinerlei Unterschied mehr existiert — die Bestandsaufnahme belegt, dass Entstehungspfad und Laufzeitverhalten entkoppelt sind (kein Herkunftsfilter, keine Herkunftsverzweigung im gesamten Bedienpfad). |
| 3. Orchestrierer-`send_prompt` im selben Aufgabenchat | Szenario B Schritt 4 (ACP-Verlaufseintrag) + Szenario A Schritt 6 (Konsolen-Zustellung an dieselbe Session) | **Ausreichend** — der Transportweg (`WritePromptAsync` in dieselbe Session) wird in beiden Modi am realen MCP-Server belegt |
| 4. sourceKey-Dedupe unverändert, keine Duplikate, keine separate Liste | Szenario A Schritt 8–9 (Zweitaufruf mit neuer requestId, DB- und Listen-Nachweis, Negativbeleg) | **Ausreichend** |
| 5. Ist-Verifikation dokumentiert, kleine Lücken behoben/begründet | Implementierungsteil 5 (`verification.md`), L2-Dokumentation | **Ausreichend** |

### 2. Kritische Risiken der Planung

- **R1 — MCP-Seam als Produktivcode-Eingriff:** Der Seam liegt in `src/Softwareschmiede/Infrastructure` (Produktivassembly), nicht im Testprojekt. Risiko: versehentliche Produktivwirkung. **Bewertet:** Die Registrierung ist bereits test-only (`App.xaml.cs:486`, `TestModeDetector.IsTestMode()` + env-Var); der Seam erweitert nur dieses bereits instrumentierte Backend. Zusätzliche Absicherung: Der Seam darf die Zugangsdatei nur schreiben, wenn der Aufzeichnungspfad gesetzt ist (ohnehin Konstruktionsvoraussetzung). **Akzeptabel.**
- **R2 — Token im Klartext in Datei:** Vertraulichkeitsrisiko? **Bewertet:** Loopback-Token einer ephemeralen Test-App-Instanz im `%TEMP%`-Fixture-Verzeichnis; produktiv nie wirksam. Dokumentiert im Plan. **Akzeptabel.**
- **R3 — Szenario-B-Ehrlichkeit:** `start_cli` auf einer klassisch angelegten Aufgabe ist ein zulässiger produktiver Orchestrierer-Griff (das Werkzeug existiert genau dafür). Der Nachweis der Chat-Sichtbarkeit hängt am `send_prompt`-Transport, nicht an der Erzeugung. **Akzeptabel, aber:** In `verification.md` muss diese Zerlegung transparent begründet werden — ist im Plan vorgesehen.
- **R4 — FlaUI-Konsolidierungsregel:** Zwei Testmethoden mit je einer App-Instanz. Die Regel verlangt minimale Methodenzahl bei voller Abdeckung. Zwei Methoden sind das Minimum, weil SCM-Simulator-Modus und ACP-Testserver-Modus sich in einer App-Instanz ausschließen (`ScmE2EPluginManager` filtert auf KiSimulator). **Regelkonform.**
- **R5 — Zeitaufwand/Flakiness:** MCP-Handshake + Bestätigungsfluss + FlaUI in einem Test — viele bewegliche Teile. **Gegenmaßnahmen im Plan ausreichend** (Wartehelfer mit Timeouts, DB-Verifikation parallel zur UI).

### 3. Offene Punkte aus dem Plan — zwischenzeitlich geklärt

- **Envelope-Format:** `tools/call`-Antwort = JSON-RPC-Result mit `content[0].text` = serialisiertes Werkzeug-JSON (`ok`, `state`, ggf. `error.code`); confirmation-required liefert `error.code = CONFIRMATION_REQUIRED` plus `confirmationId`/`expiresAt` (`OrchestrationMcpServer.cs:350-357`, `OrchestrationMcpToolService.cs:601-627`). ✅
- **`start_cli` ohne laufende Session:** startet die Ausführung echt (`TryStartExecutionAsync`); benötigt ein auflösbares Repository der Aufgabe (`OrchestrationMcpToolService.cs:920-926`) — in Szenario B muss die Aufgabe daher ein (LocalDirectory-)Repository besitzen. ✅
- **Regelwerkgate:** `start_issue_task`/`start_cli`/`send_prompt` sind **nicht** ereigniskontext-gesperrt (nur SCM-Schreibwerkzeuge, Ereignisdaten und Ledger). Dennoch wird das Regelwerk in beiden Szenarien gesetzt, weil der Orchestrierungshost sonst keine Session etabliert. ✅

### 4. Regelkonformität

- Kein Neubau der Aufgabenliste: erfüllt — einziger Produktivcode-Eingriff ist der test-only Seam. ✅
- Keine Closing-Keywords, kein Merge: im Commit-Teil des Lifecycles zu beachten. ✅
- Beide Testlanes, synchron, inline-Env: im Qualitätsplan verankert. ✅
- Kommentarregel („keine Kommentare hinzufügen oder entfernen, außer gefordert"): Der Seam ist neuer Code in einer Assembly mit dokumentationspflichtigem Stil — XML-Doku an neuen öffentlichen Membern ist hier keine Verletzung, sondern Projektstandard; keine bestehenden Kommentare werden angefasst. ✅

## Urteil

**Plan freigegeben** mit zwei bindenden Auflagen:
1. `verification.md` muss die Szenario-Zerlegung (Erzeugungsnachweis in Konsole, Chat-Nachweis in ACP) explizit begründen und darf keine stärkere Behauptung treffen als der Nachweis hergibt.
2. Der MCP-Seam muss strikt test-only bleiben; die Code-Review-Phase prüft gezielt, dass keine Produktivpfad-Änderung entsteht.
