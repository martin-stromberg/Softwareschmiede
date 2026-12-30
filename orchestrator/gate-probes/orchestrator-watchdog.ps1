# Orchestrator-Waechter: prueft, ob der Orchestrator-Prozess lebt, und startet ihn sonst
# ueber die Aufgabenplanung neu. Unabhaengig von Exit-Codes — reine Existenzpruefung.
# Laeuft als eigene geplante Aufgabe alle 2 Minuten.
$probeLog = Join-Path $PSScriptRoot 'probe-log.jsonl'

function Write-ProbeLog($event, $data) {
    $entry = @{ timestampUtc = (Get-Date).ToUniversalTime().ToString('o'); event = $event; data = $data } | ConvertTo-Json -Compress
    Add-Content -Path $probeLog -Value $entry -Encoding utf8
}

$prozess = Get-Process Softwareschmiede.Orchestrator -ErrorAction SilentlyContinue
if ($prozess) {
    return  # alles gut — nichts zu tun, kein Log-Rauschen
}

$task = Get-ScheduledTask -TaskName 'SoftwareschmiedeOrchestrator' -ErrorAction SilentlyContinue
if (-not $task) {
    Write-ProbeLog 'waechter-fehler' @{ fehler = 'hauptaufgabe nicht gefunden' }
    return
}
if ($task.State -eq 'Running') {
    return  # laeuft laut aufgabenplanung gerade an — nicht doppelt starten
}

try {
    Start-ScheduledTask -TaskName 'SoftwareschmiedeOrchestrator'
    Write-ProbeLog 'waechter-neustart' @{ grund = 'prozess nicht vorhanden' }
} catch {
    Write-ProbeLog 'waechter-neustart-fehlgeschlagen' @{ fehler = $_.Exception.Message }
}
