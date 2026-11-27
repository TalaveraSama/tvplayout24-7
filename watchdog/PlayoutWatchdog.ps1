# Playout 24/7 - vigilante de proceso.
# Mantiene Playout.exe en ejecución y reinicia si se cierra o deja de responder.
# Uso manual:  powershell -ExecutionPolicy Bypass -File PlayoutWatchdog.ps1

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
# 1) Junto al watchdog: {app}\Playout.exe (cuando vive en {app}\watchdog)
$exe = Join-Path $root 'Playout.exe'
if (-not (Test-Path $exe)) {
    # 2) Diseño de fuentes: raíz con carpetas publish\ y dist\
    $exe = Join-Path $root 'publish\Playout.exe'
    if (-not (Test-Path $exe)) { $exe = Join-Path $root 'dist\Playout-win-x64\Playout.exe' }
}
$logDir = Join-Path $env:LOCALAPPDATA 'Playout'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir 'watchdog.log'
$stopFile = Join-Path $logDir 'watchdog.stop'

function Write-Log([string]$message) {
    $line = "{0} {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $message
    Add-Content -Path $log -Value $line -Encoding UTF8
}

if (-not (Test-Path $exe)) {
    Write-Log "ERROR: no encuentro Playout.exe en $exe"
    exit 1
}

# Evita instancias duplicadas del vigilante mediante un candado con PID.
$lockFile = Join-Path $logDir 'watchdog.lock'
$lockOwner = Get-Content $lockFile -ErrorAction SilentlyContinue
if ($lockOwner -and (Get-Process -Id $lockOwner -ErrorAction SilentlyContinue)) { exit }
Set-Content -Path $lockFile -Value $PID -Encoding ASCII

# Si el usuario lo desactivó desde la app, no insistir.
if (Test-Path $stopFile) { Remove-Item $stopFile -Force -ErrorAction SilentlyContinue; Remove-Item $lockFile -Force -ErrorAction SilentlyContinue; exit }

Write-Log "watchdog iniciado (exe=$exe)"
$unhealthy = 0
while ($true) {
    if (Test-Path $stopFile) {
        Write-Log 'modo 24-7 desactivado'
        Remove-Item $stopFile -Force -ErrorAction SilentlyContinue
        Remove-Item $lockFile -Force -ErrorAction SilentlyContinue
        exit
    }
    $process = Get-Process Playout -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $process) {
        Write-Log 'sin proceso: reiniciando Playout'
        Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe)
        Start-Sleep -Seconds 12
        continue
    }
    $responding = $true
    try { $responding = $process.Responding } catch { $responding = $false }
    if ($responding) {
        $unhealthy = 0
    } else {
        $unhealthy++
        if ($unhealthy -ge 30) {
            Write-Log 'Playout no responde desde 5 min: reiniciando'
            try { Stop-Process -Id $process.Id -Force } catch { }
            Start-Sleep -Seconds 4
            Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe)
            $unhealthy = 0
            Start-Sleep -Seconds 12
        }
    }
    Start-Sleep -Seconds 10
}
