# Projektplan-Prüfung: Zuverlässige Ereignisverarbeitung und smarte Orchestrierung

Geprüfte Fassung: `project-plan.md` Stand 2026-12-25 nach der Nachplanung zu den Befunden aus `project-plan-check.1.md`, abgeglichen gegen `requirement.md` einschließlich AK-7-Ergänzungsvermerk und Ergänzungsanforderung vom 2026-12-25, `inventory.md`, `inventory/chat-orchestrierungs-ui.md` sowie den Ausführungsstand in `steps.md`.

## Ergebnis

**Status:** Projektplan vollständig

Die drei Befunde der ersten Prüfrunde sind ausgeräumt: FA-8/AK-7 ist für die Ersatzoberflächen jetzt durch eine ausdrückliche, in Akzeptanzkriterien verankerte Zweiteilung aus Aufgaben-Chat-Designreferenz und Stitch-konsistenter Einbettung abgedeckt (Vorgehensentscheidung 17; Schritt 14 AK 7, Schritt 15 AK 8, Schritt 18 AK 5). Das Verhältnis zum laufenden Schritt 9 ist jetzt explizit entschieden: keine Implementierungsabhängigkeit, aber verpflichtende, dokumentierte Erkenntnis-Zufuhr in den Schritten 13–15 (Vorgehensentscheidung 18). Der Schritt-10-Restumfang ist durch die Dreiteilung „entfällt / läuft weiter / herausgelöst" und die artefaktbezogene Ersetzungsbeschreibung in Schritt 14 ausreichend geschärft. Eine erneute vollständige Sicht auf Abdeckung, Abhängigkeiten, Verifizierbarkeit, Lifecycle-Tauglichkeit und Nicht-Ziele hat keine verbleibende Muss-Lücke ergeben.

## Abgleich Anforderung ↔ Entwicklungsschritte

