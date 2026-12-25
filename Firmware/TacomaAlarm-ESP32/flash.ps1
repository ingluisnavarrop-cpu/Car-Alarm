param(
    [string]$Port = "COM7",
    [int]$Baud = 460800,
    [switch]$SkipBuild,
    [int]$MonitorSeconds = 6
)

$ErrorActionPreference = "Stop"
$projDir = $PSScriptRoot

if (-not $SkipBuild) {
    Write-Host "[1/3] Compilando firmware TacomaAlarm-ESP32..." -ForegroundColor Cyan
    $env:PYTHONUNBUFFERED = "1"
    pio run -d $projDir
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$coreDir = (pio system info | Select-String "Core Directory").Line -replace "^.*?\s{2,}", ""
$coreDir = $coreDir.Trim()
$esptool = Get-ChildItem "$coreDir\packages\tool-esptool*" -Recurse -Include "esptool.exe","esptool.py" | Select-Object -First 1 -ExpandProperty FullName
$bootApp = Get-ChildItem "$coreDir\packages\framework-arduinoespressif32" -Recurse -Filter "boot_app0.bin" | Select-Object -First 1 -ExpandProperty FullName
$bld = Join-Path $projDir ".pio\build\esp32dev"

Write-Host "[2/3] Flasheando en $Port ($Baud baud)..." -ForegroundColor Cyan
$argsList = @(
    "--chip", "esp32",
    "--port", $Port,
    "--baud", "$Baud",
    "--before", "default-reset",
    "--after", "hard-reset",
    "write-flash", "-z",
    "--flash-mode", "dio",
    "--flash-freq", "40m",
    "--flash-size", "4MB",
    "0x1000", "$bld\bootloader.bin",
    "0x8000", "$bld\partitions.bin",
    "0xe000", "$bootApp",
    "0x10000", "$bld\firmware.bin"
)

if ($esptool -like "*.exe") {
    & $esptool @argsList
} else {
    python $esptool @argsList
}
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($MonitorSeconds -gt 0) {
    Write-Host "[3/3] Monitor serie $Port (${MonitorSeconds}s)..." -ForegroundColor Cyan
    $sp = New-Object System.IO.Ports.SerialPort $Port,115200,None,8,one
    $sp.ReadTimeout = 500
    $sp.DtrEnable = $false
    $sp.RtsEnable = $false
    $sp.Open()
    $end = (Get-Date).AddSeconds($MonitorSeconds)
    while ((Get-Date) -lt $end) {
        try {
            $line = $sp.ReadLine()
            Write-Output $line
        } catch {}
    }
    $sp.Close()
}
