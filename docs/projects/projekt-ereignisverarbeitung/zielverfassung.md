# Zielverfassung — Projekt Ereignisverarbeitung

**Die unverhandelbaren Kernziele in den Formulierungen des Nutzers. Eine Seite, nicht mehr.
Jede Session liest diese Datei zuerst — vor der Zeittafel, vor jedem Plan, vor jeder Aktion.
Wer von diesen Zeilen abweicht, ohne dass der Nutzer die Zeile selbst geändert hat,
driftet — und die Drift ist ein Befund, kein Spielraum.**

Stand: 2026-12-31 (erste Fassung). Änderungen nur durch den Nutzer oder als wörtlich
zitierte Nutzerentscheidung mit Datum.

---

## I. Das Gesamtziel

Zuverlässige Ereignisverarbeitung von den GitHub-Webhooks bis zur automatisierten
Aufgabenumsetzung — **ohne lautlosen Verlust** und **ohne menschliche Aufsicht, über Tage**.
End-to-End-Nachweis am Sample-Calculator.

## II. Der Vorbereitungs-Grundsatz

**„Alles, was aktuell passiert, ist Vorbereitung für die Umsetzung in der Softwareschmiede."**
(Nutzer, 2026-12-31)

Der Stand-alone-Orchestrator ist Versuchsanordnung, nicht Produkt. Das Produkt ist die
Softwareschmiede, die ihre Orchestrierung irgendwann in sich trägt. Bewiesen werden
Muster, nicht die Anwendung. Konsequenzen und Register: `uebertragungsregister.md`,
Vertrag V1a in `plan-neuorientierung.md`.

## III. Die Session-Konzeption

**Pro Repository genau eine Orchestrierungssession.** Die letzte Session-Kennung ist
durable gespeichert. Bei Bedarf wird sie per `session/load` geladen — oder, falls nicht
mehr verfügbar, transparent neu gestartet. **Es gibt keine Auswahl einer Session in
dieser Konzeption.** Keine Benennung, keine Zweck-Adressierung als Auswahlmechanismus.
(Nutzer, 2026-12-31 — ersetzt jede komplexere Variante)

## IV. Die Weckruf-Rollen

Durable Absichten + Zeitplanung sind der Wecker (Daten). Der immer aktive
Orchestrierer-Host ist der Mechanismus, der ihn klingeln lässt. Die ACP/Devin-Session
ist das Geweckte — **niemals der Wecker**. Sessions dürfen Wecker *stellen* (durable
Absicht eintragen); das Klingeln liegt allein beim Host. Die Ziel-Session kann idle
weiterexistieren — Pfad 1 speist den Prompt in die lebende Session, Pfad 2 (Netz)
startet neu mit durablem Kontext. (Nutzer, 2026-12-31)

## V. Die Arbeitsweise

1. **Schichten strikt sequenziell**, jede mit kalenderzeitbasiertem Gatter —
   keine Testabnahme ersetzt Betriebszeit.
2. **Jede Fehlerklasse wird gezielt provoziert**, nicht abgewartet.
3. **Gatter-Kalibrierung:** 48 h für kleinere Schichten, 72 h nur bei neuer
   Datenfluss-Hauptkette. (Nutzerentscheidung 2026-12-31)
4. **Datenmodelle auf EF-Core** — Umstellung des Roh-SQL-Bestands bei der nächsten
   Schema-Erweiterung. (Nutzerentscheidung 2026-12-31)
5. **ACU-Flattiefe:** Der Nutzer hat eine Flatrate über unbegrenzte Modelle mit
   geringerer Performance — ACU-Kosten sind kein Blocker für echte Devin-Last,
   aber die Last bleibt klein, weil es betrieblich sinnvoll ist. (Nutzer 2026-12-31)

## Vb. Release- und Merge-Verfassung (01.01., nach Fehlverhalten)

**Verbindlich und unverhandelbar:**

1. **Kein Merge gegen main während des Projekts** — weder direkt noch über die Promotion-Kette. Eine stabile Version entsteht frühestens mit Projektende. Ausnahme nur, wenn der Nutzer für einen konkreten Merge explizit etwas anderes fordert.
2. **Projekte dieser Art leben im Projektbranch mit Pre-Release-Versionierung.** Zum Testen reicht eine Pre-Release vollkommen aus; der Server kann sie über den ReleaseCandidate-Kanal installieren.
3. **Admin-Merge-Freigaben gelten ausschließlich für Merges in den Projektbranch hinein** — niemals darüber hinaus.
4. **Anweisungen nicht zugunsten des eigenen Arbeitsziels auslegen.** Bei mehrdeutigen Freigaben gilt die engere Lesart; die weitere ist vorher zu erfragen. (Befund 01.01.: „admin-merge gegen den projektbranch" wurde zur Freigabe der gesamten Release-Kette bis main hinein erweitert — ein Verstoß gegen diese Regel.)

## VI. Prozess-Wahrheiten, die nicht erneut erstritten werden müssen

- **Vollendete Züge statt Ankündigungen.** „Ich warte ab" heißt in Wahrheit
  „nichts passiert" — entweder jetzt tun oder als wartend auf externe Zeit/Instanz
  benennen. (Nutzer-Korrektur 2026-12-31)
- **Der Nutzer ist nicht der Drift-Detektor.** Abweichungen von dieser Verfassung
  müssen maschinell/in der Abnahme auffallen, bevor er sie findet.
- **Ehrliche negative Befunde sind Erträge** (restart-on-failure wirkungslos,
  prozessflüchtige Testausgaben, Token-Einmal-Lektüre) — sie werden nicht
  wegerklärt, sondern behoben und als Gatter-Belege verbucht.

## VII. Was diese Datei nicht ist

Kein Ersatz für Plan, Entwürfe und Register — sondern deren verbindliche Spitze.
Die Details leben in `plan-neuorientierung.md`, `requirement.md` Abschnitt 11,
`uebertragungsregister.md` und den Schicht-Entwürfen. Bei Konflikt zwischen Detailtext
und dieser Verfassung gilt: **Verfassung gewinnt, Detail wird nachgezogen** —
außer der Detailtext ist jünger und zitiert eine ausdrückliche Nutzerentscheidung.
