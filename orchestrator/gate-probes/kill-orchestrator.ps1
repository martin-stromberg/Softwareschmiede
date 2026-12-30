# Gatter-Probe: Prozess-Kill des Orchestrators (haerter Abbruch, kein Graceful Shutdown).
# Erwartung: die Aufgabenplanung startet den Prozess binnen ~1 Minute neu
# (RestartCount/RestartInterval in der Aufgabe SoftwareschmiedeOrchestrator).
$probeLog = Join-Path $PSScriptRoot 'probe-log.jsonl'

function Write-ProbeLog($event, $data) {
    $entry = @{ timestampUtc = (Get-Date).ToUniversalTime().ToString('o'); event = $event; data = $data } | ConvertTo-Json -Compress
    Add-Content -Path $probeLog -Value $entry -Encoding utf8
}

try {
    $prozess = Get-Process Softwareschmiede.Orchestrator -ErrorAction Stop
    $pidVorher = $prozess.Id
    Stop-Process -Id $pidVorher -Force
    Write-ProbeLog 'prozess-kill-ausgefuehrt' @{ pid = $pidVorher; art = 'Stop-Process -Force' }
} catch {
    Write-ProbeLog 'prozess-kill-fehlgeschlagen' @{ fehler = $_.Exception.Message }
    throw
}
