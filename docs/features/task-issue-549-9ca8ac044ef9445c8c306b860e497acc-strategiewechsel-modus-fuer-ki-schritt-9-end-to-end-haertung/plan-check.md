# Planprüfung

Status: **Plan vollständig**

## Prüfung gegen Anforderung

- Recovery-Szenarien: durch Matrix- und fokussierte Testpakete abgedeckt; vorhandene Host-/Pull-Tests werden explizit zugeordnet statt redundant neu erfunden.
- Upgrade-/Mischstände: Wire-/Vertrags-/Consumer-Trennung und Bestandsmigration sind enthalten.
- Retention: alle vier Datenarten mit exakten Fristen enthalten; Neuverarbeitungsschutz ausdrücklich retentionfest durch minimale inhaltsfreie Verarbeitungsmarken.
- Nicht-Ziele: sowohl Session-zu-Session-Verbot als auch Verbot eigener Langzeitkomprimierung sind testbelegt vorgesehen.
- Manuelle Regression: manuelles Beenden/Löschen und kein neues PR-Ablehnen enthalten.
- Dokumentation und Gesamtabnahmematrix sind enthalten.
- Stabile Lane, Integrations-/Servertests, Formatprüfung und FlaUI-Bedingung sind enthalten.

## Testbedarf

- Unit-/Integrationstests für Retention, Marker-Dedup, Server-Retention, Sessiondatenlöschung.
- Repoweite Architekturtests für Nicht-Ziele.
- Reale Ausführung der stabilen Lanes synchron.
- FlaUI-Lauf nur bei eingabefähiger Desktopsitzung; sonst dokumentierter Blocker.

## Hinweis zur Lifecycle-Ausführung

Diese Umgebung stellt dem Lifecycle-Agenten keinen Mechanismus zum Starten frischer Subagenten zur Verfügung. Die inhaltlichen Schritte werden daher im selben Agenten ausgeführt; Reviews werden als eigenständige, nach Implementation erneut gelesene Prüfartefakte dokumentiert. Diese Abweichung wird im Abschlussbericht transparent gemeldet.
