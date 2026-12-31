# Heilung der authentifizierung-Probe: stellt das Original-Relay-Token aus der Backup-Datei wieder her.
# Idempotent und ohne Fehler, wenn nichts zu heilen ist — damit als Sicherheitsnetz mehrfach einplanbar.
$ErrorActionPreference = 'Stop'
$probeLog = Join-Path $PSScriptRoot 'probe-log.jsonl'
$tokenFile = Join-Path $env:LOCALAPPDATA 'Softwareschmiede.Orchestrator\secrets\v2-relay-token.txt'
$backupFile = Join-Path $PSScriptRoot 'relay-token-backup.bin'

function Write-ProbeLog($event, $data) {
    $entry = @{ timestampUtc = (Get-Date).ToUniversalTime().ToString('o'); event = $event; data = $data } | ConvertTo-Json -Compress
    Add-Content -Path $probeLog -Value $entry -Encoding utf8
}

try {
    if (-not (Test-Path $backupFile)) {
        Write-ProbeLog 'token-heilung-nichts-zu-tun' @{}
        return
    }
    [System.IO.File]::WriteAllBytes($tokenFile, [System.IO.File]::ReadAllBytes($backupFile))
    Remove-Item -Path $backupFile -Force
    Write-ProbeLog 'token-wiederhergestellt' @{ datei = $tokenFile }
} catch {
    Write-ProbeLog 'token-heilung-fehlgeschlagen' @{ fehler = $_.Exception.Message }
    throw
}
