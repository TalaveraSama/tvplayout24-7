# Instala Playout como emisión 24/7 en este usuario de Windows.
# - Crea una tarea programada al iniciar sesión que ejecuta el vigilante.
# - Si la tarea no se puede crear sin permisos, deja un acceso en la carpeta de Inicio.
# Uso:  powershell -ExecutionPolicy Bypass -File Instalar-24-7.ps1

$ErrorActionPreference = 'Continue'
$watchdog = Join-Path $PSScriptRoot 'PlayoutWatchdog.ps1'
$taskName = 'Playout 24-7'
$argument = "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$watchdog`""

if (-not (Test-Path $watchdog)) {
    Write-Host "No encuentro $watchdog" -ForegroundColor Red
    exit 1
}

$registered = $false
try {
    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument $argument
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
        -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero)
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings `
        -Description 'Mantiene Playout en emision 24/7' -Force | Out-Null
    $registered = $true
    Write-Host "Tarea programada '$taskName' creada." -ForegroundColor Green
} catch {
    Write-Host "No se pudo crear la tarea: $($_.Exception.Message)" -ForegroundColor Yellow
}

if (-not $registered) {
    $startup = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup'
    $cmd = Join-Path $startup 'Playout 24-7.cmd'
    "@echo off`r`nstart `"`" /min powershell.exe $argument" | Set-Content -Path $cmd -Encoding ASCII
    Write-Host "Acceso de inicio creado en: $cmd" -ForegroundColor Green
}

# Arranca el vigilante ahora mismo, sin esperar al próximo inicio de sesión.
$already = Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -like '*PlayoutWatchdog.ps1*' }
if (-not $already) {
    Start-Process -FilePath 'powershell.exe' -ArgumentList $argument -WindowStyle Hidden
    Write-Host "Vigilante iniciado." -ForegroundColor Green
} else {
    Write-Host "El vigilante ya estaba en ejecución." -ForegroundColor Green
}

Write-Host ""
Write-Host "Listo. Playout se reiniciará solo si se cierra o deja de responder."
Write-Host "Registro del vigilante: $env:LOCALAPPDATA\Playout\watchdog.log"
Write-Host "Para quitarlo: powershell -ExecutionPolicy Bypass -File Desinstalar-24-7.ps1"
