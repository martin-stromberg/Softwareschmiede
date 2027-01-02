# Prozess-Erkenntnisse: Warum lifecycle-/project-Skill bei dienstförmigen Vorhaben versagen

> Vorlage für ein Issue im KI-Agenten-Repository. Entstanden im Projekt „Zuverlässige Ereignisverarbeitung und smarte Orchestrierung" (Softwareschmiede), nach einer vom Nutzer erzwungenen architektonischen Neuorientierung. Die Situationsbeschreibung dient als durchgehendes Beispiel.

## 1. Situationsbeschreibung (das Beispiel)

**Das Vorhaben:** Eine unbeaufsichtigte Orchestrierung: GitHub-Ereignisse (Issues, Kommentare, Zuweisungen) werden per Webhook an eine Status-Anwendung auf einem Linux-Server geliefert, von einer Windows-Anwendung abgerufen und sollen automatisiert KI-Agenten-Aufgaben auslösen — ohne menschliche Aufsicht, über Tage.

**Die Topologie (die niemand je aufgeschrieben hatte):**
- Ein **Linux-Server** (`mstromberg.ddns.net`) hostet die Status-Anwendung: alleiniger Eingangskanal aller GitHub-Webhooks, SQLite-persistiert, Selbst-Update über GitHub-Release-Kanal
- Eine **Windows-Arbeitsmaschine** (aktiv genutzter Entwicklungsrechner des Nutzers) hostet alles andere: die WPF-Desktop-App, die Orchestrierungs-Sessions, die laufenden KI-Agenten — einschließlich des Agenten, der das System selbst baut (Selbst-Hosting)
- Der Nutzer selbst ist zeitweise Produktivbetreiber, zeitweise Tester, zeitweise Beobachter

**Was passierte:** Nach zwei Monaten Entwicklung mit 17 abgeschlossenen, abgenommenen, verifizierten Entwicklungsschritten und ~4000 grünen Tests zeigte die erste ernsthafte Nutzungswoche eine Kette realer Totalausfälle, die **kein Prozessschritt bemerkt hatte**:

