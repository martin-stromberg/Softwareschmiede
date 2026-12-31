# Übertragungsregister — Schicht-(i)-Integrationsposten

Verbindliches Register gemäß Übertragbarkeitsvertrag V1a (`plan-neuorientierung.md`).
Grundsatz: **Alles, was in der kopflosen Anwendung entsteht, ist Vorbereitung für die
Umsetzung in der Softwareschmiede.** Dieses Register akkumuliert, was wandern muss,
was verworfen wird und was die Integration kostet — damit Schicht (i) mit sichtbarem
Preis entscheidet statt mit einer Überraschung.

Stand: 2026-12-31 (mit Schicht b begonnen)

## Spalten

- **übertragen**: Konzept/Code/Schema wandert in die Softwareschmiede
- **verwerfen**: Übergangsmerkmal der Versuchsanordnung, wird bewusst nicht übertragen
- **offen**: Entscheidung steht noch aus

## Register

| # | Artefakt (Herkunft) | Art | Entscheidung | Begründung / Integrationsvermerk | Aufwand (grob) |
|---|---|---|---|---|---|
| R1 | Durable Zustandsmaschine `session_intents` (beabsichtigt→startend→lebend→beendend→beendet\|fehlgeschlagen) mit korrespondierenden Ausgängen | Konzept + Schema | **übertragen** | Kernkonzept der zuverlässigen Orchestrierung. **Integrationsrisiko: handgeschriebenes rohes SQL statt EF-Core** — die registrierte V1-Abweichung. Bei Übertragung als EF-Entity-Modell neu zu fassen; die Zustandssemantik selbst ist technikneutral | mittel |
| R2 | Startbudget mit exponentiellem Backoff + `start-budget-erschoepft` statt Restart-Loop (`start_budgets`) | Konzept + Schema | **übertragen** | Selbes EF-Verfahrensrisiko wie R1 | klein (mit R1) |
| R3 | Liveness/Stall-Erkennung (`session_liveness`, Ping-Kadenz, Stall-Schwelle ≤8 min, Neustart ≤15 min) | Konzept | **übertragen** | Zeitmaße sind Kalibrierungswerte, keine Kopplung | klein |
| R4 | Waisen-Erkennung beim Prozessstart (offene Absichten gegen Prozesswirklichkeit) | Konzept | **übertragen** | Prozessprüfung ist plattformnah, aber gekapselt | klein |
| R5 | Schlanker kopfloser ACP-Session-Host (Handshake, Ping-Roundtrip, kontrollierter Stop) | Code | **übertragen** | Bewusst ohne WPF-Geäst gebaut — direkte Übernahme als Bibliothek denkbar | klein |
| R6 | ACP-Protokollschicht/JSON-RPC/Prozessfabrik/Secret-Redaktor (Quellübernahme aus WPF-Welt) | Code | **übertragen** | Stammte ursprünglich aus der Softwareschmiede — Rückführung trivial, ggf. sogar Entdoppelung in eine gemeinsame Bibliothek | klein |
| R7 | B3-Isolations-/Integritätsprüfung (Shim-Ablehnung, flüchtige Kopien, Fingerprint-Baseline in `service_state`) | Konzept + Code | **übertragen** | #604-Lektionen, produktiv relevant | klein |
| R8 | Fehlerklassen-Disziplin (netzwerk/authentifizierung/server/fachlich/unbekannt) + Provozierbarkeit jeder Klasse | Konzept | **übertragen** | Bereits in Schicht (a) in der Pull-Kette bewährt | — |
| R9 | Windows-Aufgabenplanung als Prozesswirt + PowerShell-Wächter | Infrastruktur | **verwerfen** | Übergangskrücke der Kopflos-Phase. In der Softwareschmiede entfällt der externe Wirt — die Anwendung ist ihr eigener Prozess. **Aber:** das *Muster* „externe Existenzprüfung statt Vertrauen in Restart-on-failure" ist die übertragbare Lektion (in R3/R4 eingepreist) | — |
| R10 | SQLite-Rohschema `IngestionStore` (SQL-Strings, manuelle Migrationen) | Code | **übertragen nach EF-Umstellung** (entschieden 2026-12-31) | **Registrierte V1-Abweichung.** Optionen: (a) vor Schicht (i) auf EF-Core umstellen — teurer, aber V1-konform und beweist die Übergangsfähigkeit früh; (b) als Integrationsaufgabe akzeptieren — billiger jetzt, aber die Übersetzung passiert ungetestet am Ende. **Empfehlung des Agenten: (a) bei nächster größerer Schema-Erweiterung, spätestens Schicht (c)** — dann ist der Umstieg klein und die Migration selbst wird einmal durchgespielt, bevor sie zählt. **ENTSCHIEDEN (Nutzer, 2026-12-31): Option (a) — Umstellung bei nächster Schema-Erweiterung.** Damit ist die nächste fällige Schema-Änderung zugleich die EF-Core-Migration des Bestands | mittel |
| R11 | Betriebstagebuch (JSONL-Dateien) + Alarmweg über GitHub-Issue | Konzept + Code | **übertragen** (Konzept), **verwerfen** (Dateiformat) | Das Klassifikations-/Eskalationskonzept ist produktiv relevant; das JSONL-Dateiformat ist ein Übergangsmedium — in der Softwareschmiede gehört die Tagebuchfunktion in den EF-Speicher bzw. die UI-Oberflächen (FA-16/17) | mittel |
| R12 | Kanarien-Sonden (End-to-end durch die eigene Verarbeitungskette) | Konzept | **übertragen** | Bewährtes Nachweismuster aus Schicht (a) | klein |
| R13 | Gate-Probes als geplante Aufgaben (Netzwerkblockade, Token-Verfälschung, Prozess-Kill) | Infrastruktur | **verwerfen** (Mechanik), **übertragen** (Provokations-Katalog als Gatter-Methodik) | Die PowerShell-Mechanik ist maschinenspezifisch; der *Katalog der provozierten Ausfallarten* gehört zur dauerhaften Betriebsprüfungs-Methodik | — |
| R14 | Zeittafel-Weckruf-Problem (externe Rückrufe nötig, weil der Agent turn-basiert ist) | Anforderung | **übertragen als Produktspezifikation** | Kein Artefakt, sondern die zentrale neue Erkenntnis: Die Softwareschmiede braucht als Produkt die Fähigkeit, sich selbst durable Weckrufe zu stellen (durable Absicht + Zeitplanung in der Zustandsmaschine) statt auf externe Anstöße angewiesen zu sein. Gehört in den Entwurf der Schichten (d)/(g). **Rollenpräzisierung (Nutzer-Rückfrage 2026-12-31, verbindlich):** Durable Absichten + Zeitplanung sind der Wecker (Daten), der immer aktive Orchestrierer-Host ist der Mechanismus, der ihn klingeln lässt, die ACP/Devin-Session ist das Geweckte — niemals der Wecker. Eine laufende Session darf Wecker *stellen* (durable Absicht mit Zeitpunkt eintragen), das Klingeln liegt allein beim Host — sonst entstünde die endlose Rekursion „wer weckt die weckende Session". **Erweiterung (Nutzer 2026-12-31, verbindlich): Zwei Weckruf-Pfade.** Die Ziel-Session muss beim Klingeln nicht beendet sein — sie kann idle weiterexistieren und auf die nächste Eingabe warten (Langlebigkeit ist die produktive Betriebsform wartender Sessions, genau das beweist die Liveness-Infrastruktur der Schicht b). Pfad 1 (optimal): Die Ziel-Session lebt noch — der Prompt wird in *dieselbe* Session eingespeist, ihr voller Kontext bleibt erhalten. Pfad 2 (Sicherungsnetz): Die Ziel-Session ist tot/beendet/verwaist — eine neue Session wird gestartet (ggf. `session/load`-Wiederanlauf), und die durable Absicht trägt genug Kontext in sich für den fachlichen Anschluss. Konsequenz für die Kontextfrage: Der lebende Session-Kontext ist der Normalfall, der durable Kontext in der Absicht das Sicherungsnetz — nicht umgekehrt. **Korrektur der Session-Konzeption (Nutzer 2026-12-31, verbindlich, ersetzt jede komplexere Variante):** Pro Repository existiert genau **eine** Orchestrierungssession. Durable gespeichert wird die letzte Session-Kennung des Repos. Bei Bedarf (Ereignis, Weckruf, Nutzerimpuls) wird `session/load` mit dieser Kennung versucht; ist die Session nicht mehr verfügbar, wird transparent eine neue gestartet und deren Kennung gespeichert. **Es gibt keine Session-Auswahl und keine Benennung** — die Adresse der Session ist das Repository selbst. Die Weckruf-Pfade vereinfachen sich zu einem einzigen Mechanismus „laden oder neu starten"; Mehr-Sessions-Orchestrierung (Schichten d/g) ändert an diesem Grundsatz pro Repo nichts. | — |

## Pflegeregeln

1. Jede Schicht ergänzt das Register in ihrem Entwurf — ein Artefakt ohne Eintrag gilt
   als nicht übertragbar und muss begründet verworfen sein.
2. Die Gatter-Abnahme jeder Schicht prüft den Register-Stand (Vollständigkeit, keine
   vergessenen Artefakte).
3. Vor Schicht (i) wird das Register zur Integrationsplanung: je Eintrag die konkrete
   Übersetzungsaufgabe.
