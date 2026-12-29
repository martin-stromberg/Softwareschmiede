# Registriert die geplanten Gatter-Proben-Aufgaben (Blockade / Heilung / Sicherheitsnetz).
# Einmalig ausfuehren; muss nicht erneut laufen, solange die Aufgaben existieren.
$ErrorActionPreference = 'Stop'
$probeDir = $PSScriptRoot

# bestehende Reste aufraeumen (idempotent)
'SoftwareschmiedeGateProbe-Blockade','SoftwareschmiedeGateProbe-Heilung','SoftwareschmiedeGateProbe-Heilung-Sicherheitsnetz' | ForEach-Object {
    Unregister-ScheduledTask -TaskName $_ -Confirm:$false -ErrorAction SilentlyContinue
}

$heute = Get-Date
$nacht = $heute.Date.AddDays(1)
if ($heute.Hour -lt 1) { $nacht = $heute.Date }
$startBlockade = $nacht.AddHours(1)      # 01:00 lokal
$startHeilung  = $nacht.AddHours(5)      # 05:00 lokal
$startNetz     = $nacht.AddHours(5.5)    # 05:30 lokal

function Register-ProbeTask($name, $skript, $start) {
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$skript`""
    $trigger = New-ScheduledTaskTrigger -Once -At $start
    Register-ScheduledTask -TaskName $name -Action $action -Trigger $trigger -RunLevel Highest -Force | Out-Null
    Write-Output "$name -> $($start.ToString('yyyy-MM-dd HH:mm')) lokal"
}

Register-ProbeTask 'SoftwareschmiedeGateProbe-Blockade' (Join-Path $probeDir 'add-network-blockade.ps1') $startBlockade
Register-ProbeTask 'SoftwareschmiedeGateProbe-Heilung' (Join-Path $probeDir 'remove-network-blockade.ps1') $startHeilung
Register-ProbeTask 'SoftwareschmiedeGateProbe-Heilung-Sicherheitsnetz' (Join-Path $probeDir 'remove-network-blockade.ps1') $startNetz
