# Admin-API

Basisroute `/api/admin/github-apps`, Authorization: `Bearer <Relay-Token>`. Wichtige Endpunkte: GET `/status`, GET `/`, POST `/`, PUT `/{id}`. JSON verwendet camelCase (`name`, `appId`, `privateKey`, `webhookSecret`; Status mit `totalCount`, `completeCount`, `incompleteCount`, `isComplete`, `connections`). Der Wizard implementiert keine Serverlogik und keine Server-Admin-UI.
