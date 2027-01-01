# Einstellungen

Die Einstellungsseite bündelt alle systemweiten Konfigurationen der Anwendung. Das zentrale **Plugins-Register** ermöglicht das Aktivieren/Deaktivieren von SCM- und KI-Plugins, die Wahl von Standard-Plugins je Kategorie und deren spezifische Konfiguration. Das Register **„Automatisierung"** steuert in drei auf-/zuklappbaren Panels die zyklischen Automatisierungsfunktionen: „Aufgaben ausführen" (SCM-Ereignisüberwachung mit Überwachungsmodus, Trigger-Keyword und Prompt-Anhängen), „Aufgaben beenden" (Abschlussüberwachung mit Prüfmodus und Wartezeit) und „Prozessabläufe" (Backmerge-Pull-Requests samt Merge-Optionen). Darüber hinaus können Anwender Arbeitsverzeichnisse angeben, das Erscheinungsbild anpassen und im Abschnitt **Updates** das Update-Verhalten (Modus und Update-Pfad mit exklusivem Update-Kanal) festlegen. Der Abschnitt **Datenbank** legt den Speicherort des Datenbestands fest — wahlweise automatisch getrennt je Versionsart oder ein eigener Speicherort, beim Wechsel optional mit Übernahme des bisherigen Datenbestands; die Änderung wird nach einem Neustart wirksam. Alle Einstellungen werden persistent gespeichert und beim nächsten Start automatisch wiederhergestellt.

Ergänzend steuert ein Block in der Fußzeile der Seitenleiste das **automatische Herunterfahren** des Computers nach dem Ende aller laufenden Automatisierungen — mit konfigurierbarer Wartezeit (Countdown), optionalem Erzwingen und Sitzungs-Aktivierung.

## Inhalt

- [Beschreibung](beschreibung.md)
- [Ablauf für Anwender](ablauf-anwender.md)
- [Technischer Ablauf](ablauf-technisch.md)
- [Architektur](architektur.md)
- [Business Rules](business-rules.md)
- [Installation & Konfiguration](installation.md)
- [Datenmodell](datenmodell.md)
- [Remote-Übersicht](remote-uebersicht.md)
- [GitHub-App vollständig einrichten](github-app-einrichten.md)