| Anforderung / Akzeptanzkriterium | Zugeordnete Schritte | Bewertung |
|---|---|---|
| FA-1 / AK-1: zuverlässiger Eingang und Zwischenspeicherung im Status-Server | Schritt 2; Gesamtnachweis in Schritt 9 | vollständig |
| FA-2 / AK-2: zuverlässiger Abruf durch die WPF-Anwendung | Schritt 3; Gesamtnachweis in Schritt 9 | vollständig |
| FA-3 / AK-3: korrekte Projektzuordnung | Schritt 5; Gesamtnachweis in Schritt 9 | vollständig |
| FA-4 / AK-4 und DF-1 bis DF-4: generische Anweisung, Ergänzungsprompt/Skill als Verhaltensquelle | Schritte 6 und 8; Praxisnachweis in Schritt 9 | vollständig |
| FA-5 / AK-5: zusammengefasste Meldung vorliegender Ereignisse | Schritt 7; Gesamtnachweis in Schritt 9 | vollständig |
| FA-6 / AK-6: End-to-End-Nachweis im Sample-Calculator bis PR/Pre-Release | Schritt 9 | vollständig geplant; Ausführung läuft noch |
| FA-7: per-Projekt-Schalter | Schritt 1; kontrollierte Ausführung in Schritt 9 | vollständig |
| FA-8 / AK-7 in der ergänzten Lesart: Stitch-Redesign der verbleibenden und ersetzenden Orchestrierungs-Oberflächen, Endanwender-Abnahme | Schritt 10 im reduzierten Restumfang; Schritte 14, 15 und 16 für Chat-/Warteschlangen-/Audit-Einbettung; Schritt 18 für die Endanwender-Abnahme | vollständig; die nutzerentscheidungsgestützte Ausnahme für die Chat- und Warteschlangeneinträge ist jetzt explizit und kriterienverankert statt stillschweigend |
| FA-9 / AK-8: Event-Behandlungs-Skill im Nutzerinterview | Schritt 8 | vollständig |
| FA-10 + FA-11 / AK-9: aggregierter Orchestrierer-Chat in der Projektansicht, keine tokenweisen Rohfragmente | Schritt 13 (konsolidierte durable Datenquelle und Altdatenaufbereitung), Schritt 14 (Projektchat), Schritt 18 (Endabnahme) | vollständig |
| FA-12 / AK-10: Ereignisausgaben im Projektchat-Gesprächsstrom | Schritt 13 (kuratierte, geheimnisfreie Ereignisdarstellung), Schritt 14 (Anzeige im Gesprächsstrom), Schritt 15 (Sichtbarkeit vor/während der Vorhaltung), Schritt 18 | vollständig |
| FA-13 / AK-11: einheitliche Aufgabenliste und unveränderte Aufgabenfunktionsweise | Schritt 17 (Ist-Verifikation und begrenzter Feinschliff), Schritt 18 | vollständig und plausibel, weil die Bestandsaufnahme die einheitliche Listung bereits als weitgehenden Ist-Zustand ausweist |
| FA-14 / AK-12: Zwischenprompt-Eingabe; bei technisch nötiger Vorhaltung sichtbare, chatartige und einzeln löschbare Prompt-Warteschlange | Schritt 14 (Eingabefeld und FIFO-only-Grundsatz), Schritt 15 (oberhalb positionierte Warteschlange, Zustände, Löschung und Wettlaufbehandlung), Schritt 18 | vollständig; die Pflicht-Warteschlange ist durch die im Inventory bestätigte ACP-Turn-Serialisierung begründet |
| FA-15 / AK-13: sichtbare, chatartige Ereignis-Warteschlange mit Unterscheidung aktuell/anhängig | Schritt 13 (kuratierte Anzeigezeile), Schritt 15 (listenorientierte Pending-/Processing-Abfrage und Darstellung), Schritt 18 | vollständig |
| FA-16 / AK-14: Audit nicht mehr präsent, aber vollständig über das Menü erreichbar | Schritt 16; Schritt 18 | vollständig |
| FA-17 / AK-15: Schritt-10-Timeline entfernt und durch die vorhandene Aufgaben-Chatansicht plus Warteschlange ersetzt; Endanwender-Abnahme | Schritt 14 (Timeline-Entfernung und Chat-Ersatz), Schritt 15 (Warteschlangenbereich), Schritt 18 (sechs-szenarischer Endanwender-Walkthrough) | vollständig |

**Nicht-Ziele:** Kein Verstoß festgestellt. Der Umbau bleibt auf Projektansicht und Orchestrierungs-Oberflächen begrenzt; die Aufgabenansicht wird nicht neu gebaut, sondern in Schritt 17 als funktional unverändert verifiziert; die Audit-Datenerfassung bleibt in Schritt 16 ausdrücklich unverändert; die Mehr-Sessions-Fähigkeit wird nicht implementiert, sondern nur durch erhaltene Sessionbezüge nicht verbaut; die SignalR-Reconnect-Flut bleibt Nicht-Ziel und nur benanntes Nebenrisiko von Schritt 9.

## Abhängigkeitsprüfung

