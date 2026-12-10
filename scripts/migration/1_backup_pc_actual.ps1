<#
.SYNOPSIS
    Respalda el proyecto Car Alarm (sin repositorio Git) excluyendo bin/obj/.vs/__pycache__
    y genera manifest_migracion.json con verificacion SHA-256.

.EXAMPLE
    .\scripts\migration\1_backup_pc_actual.ps1 -OutputDir "E:\Respaldo_CarAlarm"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutputDir,

    [switch]$Force
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$resolvedOut = [System.IO.Path]::GetFullPath($OutputDir)

$repoPrefix = $repoRoot.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
if ($resolvedOut.Equals($repoRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $resolvedOut.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "SEGURIDAD: OutputDir ('$resolvedOut') no puede estar dentro de '$repoRoot'."
}

$manifestPath = Join-Path $resolvedOut "manifest_migracion.json"
if ((Test-Path $manifestPath) -and (-not $Force)) {
    throw "Ya existe '$manifestPath'. Usa -Force para sobrescribir."
}

$keystoreRel = "TacomaAlarm.Android\tacoma-release.keystore"
if (!(Test-Path (Join-Path $repoRoot $keystoreRel))) {
    throw "Falta archivo critico: '$keystoreRel'."
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " 1/3 RESPALDO CAR ALARM (TACOMA '97)                      " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "Origen  : $repoRoot"
Write-Host "Destino : $resolvedOut"

$projectDest = Join-Path $resolvedOut "project"
New-Item -ItemType Directory -Path $projectDest -Force | Out-Null

# Copiar todos los archivos excluyendo bin, obj, .vs, __pycache__
$excludedRegex = '\\(bin|obj|\.vs|__pycache__)(\\|$)'
$allFiles = Get-ChildItem -Path $repoRoot -Recurse -File | Where-Object {
    $rel = $_.FullName.Substring($repoRoot.Length).TrimStart('\')
    -not ($rel -match $excludedRegex)
}

$entries = New-Object System.Collections.Generic.List[object]
foreach ($f in $allFiles) {
    $rel = $f.FullName.Substring($repoRoot.Length).TrimStart('\')
    $dst = Join-Path $projectDest $rel
    New-Item -ItemType Directory -Path (Split-Path -Parent $dst) -Force | Out-Null
    Copy-Item -Path $f.FullName -Destination $dst -Force

    $sha = (Get-FileHash -Path $dst -Algorithm SHA256).Hash.ToUpperInvariant()
    $entries.Add([ordered]@{
        repoRelPath   = $rel
        backupRelPath = "project\$rel"
        sizeBytes     = [long]$f.Length
        sha256        = $sha
    })
}

# Copiar tambien scripts de restauracion en la raiz del respaldo para bootstrap directo
$scriptsMirror = Join-Path $resolvedOut "scripts\migration"
New-Item -ItemType Directory -Path $scriptsMirror -Force | Out-Null
Copy-Item -Path "$PSScriptRoot\*.ps1" -Destination $scriptsMirror -Force

$manifestObj = [ordered]@{
    schemaVersion = 1
    project       = "Car Alarm (Tacoma '97)"
    createdUtc    = [DateTime]::UtcNow.ToString("o")
    fileCount     = $entries.Count
    files         = $entries
}
$json = $manifestObj | ConvertTo-Json -Depth 6
[System.IO.File]::WriteAllText($manifestPath, $json, (New-Object System.Text.UTF8Encoding($false)))

$ksEntry = $entries | Where-Object { $_.repoRelPath -eq $keystoreRel } | Select-Object -First 1
Write-Host "`nRespaldo completado: $($entries.Count) archivos verificados con SHA-256." -ForegroundColor Green
Write-Host "Keystore SHA256    : $($ksEntry.sha256)" -ForegroundColor Cyan
Write-Host "Manifest           : $manifestPath" -ForegroundColor Cyan
Write-Host "`nSIGUIENTE PASO EN LA PC NUEVA:" -ForegroundColor Yellow
Write-Host "  `"$resolvedOut\scripts\migration\2_restaurar_nueva_pc.ps1`" -BackupDir `"$resolvedOut`" -TargetDir `"C:\Proyectos\Active\Car Alarm`"" -ForegroundColor White
