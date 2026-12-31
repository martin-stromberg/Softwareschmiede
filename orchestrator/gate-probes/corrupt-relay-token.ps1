# Schicht-(b)-Probe: Fehlerklasse 'authentifizierung' gezielt provozieren.
# Verfaelscht das Relay-Token des Orchestrators — der echte Server antwortet ab dann
# mit echten 401/403, die der Pull-Dienst als 'authentifizierung' klassifizieren muss.
# Das Originaltoken wird zur Heilung in einer Begleitdatei sicher abgelegt.
$ErrorActionPreference = 'Stop'
$probeLog = Join-Path $PSScriptRoot 'probe-log.jsonl'
$tokenFile = Join-Path $env:LOCALAPPDATA 'Softwareschmiede.Orchestrator\secrets\v2-relay-token.txt'
$backupFile = Join-Path $PSScriptRoot 'relay-token-backup.bin'

function Write-ProbeLog($event, $data) {
    $entry = @{ timestampUtc = (Get-Date).ToUniversalTime().ToString('o'); event = $event; data = $data } | ConvertTo-Json -Compress
    Add-Content -Path $probeLog -Value $entry -Encoding utf8
}

try {
    if (Test-Path $backupFile) { throw 'Backup-Datei existiert bereits — eine Probe laeuft noch oder wurde nicht geheilt. Abbruch statt doppelter Verfaelschung.' }
    $original = Get-Content -Path $tokenFile -Raw -Encoding utf8
    # Backup als Byte-Datei, damit keine-Encoding-Falle die Heilung gefaerdet
    [System.IO.File]::WriteAllBytes($backupFile, [System.IO.File]::ReadAllBytes($tokenFile))
    $verfaelscht = 'PROBE-UNGULTIG-' + [guid]::NewGuid().ToString('N')
    [System.IO.File]::WriteAllText($tokenFile, $verfaelscht, (New-Object System.Text.UTF8Encoding($false)))
    Write-ProbeLog 'token-verfaelscht' @{ datei = $tokenFile }
} catch {
    Write-ProbeLog 'token-verfaelschung-fehlgeschlagen' @{ fehler = $_.Exception.Message }
    throw
}