- **Zyklen und Referenzen:** Die Schrittdefinitionen enthalten keine Zyklen. Alle genannten Abhängigkeiten verweisen auf früher nummerierte, existierende Schritte: 13 ← {7, 12}, 14 ← 13, 15 ← {13, 14}, 16 ← 14, 17 ← 6, 18 ← {14, 15, 16, 17}. Die Übersichtstabelle in `project-plan.md` Zeilen 549–575 stimmt mit diesen Schrittdefinitionen überein.
- **Fachliche Begründbarkeit der neuen Kette:** Die Kette ist plausibel: Schritt 13 schafft zuerst die konsolidierte Daten- und Korrelationsgrundlage; Schritt 14 kann darauf die vorhandene Chat-Oberfläche per Adapter wiederverwenden; Schritt 15 baut auf dem Projektchat und der kuratierten Ereignisdarstellung auf; Schritt 16 verlagert die Audit-Präsentation erst, nachdem die neue Projektansichtsstruktur steht; Schritt 17 ist wegen des bereits einheitlichen Aufgabenmodells zulässig parallel; Schritt 18 ist der integrative Endabnahme-Gate.
- **Schritt 9:** Die Nachplanung löst den früheren Widerspruch hinreichend auf. Schritt 9 wird ehrlich als organisatorischer Nachweis-/Erprobungsschritt statt als Implementierungsschritt eingeordnet, und die UI-Schritte warten nicht auf ihn. Zugleich ist die Erkenntnis-Zufuhr in den Schritten 13, 14 und 15 verbindlich dokumentationspflichtig. Das ist folgerichtig, weil Schritt 13 zwar den Persistenzpfad technisch verändert, nicht aber die von Schritt 9 nachzuweisende fachliche Verarbeitungssemantik (Eingang, Abruf, Zuordnung, Batching, Zustellung, Plugin-Ausführung) redefiniert; Regressionen werden zusätzlich über Schritt 13 AK 6 abgesichert.
- **Schritt 10:** Die weiterhin in Schrittdefinition und Übersicht stehende Abhängigkeit 10 ← 9 ist nur noch als historische Sequenzierungsentscheidung zu lesen. Das ist im Plan ausdrücklich erklärt (`project-plan.md` Zeilen 117–119 und 577) und daher kein unentschiedener Widerspruch mehr, wenngleich die Formulierung „formal bleibt, faktisch aufgelöst" modelltechnisch unschön bleibt.
- **Parallele Schritte 15/16:** Schritt 16 hängt nicht von Schritt 15 ab, obwohl sein AK 4 den nach Schritt 15 vorhandenen Warteschlangenbereich berücksichtigt. Wegen der bedingten Formulierung und der Integrationsabnahme in Schritt 18 ist das noch konsistent, erhöht aber den Abstimmungsbedarf bei paralleler Umsetzung.

## Verifizierbarkeitsprüfung

| Schritt | Bewertung |
|---|---|
| 13 | Alle sechs Kriterien sind `[lokal verifizierbar]`: Negativnachweis tokenweiser Fragmente, Korrelations-/Turn-/Sequenzdaten, Live-Fortschreibung, Recovery, geheimnisfreie Ereignisdarstellung, Altdaten-Kompatibilität und Regressionsschutz. Das externe Schritt-9-Geschehen ist zutreffend nur Input-Hinweis, nicht Verifikationsvoraussetzung. |
| 14 | Alle sieben Kriterien sind `[lokal verifizierbar]`, darunter aggregierte Darstellung, Wiederverwendung ohne Parallelimplementierung, Timeline-Entfernung, FIFO-only-Eingabe, Lokalisierung/Theme/Tests, Mehr-Sessions-Festigkeit und die AK-7-Teilabdeckung. |
| 15 | Alle acht Kriterien sind `[lokal verifizierbar]`, einschließlich FIFO-Reihenfolge, Einzel-Löschung, Zustellungs-/Lösch-Wettlauf, Pending-/Processing-Unterscheidung, Geheimnisfreiheit, Lokalisierung/Theme, Batching-Regression und AK-7-Teilabdeckung. |
| 16 | Alle fünf Kriterien sind `[lokal verifizierbar]`, einschließlich Entfernen der Inline-Audit-Liste, Menüaufruf, unveränderte Audit-Inhalte und resx-Abdeckung. |
| 17 | Alle fünf Kriterien sind `[lokal verifizierbar]`; der Verifikations- und Feinschliffansatz ist durch den Inventarbefund gedeckt, wonach orchestrierte Aufgaben bereits reguläre WorkItems ohne Herkunftsfilter sind. |
| 18 | AK 1 ist lokal prüfbar. AK 2–5 sind ausreichend konkrete externe Gates: nutzbare Installation statt Screenshots, dokumentierter Walkthrough mit dem Endanwender, sechs vorgegebene Szenarien, Mängelschleife über die Schritte 13–17 und ausdrückliche Endanwender-Abnahme inklusive AK-7- und AK-15-Beleg. |

