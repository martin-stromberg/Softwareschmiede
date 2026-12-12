# Vertrags- und Endpunktmuster

- Geteilte Verträge werden in `src/Softwareschmiede.StatusContracts` als einfache serialisierbare DTOs/Records geführt. Versionskonstanten liegen als eigene statische Klasse vor.
- Der StatusServer referenziert diese Assembly bereits in `Softwareschmiede.StatusServer.csproj`; die Softwareschmiede kann sie ebenfalls ohne Serverabhängigkeit referenzieren.
- Minimal-API-Endpunkte werden über `Map...Endpoints`-Erweiterungen registriert.
- Der Relay-Hub extrahiert Bearer-Tokens bzw. `access_token` und delegiert an `RelayTokenValidator`; genau dieses Verfahren wird ohne Identity-Cookie wiederverwendet.
