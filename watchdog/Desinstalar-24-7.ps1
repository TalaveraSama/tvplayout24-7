# Quita el modo 24/7: elimina la tarea, el acceso de inicio y detiene el vigilante.
# Uso:  powershell -ExecutionPolicy Bypass -File Desinstalar-24-7.ps1

$ErrorActionPreference = 'Continue'
$taskName = 'Playout 24-7'

Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue
Write-Host "Tarea '$taskName' eliminada (si existía)."

$cmd = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup\Playout 24-7.cmd'
if (Test-Path $cmd) {
    Remove-Item $cmd -Force
    Write-Host "Acceso de inicio eliminado."
}

Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -like '*PlayoutWatchdog.ps1*' } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
Write-Host "Vigilante detenido."
Write-Host "Playout seguirá abierto si estaba en ejecución; puedes cerrarlo normalmente."