**Nachplanungs-Qualität im Einzelnen:**

- **Chat-Designreferenz vs. Stitch-Einbettung:** Die Zweiteilung ist jetzt prüfbar und nicht nur proklamiert. Für die Chat- und Warteschlangeneinträge benennen Schritt 14 AK 7 und Schritt 15 AK 8 konkrete Vergleichsgegenstände (Eintragsarten, Zeitmarken, Tool-/Berechtigungsdarstellung, Bedienmuster) und verlangen einen dokumentierten Abgleich mit der bestehenden Aufgaben-Chat-Oberfläche. Für die Einbettung verlangen dieselben Kriterien Konsistenz mit dem in Schritt 10 abgenommenen Stitch-Redesign-System; Schritt 18 AK 5 macht die Endanwender-Abnahme beider Teilbereiche zum externen Gesamtbeleg. Das ist bei einem UX-/Designkriterium ausreichend konkret, weil die verbindliche Endbewertung ohnehin beim Nutzer liegt.
- **Schritt-9-Einordnung:** Sie ist ehrlich, weil sie den realen Ausführungsstand nicht beschönigt, und folgerichtig, weil sie keine künstliche Implementierungsabhängigkeit erzeugt, aber die Erkenntnisbefüllung der UI-Schritte verbindlich macht.
- **resx-Dreiteilung:** Sie ist ausreichend an Artefakten festgemacht: entfallen sind die timeline-spezifische Listenbildung, das Timeline-Template und die timeline-spezifischen `TranscriptKind*`-/M1–M4-Texte; weiterlaufen die nicht timeline-spezifischen Texte der überlebenden Kacheln und Redesigns; herausgelöst sind Projektchat, Warteschlange und Audit-Menü mit eigenen Lokalisierungskriterien in den Schritten 14–16. Die Zuordnung einzelner vorhandener resx-Schlüssel kann ein Implementierer anhand ihrer Verwendung in den benannten Artefakten eindeutig vornehmen.

## Fehlende oder unvollständige Punkte

Keine festgestellt.

## Hinweise

- Die historische Abhängigkeit 10 ← 9 sollte im Lifecycle nicht erneut als operative Sperre missverstanden werden; maßgeblich ist die ausdrückliche Klarstellung in Vorgehensentscheidung 18 und unter der Übersichtstabelle.
- Das bestehende, nicht chatartige und unterhalb des Eingabefelds liegende `IntermediatePromptList`-Fragment ist im Inventory benannt, in Schritt 15 aber nicht als eigenes Altartefakt erwähnt. Das ist keine Anforderungslücke, weil Schritt 15 den neuen Warteschlangenbereich vollständig beschreibt; im Lifecycle sollte das Fragment dennoch ausdrücklich umgebaut oder entfernt werden, damit keine doppelte Prompt-Warteschlangen-Darstellung entsteht.
- Schritt 13 AK 3 spricht bereits von Lesbarkeit in der Projektansicht, obwohl der eigentliche Projektchat erst in Schritt 14 entsteht. Das ist als Verifikation über die bis dahin vorhandene Anzeige bzw. eine Testintegration interpretierbar und daher nicht widersprüchlich.
- Die nachträglich eingegliederten Schritte 9b und 11 sind real bereits abgeschlossen, obwohl die Übersicht sie formal von Schritt 9 abhängig zeigt. Das betrifft die bestehende Bestandsdokumentation, nicht die neue Kette 13–18; für diese ist die Schritt-9-Problematik durch Vorgehensentscheidung 18 ausdrücklich gelöst.
- Der Plan verweist in der Kopfzeile auf `project-plan-check.md`; die erste Prüfungsfassung liegt als `project-plan-check.1.md` vor. Das ist nur eine redaktionelle Referenzunschärfe ohne Abdeckungswirkung.
