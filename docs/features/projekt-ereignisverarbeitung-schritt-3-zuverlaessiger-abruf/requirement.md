# Übersetzte Anforderung — Schritt 3: Zuverlässiger Abruf und ehrliche Aktivierung der smarten Orchestrierung

Anforderungstyp: **Feature-Wunsch** (mit Fehlerbehebungsanteil — die clientseitigen Kernmängel des Issues #586)
Quelle: `docs/projects/projekt-ereignisverarbeitung/project-plan.md`, Entwicklungsschritt 3 (verbindlich), Kontext Issue #586 (`docs/projects/projekt-ereignisverarbeitung/kontext/issue-586.txt` + Kommentare)
Erstellt: 2026-12-22, Branch `projekt-ereignisverarbeitung-schritt-3-zuverlaessiger-abruf`

## Ausgangslage / Kernproblem

Die WPF-Anwendung ruft die im Status-Server vorliegenden Ereignismeldungen nicht zuverlässig ab, und der Anwender erfährt nicht wahrheitsgemäß, ob der Abruf funktioniert:

- `ScmSmartWorkOrderPullService.IsTransientCommunicationError` (Zeilen 234–235) behandelt **jede** serverseitige Ablehnung — auch die permanente fail-closed-Ablehnung wegen falsch registrierter Token-Consumer-Art (HTTP 400 `consumerKind passt nicht zur serverseitig registrierten Consumer-Art des Tokens`) — als transienten Fehler und wiederholt sie endlos im 60-Sekunden-Takt.
- Die Aktivierungszertifizierung (`ScmProcessingModeService.ValidateSmartActivationAsync` inkl. Plugin-Kompatibilitätsprobe) prüft die End-to-End-Abholfähigkeit der Pending-Schnittstelle **nirgends** — sie meldet „erfolgreich aktiviert", obwohl der Pull-Kanal strukturell tot sein kann (Zertifizierungslücke, Hauptmangel des Issues #586).
- Der Laufzeitstatus meldet bei Ablehnung nur einen generischen Festtext („nicht erreichbar **oder lehnt ab**"), der die tatsächliche Ursache (Token falsch registriert) und jede Handlungsanleitung unterschlägt.

Schritt 2 ist gemergt: Der Server lehnt permanente Fälle fail-closed mit spezifischen, unterscheidbaren Antworten ab (siehe inventory). Der Client kann die Fehlerklassen daran zuverlässig unterscheiden.

## Akzeptanzkriterien (verbindlich aus dem Projektplan)

- **AK1 — Aktivierungszertifizierung prüft Abholfähigkeit End-to-End:** Die Aktivierung schließt einen realen Probe-Abruf der Pending-Schnittstelle mit deklarierter Consumer-Art `SmartOrchestration` ein. Bei Ablehnung schlägt die Aktivierung fehl oder warnt explizit mit konkretem, behebbarem Befund — niemals „erfolgreich aktiviert" bei funktional totem Pull. Verifikation: lokal.
- **AK2 — Laufzeitstatus unterscheidet Fehlerklassen:** „Server nicht erreichbar" (transient) vs. „Server lehnt dauerhaft ab" (permanent); im Ablehnungsfall konkrete Ursache samt Handlungsanleitung. Verifikation: lokal.
- **AK3 — Eskalierte Behandlung permanenter Ablehnungen:** Permanente Ablehnungen werden nicht endlos im Minutentakt wiederholt; transiente Fehler werden weiterhin automatisch wiederholt. Verifikation: lokal.
- **AK4 — Token-Entscheidungen:** Die im Issue #586 offenen Fragen zu Token-Doppelnutzung (Remote-Status-Push vs. Orchestrierungs-Pull), Koexistenz zweier Tokens, Provisionierung und Umgang mit funktionslosen Bestandsinstallationen sind getroffen, implementiert und dokumentiert. Verifikation: lokal.
- **AK5 — Koexistenz-Nachweis:** Klassischer Remote-Status-Push (Snapshot-Push an den SignalR-Hub) und smarter Orchestrierungs-Pull funktionieren mit der gewählten Token-Lösung gleichzeitig — die ursprüngliche #586-Falle ist geschlossen. Verifikation: lokal + ergänzend extern.
- **AK6 — Externe Verifikation:** Aktivierung und Pull gegen den produktiven Status-Server in der Testinstallation, inkl. Nachstellung des Originalbefunds (Classic-Token) mit nun korrekter, handlungsleitender Fehlermeldung; der Schalter aus Schritt 1 begrenzt die Verarbeitung auf freigegebene Projekte. Verifikation: **extern — nicht Teil dieses Laufs**; Registrierung in `docs/projects/projekt-ereignisverarbeitung/pending-verification.md` (bereits vorhanden, Zeile Schritt 3/AK6 — Aktualisierung des Bezugs auf diesen Schritt).

## Scope-Klärung (Vorab)

- **Verarbeitungseinheit:** Clientseitig (WPF, `src/`). Der Server wird in diesem Schritt **nicht** geändert — Schritt 2 ist gemergt und liefert die benötigte Fehlersemantik.
- **Auslösende Ereignisse:** Aktivierung des smarten Modus (UI/ValidateSmartActivationAsync), periodischer Pull-Takt (60 s), Server-Antworten der Pull-Endpunkte.
- **Abhängigkeiten:** Schritt 1 (per-Projekt-Schalter `Project.SmartOrchestrationEnabled`) ist gemergt und bleibt unverändert wirksam; Schritt 2 (Server) ist gemergt.
- **Nicht-Ziele dieses Schritts:** Server-Änderungen, Bereitstellung/Deployment, externe Verifikation (AK6), UI/UX-Redesign (Schritt 10), Host-/Turn-Überwachung (Schritt 4), NotApplicable-Endverhalten (Schritt 5), die halbfertige UI-Exposition des internen Aktivierungspfads (Mangel 4 des Issues ist nur insoweit betroffen, als der Aktivierungspfad nun die Abholfähigkeit prüft).

## Offene Produktentscheidungen (AK4) — Eskalation vorgesehen

Die vier Teilfragen des AK4 (Token-Doppelnutzung, Koexistenz, Provisionierung, Bestandsinstallationen) sind im Issue #586 ausdrücklich als `[offen]` markiert und im Projektplan nicht vorab entschieden. Die technische Voranalyse (inventory) liefert codeverifizierte Fakten und Optionsbewertung; die **Entscheidung selbst ist eine Produktentscheidung des Anwenders** und wird im Abschlussbericht mit konkreten Optionen eskaliert. Implementiert werden die entscheidungsunabhängigen Teile (AK1–AK3, technischer Koexistenz-Faktennachweis, Handlungsanleitung auf Basis des unter allen Optionen gültigen manuellen Pfads).
