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

# 2. Android SDK (API 36+) y Java
$sdkCandidates = @(
    "C:\Program Files (x86)\Android\android-sdk",
    $env:ANDROID_HOME,
    $env:ANDROID_SDK_ROOT,
    (Join-Path $env:LOCALAPPDATA "Android\Sdk")
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path $_) } | Select-Object -Unique

$androidSdkApi36 = $sdkCandidates | Where-Object { Test-Path (Join-Path $_ "platforms\android-36") } | Select-Object -First 1
if ($androidSdkApi36) {
    Add-Result "Android SDK (API 36)" "PASS" $androidSdkApi36
} elseif ($sdkCandidates) {
    Add-Result "Android SDK (API 36)" "WARN" "Detectado ($($sdkCandidates[0])) pero falta platforms\android-36"
} else {
    Add-Result "Android SDK (API 36)" "FAIL" "No detectado en rutas estandar"
}

$javaHome = if ($env:JAVA_HOME) { $env:JAVA_HOME } else { [Environment]::GetEnvironmentVariable("JAVA_HOME", "User") }
if ($javaHome -and (Test-Path $javaHome)) { Add-Result "Java / JAVA_HOME" "PASS" $javaHome } else { Add-Result "Java / JAVA_HOME" "FAIL" "Falta JAVA_HOME valido" }

# 3. Python 3 + verificador protocol_reference.py
$pyCmd = Get-Command python -ErrorAction SilentlyContinue
if ($pyCmd) {
    $pyVer = (& python --version 2>&1)
    $pyRef = Join-Path $repoRoot "protocol_reference.py"
    if (Test-Path $pyRef) {
        $pyOut = & python $pyRef 2>&1
        if ($LASTEXITCODE -eq 0) {
            Add-Result "Python + protocol_reference" "PASS" "$pyVer - vectores OK"
        } else {
            Add-Result "Python + protocol_reference" "FAIL" "$pyVer - fallo protocol_reference.py (exit $LASTEXITCODE)"
        }
    } else {
        Add-Result "Python" "PASS" "$pyVer"
    }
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

# 5. Pruebas del protocolo BLE (proyecto de consola OutputType=Exe: usar dotnet run, NO dotnet test)
$testsProj = Join-Path $repoRoot "TacomaAlarm.Tests\TacomaAlarm.Tests.csproj"
$testOut = & dotnet run --project $testsProj --nologo 2>&1
if ($LASTEXITCODE -eq 0) {
    $sum = ($testOut | Select-String -Pattern 'OK:' | Select-Object -Last 1)
    Add-Result "Pruebas BLE (dotnet run)" "PASS" ("$sum".Trim())
} else {
    Add-Result "Pruebas BLE (dotnet run)" "FAIL" "Fallo dotnet run TacomaAlarm.Tests (exit $LASTEXITCODE)"
}

# 6. Compilacion Release Android (--no-incremental) + verificacion libxamarin-app.so
if ($SkipAndroidBuild) {
    Add-Result "Build Android Release" "SKIP" "Omitido por parametro -SkipAndroidBuild"
} else {
    $androidProj = Join-Path $repoRoot "TacomaAlarm.Android\TacomaAlarm.Android.csproj"
    Remove-Item (Join-Path $repoRoot "TacomaAlarm.Android\bin\Release"), (Join-Path $repoRoot "TacomaAlarm.Android\obj\Release") -Recurse -Force -ErrorAction SilentlyContinue
    & dotnet build $androidProj -c Release --no-incremental --nologo | Out-Null
    if ($LASTEXITCODE -eq 0) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $signedApk = Get-ChildItem (Join-Path $repoRoot "TacomaAlarm.Android\bin\Release") -Recurse -Filter "*-Signed.apk" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($signedApk) {
            $zip = [System.IO.Compression.ZipFile]::OpenRead($signedApk.FullName)
            $soEntry = $zip.Entries | Where-Object { $_.FullName -like "*lib/arm64-v8a/libxamarin-app.so" } | Select-Object -First 1
            $soBytes = if ($soEntry) { $soEntry.Length } else { 0 }
            $zip.Dispose()
            if ($soBytes -ge 900000) {
                Add-Result "Build Android Release" "PASS" "APK firmado ($([math]::Round($signedApk.Length/1MB, 2)) MB), libxamarin-app.so=$([math]::Round($soBytes/1KB, 0)) KB"
            } else {
                Add-Result "Build Android Release" "FAIL" "libxamarin-app.so truncado o ausente ($soBytes bytes)"
            }
        } else {
            Add-Result "Build Android Release" "WARN" "Compilo OK pero no se encontro *-Signed.apk"
        }
    } else {
        Add-Result "Build Android Release" "FAIL" "Fallo dotnet build Release Android (exit $LASTEXITCODE)"
    }
}

Write-Host "`n==================== RESUMEN FINAL ====================" -ForegroundColor Cyan
$results | Format-Table -AutoSize
$fails = @($results | Where-Object { $_.Estado -eq "FAIL" }).Count
if ($fails -gt 0) { exit 1 }
exit 0
