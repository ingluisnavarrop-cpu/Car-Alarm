<#
.SYNOPSIS
    Restaura el proyecto Car Alarm verificando SHA-256 de todos los archivos del respaldo.

.EXAMPLE
    .\scripts\migration\2_restaurar_nueva_pc.ps1 -BackupDir "E:\Respaldo_CarAlarm" -TargetDir "C:\Proyectos\Active\Car Alarm"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$BackupDir,

    [string]$TargetDir = ""
)

$ErrorActionPreference = "Stop"

$expectedKeystoreSha = "810B897350B3389ED867BC1A88E8894E3BE2B3DB5C0BCF6538CE687735BCC7E7"
$resolvedBackup = (Resolve-Path $BackupDir).Path
$manifestPath = Join-Path $resolvedBackup "manifest_migracion.json"

if (!(Test-Path $manifestPath)) {
    throw "No se encontro '$manifestPath'."
}

if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
} else {
    $TargetDir = [System.IO.Path]::GetFullPath($TargetDir)
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " 2/3 RESTAURACION CAR ALARM (PC NUEVA)                    " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "Respaldo : $resolvedBackup"
Write-Host "Destino  : $TargetDir"

$manifest = Get-Content -Path $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json

Write-Host "`n1. Verificando hashes SHA-256 en el respaldo ($($manifest.files.Count) archivos)..." -ForegroundColor Yellow
foreach ($entry in $manifest.files) {
    $src = Join-Path $resolvedBackup $entry.backupRelPath
    if (!(Test-Path $src)) {
        throw "Falta archivo en respaldo: '$src'"
    }
    $sha = (Get-FileHash -Path $src -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($sha -ne $entry.sha256.ToUpperInvariant()) {
        throw "CORRUPCION DETECTADA en '$src' ($sha != $($entry.sha256))."
    }
}
Write-Host "   [OK] Integridad del respaldo verificada al 100%." -ForegroundColor Green

Write-Host "`n2. Copiando archivos al directorio destino..." -ForegroundColor Yellow
New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
foreach ($entry in $manifest.files) {
    $src = Join-Path $resolvedBackup $entry.backupRelPath
    $dst = Join-Path $TargetDir $entry.repoRelPath
    New-Item -ItemType Directory -Path (Split-Path -Parent $dst) -Force | Out-Null
    Copy-Item -Path $src -Destination $dst -Force
}

$ksPath = Join-Path $TargetDir "TacomaAlarm.Android\tacoma-release.keystore"
$ksSha = (Get-FileHash -Path $ksPath -Algorithm SHA256).Hash.ToUpperInvariant()
if ($ksSha -ne $expectedKeystoreSha) {
    Write-Warning "tacoma-release.keystore restaurado, pero su SHA-256 ($ksSha) difiere de v1.3.0 ($expectedKeystoreSha)."
} else {
    Write-Host "   [OK] tacoma-release.keystore verificado ($ksSha)." -ForegroundColor Green
}

Write-Host "`nSIGUIENTE PASO:" -ForegroundColor Yellow
Write-Host "  Set-Location `"$TargetDir`"" -ForegroundColor White
Write-Host "  .\scripts\migration\3_verificar_nueva_pc.ps1" -ForegroundColor White
