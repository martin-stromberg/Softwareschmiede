# Umsetzungsplan

1. Gemeinsame Client-Bausteine in `Softwareschmiede.Application` schaffen: DTOs, HTTP-Client für `/api/admin/github-apps`, URL-Ableitung aus der Remote-Status-Basis-URL inklusive Unterpfad, benutzerfreundliche Fehlerklassifikation.
2. `GitHubAppAdminService` implementieren, der die gespeicherte Remote-Status-Konfiguration und das Relay-Token aus `AppSettingService`/`ICredentialStore` auflöst; fehlende Konfiguration als geführten Zustand statt technischem Fehler zurückmelden. Beim Speichern wird eine einzelne vorhandene Anbindung aktualisiert, bei mehreren eine namensgleiche Anbindung aktualisiert, sonst neu angelegt.
3. `GitHubAppSetupWizardViewModel` und modalen WPF-Wizard mit zwei geführten Schritten erstellen: Verbindungsvoraussetzung/Erklärung, danach Eingabe von Name, App-ID, Private Key und Webhook Secret. Geheimnisse nur flüchtig halten, nach Erfolg leeren, niemals in AppSettings/CredentialStore schreiben.
4. Wizard über `IDialogService`/`WpfDialogService` aus dem Expander „Remote-Übersicht“ starten. Nach erfolgreicher Übermittlung Status aktualisieren und Erfolg verständlich melden.
5. In den Einstellungen den aggregierten Admin-API-Status abfragen: kein/unvollständiger Datensatz ⇒ Ausrufezeichen und laienverständlicher Hinweis; vollständig ⇒ Hinweis ausblenden. Abfragefehler ebenfalls verständlich, aber nicht als falsche Vollständigkeit darstellen.
6. Tests: Unit-Tests für URL/HTTP-Client/Service und Wizard-ViewModel; vorhandene Remote-Status-E2E-Methode konsolidiert um Wizardstart/Fehlmeldehinweis ohne Server erweitern; echten Produktivclient gegen StatusServer-Testserver integrieren, sodass Übermittlung → SecretStorage/Status vollständig nachgewiesen ist.
7. Dokumentation (`docs/help/`) und README nur punktuell ergänzen; Formatierung, vollständiger Build und vorgeschriebene Testlanes ausführen.

## Offene Punkte

- Keine klärbaren offenen Punkte. Nutzervorbehaltene Scope-/Abnahmefragen werden im Abschlussbericht dokumentiert, nicht eigenständig entschieden.
