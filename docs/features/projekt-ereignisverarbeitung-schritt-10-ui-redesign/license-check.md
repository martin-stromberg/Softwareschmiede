# Lizenzprüfung der Abhängigkeiten — Schritt 10 (UI-Redesign)

## Ergebnis: Keine neuen Abhängigkeiten — keine Lizenzänderung

Die Umsetzung führt **keinerlei neue NuGet-Pakete, Bibliotheken oder externe Assets** ein:

- `git diff` aller `*.csproj`-Dateien und der `Softwareschmiede.slnx` gegen den Planungsstand
  (265dd56e) zeigt keine Änderung — weder im Implementierungscommit noch im uncommitteten Reststand.
- Die Lokalisierung verwendet ausschließlich Bordmittel von .NET/WPF
  (`System.Resources.ResourceManager`, resx-Satellitenassemblys, `MarkupExtension`).
- Die Timeline-Darstellung verwendet ausschließlich WPF-Standardsteuerelemente und die
  bestehenden Theme-Ressourcen der Anwendung; die Google-Stitch-Entwürfe dienten nur als
  Gestaltungsvorlage, es wurde kein generierter HTML/CSS-Code und kein Stitch-Asset in das
  Produkt übernommen.
- Die in `design/` archivierten Stitch-Screenshots sind Dokumentationsartefakte des
  Entwurfsprozesses und werden nicht zur Laufzeit ausgeliefert; Google-Stitch-Ausgaben sind
  laut Nutzungsbedingungen für die Verwendung in eigenen Produkten freigegeben, hier ohnehin
  nur als Referenz genutzt.

Damit bleibt die Lizenzlage des Projekts unverändert; die bestehende Lizenzdokumentation
bedarf keiner Aktualisierung.

Geprüft am 2026-12-22 durch den Lifecycle-Agenten (Selbstprüfung, dokumentierte Abweichung
ohne separaten Review-Subagenten).