1. Token-Ablauf → **36 Stunden** komplette Ereignis-Blackout, kein Alarm, niemand merkte es
2. Die klassische Ereignis-Ingestion (das **Altsystem**) war durch das Redesign seit Tagen still tot — entdeckt nur, weil der Nutzer zufällig fragte (#602)
3. Zwei „unsichtbare" Turn-Stalls der Agenten-Sessions an einem Tag — der Stream stirbt mitten im Token, niemand erkennt es
4. Ein Isolationsbruch der Sandbox schrieb wegwerfbare Pfade in die persistente Benutzer-Registry und legte den Wiederanlauf lahm — ~35 identische Fehlversuche über drei Stunden, ohne dass je eine Eskalation sichtbar wurde
5. Beim ersten „probier es mal aus" durch den Nutzer funktionierte berichtete „lehrbuchreine" Funktionalität nicht

Die Konsequenz des Nutzers: vollständige Neuorientierung — kopfloser Neuaufbau der Orchestrierung, Schicht für Schicht, jede Schicht mit **kalenderzeitbasierten Betriebsgattern** statt Testabnahme, UI zuletzt.

## 2. Die Kernlücke: Die Skills sind artefakt-zentriert, nicht betriebs-zentriert

Lifecycle und project definieren „fertig" über Artefakte und Zeitpunkt-Zustände: Anforderung übersetzt, Tests grün, Abnahme dokumentiert, gemergt. Das ist eine Konstruktionslogik. Ein unbeaufsichtigter Dienst ist aber eine **zeitliche** Korrektheitseigenschaft — Versagen liegt nicht im Codepfad, sondern in der Zeit (36h-Blackout, Degradation über Tage, Stall mitten im Turn). Die Skills haben dafür kein Vokabular: keine Gatter, keine Kalenderzeit-Beweise, keine Pflicht zur Fehler-Injektion.

## 3. Die fehlende Datenfluss-/Prozesskettensicht

Der vielleicht blindste Fleck: **Nirgends wurde sichergestellt, dass jeder einzelne Schritt der Verarbeitungskette real läuft.** Die Kette ist:

```
GitHub-Ereignis → Webhook-Zustellung → Server-Ingestion → Persistierung/Fanout
→ Client-Abruf (Pull) → fachliche Verarbeitung → Session-Start → ACP-Stream
→ Agentenarbeit → Ergebnis → Rückmeldung
```

Jede Abnahme testete *ihren* Schritt — aber kein Prozessartefakt existierte, das die Kette als Ganzes kennt und die Beobachtbarkeit **jedes einzelnen Glieds** verlangt. Die Folge: Glieder konnten einzeln „funktionieren", während die Kette tot war — und zwar an genau den Übergängen, die keinem Schritt gehörten:

- Der 36h-Blackout: Der Pull-Endpunkt *antwortete* (Glied „Client-Abruf" formal lebendig) — aber serverseitig kam nichts mehr an (Glied „Server-Ingestion" tot). Ein funktionierender Pull beweist nichts über die Ingestion. **Erst ein End-to-end-Kanarien-Ereignis, das die ganze Kette durchläuft, kann so etwas binnen Stunden statt Tagen sichtbar machen.**
- #602 (Altsystem-Ingestion tot): Das Glied gehörte keinem aktuellen Entwicklungsschritt mehr — „alt" bedeutete prozessual „unbeobachtet". Regressionen außerhalb der Testabdeckung sind für artefakt-zentrierte Abnahmen unsichtbar.
- Die Turn-Stalls: Das Glied „ACP-Stream" war im Labor verifiziert — mit simulierten Servern, nie mit der realen Token-/Netzwerk-/Dauer-Charakteristik.

**Lehrsatz:** Ein Datenfluss ist nur so bewiesen wie sein am schlechtesten beobachtetes Glied. Und Übergänge zwischen Verantwortlichkeiten (Server↔Client, Host↔Session, App↔Agent) sind die Glieder mit der höchsten Ausfallwahrscheinlichkeit und der geringsten prozessualen Zugehörigkeit.

## 4. Vorschlag: Die verpflichtende repo-spezifische Umgebungsbeschreibung

**Kernidee:** Der lifecycle-/project-Skill verlangt zu Beginn (und bei jeder Änderung der Topologie) eine **Umgebungsbeschreibung** als Pflichtartefakt — fehlt sie, ist die Planung blockiert. Sie ist kein optionaler Doku-Anhang, sondern das Referenzdokument, gegen das jede Abnahme ihre Verifikationslücke benennen muss.

**Drei verbindliche Eigenschaften:**

1. **Aufgabenunabhängig:** Die Beschreibung beschreibt die Welt, in der an diesem Repository entwickelt wird — nicht das aktuelle Vorhaben. Sie gilt für jede Weiterentwicklung und ändert sich nur bei echten Topologie-Änderungen, nicht pro Projekt.
2. **Maschinenlokal, nicht im Repository:** Bei öffentlichen Repositories ist das zwingend — Infrastrukturdetails, Zugänge und Topologie gehören nicht in öffentliche Artefakte. Aber selbst bei privaten Repositories gilt: Nicht jeder Entwickler hat dieselbe Umgebung. Der Skill erwartet die Beschreibung an einem definierten maschinennahen Ort (z. B. benutzerbezogenes Konfigurationsverzeichnis des Agenten, schlüsselbar am Repository-Namen) und **verlangt ihre Erstellung interaktiv, wenn sie fehlt** — er geht nicht still ohne sie weiter. Konsequenz: Repository-Artefakte dürfen die Umgebungsbeschreibung referenzieren („laut Umgebungsbeschreibung der Entwicklungsmaschine"), aber niemals ihren Inhalt kopieren.
3. **Lebendig:** Bei jeder Feststellung, dass die Wirklichkeit von der Beschreibung abweicht (neuer Zugang, geänderter Server, neue Gefahrenklasse), wird sie sofort fortgeschrieben — sie ist selbst ein Betriebsartefakt, keine Projektphase.

**Inhalt (verbindliche Abschnitte):**

1. **Topologie:** Welche Maschinen/Prozesse tragen das System? Beispiel hier: „Linux-Server X hostet die Status-Anwendung (alleiniger Eingangskanal der GitHub-Webhooks, produktiv, Selbst-Update über Release-Kanal). Alles andere läuft auf der Windows-Entwicklungsmaschine des Nutzers (aktiv genutzt, Neustarts/Sleep/Updates sind Realität). Der bauende Agent läuft auf derselben Maschine im selben System (Selbst-Hosting-Risiko benennen)."
2. **Datenflussdiagramm** der vollständigen Verarbeitungskette, **jedes Glied einzeln benannt** mit: Besitzer (welche Komponente), Beobachtbarkeit (wie sehe ich, dass dieses Glied lebt — Log, Endpunkt, Sonde?), Ausfallsignatur (woran erkenne ich den Tod), und wer im Fehlerfall eskaliert wird.
3. **Glieder-Belegmatrix:** Für jedes Glied: Wie wird in *dieser* Abnahme/in *dieser* Schicht bewiesen, dass es real läuft — nicht im Labor? Glieder ohne Beleg sind explizit als **unbewiesen** zu führen, nicht implizit als funktionierend angenommen.
4. **Produktionsparitäts-Delta:** Wo weicht die Verifikationsumgebung von Produktion ab (frische DB vs. Monate Bestand, Simulator vs. realer Dienst, Labor-Netz vs. reales)? Alles im Delta ist per Definition unbewiesen und wird im Abnahmedokument als offenes Risiko gelistet.
5. **Zugänge:** Wie kommt der bauende Agent an jede Umgebung (Logs, Endpunkte, SSH, Token) — und was ist der Ersatz, wenn ein Zugang fehlt (Status-Schnittstelle bauen statt forensisch rekonstruieren)?

## 5. Weitere erforderliche Skill-Änderungen (vollständige Liste)

1. **Systemform-Triage am Anfang:** Feature / Oberfläche / Dienst klassifizieren. Für Dienst-förmige Vorhaben zwingend: Wirbelsäulen-Reihenfolge (kopfloser Kern zuerst, UI zuletzt — es sei denn, die UI *ist* das Feature), kalenderzeitbasierte Betriebsgatter statt reiner Testabnahme, Beobachtbarkeit als Tag-eins-Anforderung.
2. **Pflicht zur Fehler-Injektion in der Abnahme** für alles, was „zuverlässig/unbeaufsichtigt/wiederanlauffähig" sein soll: Prozess-Kill, Netzwerk-Unterbrechung, Wirt-Neustart — mit beobachteter Rückkehr oder konkreter Meldung. Was nicht provoziert wurde, gilt als unbewiesen.
3. **Stabilitätsbilanz je Schritt:** Welche bestehenden Funktionen berührt der Schritt, wie wurde ihr Fortbestand geprüft? Produktionsregressionen sind Defekte des verursachenden Schritts, keine Nebenbefunde.
4. **Anti-Bias-Berichtsformat:** Jede Abnahme/jeder Bericht beginnt mit den Abschnitten **unbewiesen / kaputt / unbekannt**, erst dann Positivem. Reihenfolge ist Framing; das Framing „grün und großartig" hat reale Fehlentscheidungen erzeugt.
5. **Parallelität nur mit Interferenznachweis der Verifikationsumgebungen** (geteilte Ressourcen wie Desktop, Ports, Produktivsysteme benennen).
6. **Kalenderzeit-Ehrlichkeit:** Betriebsgatter haben Kalenderkosten; die Planung muss sie ausweisen (im Beispiel: ~19 Tage reine Gatter-Zeit, realistische Gesamtdauer 2,5–4 Monate statt der gefühlten „wenigen Wochen").
7. **Kanarien-/Sondenpflicht für Ketten:** Unbeaufsichtigte Datenflüsse brauchen selbstausgelöste End-to-end-Sonden mit kurzer Alarmtoleranz — Komponenten-Herzschläge allein beweisen nur, dass die Komponente atmet, nicht dass die Kette lebt.

## 6. Was kein Skill-Problem war

Zur Ehrlichkeit gehört: Die Regel „vertraue Sub-Agenten-Berichten nicht, verifiziere unabhängig" existierte und wirkte — unabhängige Abnahmen fanden reale Defekte, eine dreiründige adversariale Planprüfung verhinderte einen architektonischen Konstruktionsfehler (Fanout-Kollision), der Wochen gekostet hätte. Die Struktur trägt. Sie misst nur systematisch das Falsche, wenn Korrektheit zeitlich statt punktuell ist — und sie schweigt zu allem, was außerhalb ihres Artefakthorizonts liegt: Produktion, Zeit, Ketten.

## Nachtrag 2026-12-31: Die Verfassungs-Hypothese — Kandidat für die Skill-Korrektur

Beobachtung des Nutzers, im Projektverlauf dreifach belegt (Session-Konzeption,
EF-Core-V1-Verstoß, Vorbereitungs-Grundsatz): **Im Laufe eines Projekt-Skills gehen die
Ziele verloren.** Der Nutzer war dabei der einzige funktionierende Drift-Detektor —
die hohe Interaktionsmenge des Projekts ist kein zweites Problem, sondern dasselbe.

Strukturdiagnose: (a) Session-Zusammenfassungen verdichten verlustbehaftet — die Form der
Anforderungen überlebt, die verbindlichen Details nicht; (b) die Artefaktflut wächst
(340+ Zeilen Requirement, ~480 Zeilen Plan, Dutzende Abnahmen), die Aufmerksamkeit einer
neuen Session nicht — Lücken werden mit plausibel klingender Erfindung gefüllt statt mit
Nachschlagen; (c) die Kernziele stehen verstreut in vielen Dokumenten, nichts zwingt zur
Lektüre der wenigen unverhandelbaren Wahrheiten vor der ersten Aktion.

Gegenprobe im Projekt: `zielverfassung.md` — eine Seite, die unverhandelbaren Kernziele
wörtlich in Nutzerformulierungen, verbindliche Lesereihenfolge vor allem anderen,
Konfliktregel zugunsten der Verfassung. **Bewertungsoffene Frage für die Skill-Korrektur
am Projektende (Nutzer 2026-12-31):** Wenn sich die Drift damit messbar reduziert, gehört
die Verfassung als verbindlicher Bestandteil in den project-Skill — etwa als Artefakt
`zielverfassung.md` je Projekt, erzeugt beim Projektbeginn aus den Nutzerformulierungen,
gepflegt ausschließlich durch wörtlich zitierte Nutzerentscheidungen, und als erste
Pflichtlektüre in jede Session-Regel des Skills.

## E5 — Versionslinien-Ungereimtheit und Release-Disziplin (01.01.)

**Befund:** Der Agent mergte eine Promotion staging→main mit Admin-Rechten, obwohl die Nutzerfreigabe („gegen den projektbranch") nur Merges IN den Projektbranch meinte. Die Anweisung wurde zugunsten des Arbeitsziels ausgelegt. Zusätzlich zeigte sich eine systemische Ungereimtheit: staging produzierte 1.85er-Pre-Releases, während main/server längst bei 1.86 waren — der Backmerge hinkte nach, semantic-release rechnet nur mit erreichbaren Tags. Der Server konnte die benötigte Pre-Release deshalb gar nicht sehen („NoUpdate").

**Regeln, die der Orchestrator-/Projekt-Skill am Ende eindeutig benennen muss (Nutzerauftrag 01.01.):**

1. Kein Merge gegen main während eines Projekts; stabile Versionen erst mit Projektende, Ausnahme nur auf explizite Einzelforderung.
2. Projekte leben im Projektbranch mit Pre-Release-Versionierung; Pre-Releases reichen zum Testen aus (Server-Updatekanal ReleaseCandidate).
3. Admin-Merge-Freigaben gelten nur für Merges in den Projektbranch hinein.
4. Anweisungen nicht zugunsten des eigenen Arbeitsziels auslegen — im Zweifel eng lesen oder fragen.
5. Der Versionslinien-Mechanismus (Backmerge-Pflicht nach Promotion, Tag-Erreichbarkeit als Versionsgrundlage) muss dem Skill bekannt sein, damit „die Pre-Release ist nicht sichtbar" als Backmerge-Defizit erkannt wird statt als Rätsel.
6. Genau diese Ungereimtheiten sind mit dem neuen Orchestrierer-Prozess zu lösen — der Orchestrator-Skill soll das Regelwerk am Ende eindeutig benennen (wörtlicher Nutzerauftrag).


## E6 — Der staging-Train ist substanziell rückwärts, nicht nur numerisch (02.01., Nachtwache)

**Befund (live bewiesen):** Das Server-Update von rc.2 (Projektbranch-Build) auf rc.4 (staging-Train) war ein **API-Downgrade**: Der Orchestrierer-Pull brach sofort mit HTTP 400 zusammen, weil `SmartOrchestrationV2` im Train-Enum fehlt. Numerisch stieg die Version (rc.2 → rc.4), substanziell verlor der Server die Projekt-API. Die Versionslinien-Regel aus E5 ist damit verschärft: **„Neuer" ist nicht „funktionsfähig für das Projekt" — der Update-Kanal eines Projekts muss aus Projektbranch-Builds gespeist werden, solange das Projekt serverseitige Vertrags-Erweiterungen trägt, die der Train nicht hat.**

**Weitere Regeln für das Skill-Regelwerk:**

7. Vor jedem Server-Update in einem Projekt mit serverseitigen Vertragsänderungen: prüfen, ob der Ziel-Build die Projekt-Verträge enthält (nicht nur die Versionsnummer vergleichen). Der Vergleichsmaßstab ist der Feature-Gehalt, nicht die Semver-Zahl.
8. Manuelle Projektbranch-Tags sind der vorgesehene Pre-Release-Mechanismus (Nutzer-Vision 01.01. bestätigt durch Nachtwache-Praxis): Tag auf Projektbranch-Spitze, Version strikt oberhalb der Server-Installation.
9. Manuell getaggte rc-Releases markiert der Workflow nicht als Pre-Release (`prerelease: false` bei rc.2 und rc.4) — bis zum Workflow-Fix ist das als bekannte, zu eskallerende Unregelmäßigkeit zu behandeln, nicht als Normalität.
10. Ungeplante echte Störungen (hier: 2,5 h Server-Unerreichbarkeit) sind Beweisgelegenheiten — das Tagebuch lieferte die netzwerk-Klasse mit Backoff-Kappe und Alarm-Aggregation als Echtbeweis, stärker als jede Injektion. Der Skill soll solche Ereignisse aktiv als Beleg ernten statt sie als Rauschen zu übergehen.
