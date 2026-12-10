<#
.SYNOPSIS
    Verifica herramientas, keystore, pruebas unitarias y build Release de Car Alarm.

.EXAMPLE
    .\scripts\migration\3_verificar_nueva_pc.ps1
    .\scripts\migration\3_verificar_nueva_pc.ps1 -SkipAndroidBuild
#>
[CmdletBinding()]
param(
    [switch]$SkipAndroidBuild
)

$ErrorActionPreference = "Continue"

$expectedKeystoreSha = "810B897350B3389ED867BC1A88E8894E3BE2B3DB5C0BCF6538CE687735BCC7E7"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$results = New-Object System.Collections.Generic.List[object]

function Add-Result {
    param([string]$Check, [string]$Status, [string]$Detail)
    $results.Add([PSCustomObject]@{ Validacion = $Check; Estado = $Status; Detalle = $Detail })
    $color = switch ($Status) { "PASS" { "Green" } "WARN" { "Yellow" } "SKIP" { "DarkGray" } default { "Red" } }
    Write-Host ("[{0}] {1} - {2}" -f $Status, $Check, $Detail) -ForegroundColor $color
}

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host " 3/3 VERIFICACION POST-MIGRACION CAR ALARM                " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan

# 1. .NET 10 SDK + workload android
$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if ($dotnetCmd) {
    $sdks = (& dotnet --list-sdks 2>$null)
    $hasNet10 = $sdks | Where-Object { $_ -match '^10\.' }
    $workloads = (& dotnet workload list 2>$null) -join "`n"
    $hasAndroid = $workloads -match '(?m)^\s*android\s+'
    if ($hasNet10 -and $hasAndroid) {
        Add-Result ".NET 10 + Android" "PASS" "SDK .NET 10 + workload android OK"
    } elseif (-not $hasNet10) {
        Add-Result ".NET 10 + Android" "FAIL" "Falta .NET 10 SDK requerido por TacomaAlarm"
    } else {
        Add-Result ".NET 10 + Android" "WARN" "Falta workload 'android' (dotnet workload install android)"
    }
} else {
    Add-Result ".NET 10 + Android" "FAIL" "dotnet no encontrado en PATH"
}

# 2. Android SDK y Java
$androidSdk = @($env:ANDROID_HOME, $env:ANDROID_SDK_ROOT, "C:\Program Files (x86)\Android\android-sdk", (Join-Path $env:LOCALAPPDATA "Android\Sdk")) |
    Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path $_) } | Select-Object -First 1
if ($androidSdk) { Add-Result "Android SDK" "PASS" $androidSdk } else { Add-Result "Android SDK" "WARN" "No detectado en rutas estandar" }

$javaHome = if ($env:JAVA_HOME) { $env:JAVA_HOME } else { [Environment]::GetEnvironmentVariable("JAVA_HOME", "User") }
if ($javaHome -and (Test-Path $javaHome)) { Add-Result "Java / JAVA_HOME" "PASS" $javaHome } else { Add-Result "Java / JAVA_HOME" "FAIL" "Falta JAVA_HOME valido" }

# 3. Python 3 (opcional para protocol_reference.py)
$pyCmd = Get-Command python -ErrorAction SilentlyContinue
if ($pyCmd) {
    $pyVer = (& python --version 2>&1)
    Add-Result "Python" "PASS" "$pyVer"
} else {
    Add-Result "Python" "WARN" "python no encontrado (opcional para protocol_reference.py)"
}

# 4. Keystore SHA-256 y Gerbers Hardware
$ksPath = Join-Path $repoRoot "TacomaAlarm.Android\tacoma-release.keystore"
if (Test-Path $ksPath) {
    $sha = (Get-FileHash -Path $ksPath -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($sha -eq $expectedKeystoreSha) {
        Add-Result "tacoma-release.keystore" "PASS" "SHA-256 exacto ($sha)"
    } else {
        Add-Result "tacoma-release.keystore" "FAIL" "SHA-256 distinto ($sha != $expectedKeystoreSha)"
    }
} else {
    Add-Result "tacoma-release.keystore" "FAIL" "Falta TacomaAlarm.Android\tacoma-release.keystore"
}

$gerberPath = Join-Path $repoRoot "Hardware\TacomaAlarm-PCB-v1\JLCPCB_Produccion\TacomaAlarm-Core-v1.1-Gerbers.zip"
if (Test-Path $gerberPath) { Add-Result "Hardware PCB/Gerbers" "PASS" "Carpeta Hardware y Gerbers presentes" } else { Add-Result "Hardware PCB/Gerbers" "WARN" "Falta ZIP Gerbers" }

# 5. Pruebas unitarias
$testsProj = Join-Path $repoRoot "TacomaAlarm.Tests\TacomaAlarm.Tests.csproj"
$testOut = & dotnet test $testsProj --nologo 2>&1
if ($LASTEXITCODE -eq 0) {
    $sum = ($testOut | Select-String -Pattern 'Correctas|Passed!' | Select-Object -Last 1)
    Add-Result "Pruebas Unitarias BLE" "PASS" ("$sum".Trim())
} else {
    Add-Result "Pruebas Unitarias BLE" "FAIL" "Fallo dotnet test (exit $LASTEXITCODE)"
}

# 6. Compilacion Release Android (--no-incremental)
if ($SkipAndroidBuild) {
    Add-Result "Build Android Release" "SKIP" "Omitido por parametro -SkipAndroidBuild"
} else {
    $androidProj = Join-Path $repoRoot "TacomaAlarm.Android\TacomaAlarm.Android.csproj"
    Remove-Item (Join-Path $repoRoot "TacomaAlarm.Android\bin\Release"), (Join-Path $repoRoot "TacomaAlarm.Android\obj\Release") -Recurse -Force -ErrorAction SilentlyContinue
    & dotnet build $androidProj -c Release --no-incremental --nologo | Out-Null
    if ($LASTEXITCODE -eq 0) {
        Add-Result "Build Android Release" "PASS" "Compilado con --no-incremental sin errores"
    } else {
        Add-Result "Build Android Release" "FAIL" "Fallo dotnet build Release Android (exit $LASTEXITCODE)"
    }
}

Write-Host "`n==================== RESUMEN FINAL ====================" -ForegroundColor Cyan
$results | Format-Table -AutoSize
$fails = @($results | Where-Object { $_.Estado -eq "FAIL" }).Count
if ($fails -gt 0) { exit 1 }
exit 0
