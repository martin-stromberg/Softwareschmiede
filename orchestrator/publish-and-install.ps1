<#
.SYNOPSIS
    Veröffentlicht den Orchestrator (self-contained single-file win-x64) und richtet den
    Autostart über die Windows-Aufgabenplanung ein (Aufgabe "SoftwareschmiedeOrchestrator",
    Start bei Anmeldung des Nutzers). Idempotent: wiederholtes Ausführen ersetzt die Aufgabe.

.PARAMETER Uninstall
    Entfernt die Aufgabe und beendet einen laufenden veröffentlichten Orchestrator-Prozess.

.EXAMPLE
    pwsh ./publish-and-install.ps1
    pwsh ./publish-and-install.ps1 -Uninstall
#>
param(
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

$TaskName = 'SoftwareschmiedeOrchestrator'
$RepoRoot = Split-Path -Parent $PSScriptRoot
$Project = Join-Path $PSScriptRoot 'Softwareschmiede.Orchestrator\Softwareschmiede.Orchestrator.csproj'
$PublishDir = Join-Path $PSScriptRoot 'publish'
$ExePath = Join-Path $PublishDir 'Softwareschmiede.Orchestrator.exe'

function Stop-OrchestratorProcesses {
    # Nur die veröffentlichte Instanz anhand des Exe-Pfads beenden — niemals andere Prozesse anfassen.
    Get-CimInstance Win32_Process -Filter "Name = 'Softwareschmiede.Orchestrator.exe'" |
        Where-Object { $_.ExecutablePath -eq $ExePath } |
        ForEach-Object {
            Write-Host "Beende laufende veroeffentlichte Instanz (PID $($_.ProcessId)) ..."
            Stop-Process -Id $_.ProcessId -Force
        }
}

if ($Uninstall) {
    Write-Host "Deinstallation: beende Prozess und entferne Aufgabe '$TaskName' ..."
    Stop-OrchestratorProcesses
    $existing = Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    if ($existing) {
        Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
        Write-Host "Aufgabe '$TaskName' entfernt."
    } else {
        Write-Host "Aufgabe '$TaskName' war nicht registriert."
    }
    return
}

# Laufende alte Instanz ZUERST beenden: sie sperrt das Publish-Verzeichnis, in das
# gleich geschrieben wird — die Erstinstallation tarnte diesen Zusammenhang, weil das
# Verzeichnis damals noch leer war (Update-Pfad erstmals am 2026-12-28 real getestet).
Stop-OrchestratorProcesses

Write-Host "Veroeffentliche nach '$PublishDir' (self-contained, single-file, win-x64) ..."
dotnet publish $Project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish fehlgeschlagen (Exit $LASTEXITCODE)." }

if (-not (Test-Path $ExePath)) { throw "Veroeffentlichte exe nicht gefunden: $ExePath" }

Write-Host "Registriere Aufgabe '$TaskName' (Start bei Anmeldung von $env:USERNAME) ..."
$action = New-ScheduledTaskAction -Execute $ExePath -WorkingDirectory $PublishDir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero)
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Limited

# -Force macht die Registrierung idempotent (ersetzt eine vorhandene Aufgabe).
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger `
    -Settings $settings -Principal $principal -Force | Out-Null

Write-Host "Starte Aufgabe '$TaskName' ..."
Start-ScheduledTask -TaskName $TaskName

Start-Sleep -Seconds 3
$running = Get-CimInstance Win32_Process -Filter "Name = 'Softwareschmiede.Orchestrator.exe'" |
    Where-Object { $_.ExecutablePath -eq $ExePath }
if ($running) {
    Write-Host "OK: Orchestrator laeuft (PID $($running.ProcessId -join ', ')), exe: $ExePath"
} else {
    Write-Warning "Orchestrator-Prozess nach Start nicht gefunden — Tagebuch unter %LOCALAPPDATA%\Softwareschmiede.Orchestrator\diary pruefen."
}
Write-Host "Fertig. Status: http://127.0.0.1:4731/status"
