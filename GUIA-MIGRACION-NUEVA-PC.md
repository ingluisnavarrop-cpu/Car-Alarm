# Guía de Migración a Nueva PC — Car Alarm (Tacoma '97)

> **Objetivo:** Migrar o configurar el proyecto completo `Car Alarm` (`TacomaAlarm.sln`, APK Android `.NET 10`, diseño KiCad/Gerbers y verificador Python) sin perder `tacoma-release.keystore` ni los binarios/documentación de referencia.  
> **Control de versiones:** El proyecto usa Git en un repositorio privado (`origin/master`). `.gitignore` excluye `*.keystore`, `*.apk`, `bin/` y `obj/`, por lo que al clonar en otra PC debes copiar manualmente `TacomaAlarm.Android\tacoma-release.keystore` (y opcionalmente los APKs de referencia). Los scripts de respaldo siguen disponibles para copias offline completas.

---

## Modo Automatizado Recomendado (3 scripts listos)

1. **En la PC ACTUAL** (respalda el proyecto completo fuera del árbol y genera `manifest_migracion.json` con hashes `SHA-256`):
   ```powershell
   .\scripts\migration\1_backup_pc_actual.ps1 -OutputDir "E:\Respaldo_CarAlarm"
   ```
2. **En la PC NUEVA** (tras instalar `.NET 10 SDK`, workload `android`, Android SDK, JDK y Python 3):
   ```powershell
   E:\Respaldo_CarAlarm\scripts\migration\2_restaurar_nueva_pc.ps1 -BackupDir "E:\Respaldo_CarAlarm" -TargetDir "C:\Proyectos\Active\Car Alarm"
   ```
   *(También puedes copiar el código por tu cuenta y correr `.\scripts\migration\2_restaurar_nueva_pc.ps1 -BackupDir "E:\Respaldo_CarAlarm"` desde la carpeta destino).*
3. **Verificar todo automáticamente (Smoke Test):**
   ```powershell
   .\scripts\migration\3_verificar_nueva_pc.ps1
   ```

---

## Prerrequisitos en la PC Nueva

1. **.NET 10 SDK** (`10.0.303` o superior / compatible como `.NET 11`) + workload `android`:
   ```powershell
   dotnet workload install android
   ```
2. **Android SDK con API 36+** en `C:\Program Files (x86)\Android\android-sdk` (ruta por defecto en `TacomaAlarm.Android.csproj`, instalada con Visual Studio + carga **.NET MAUI / Android**).
3. **Microsoft OpenJDK 17** con variable de entorno `JAVA_HOME` configurada.
4. **Python 3.11+** (para `protocol_reference.py` y utilidades KiCad en `Hardware\TacomaAlarm-PCB-v1\`).
5. **Opcional:** KiCad 10+ si vas a editar `Hardware\TacomaAlarm-PCB-v1\TacomaAlarm-Core-v1.kicad_pcb`.

---

## Verificación Manual y Compilación Release Segura

```powershell
# Verificar huella exacta del keystore de firma (debe ser 810B897350B3389ED867BC1A88E8894E3BE2B3DB5C0BCF6538CE687735BCC7E7)
(Get-FileHash "TacomaAlarm.Android\tacoma-release.keystore" -Algorithm SHA256).Hash

# Pruebas del protocolo BLE (proyecto de consola: usar dotnet run, NO dotnet test)
dotnet run --project TacomaAlarm.Tests\TacomaAlarm.Tests.csproj

# Verificador Python del protocolo BLE
python protocol_reference.py

# Compilación Release limpia SIN incremental (regla crítica anti-truncado libxamarin-app.so)
Remove-Item "TacomaAlarm.Android\bin\Release","TacomaAlarm.Android\obj\Release" -Recurse -Force -ErrorAction SilentlyContinue
dotnet build TacomaAlarm.Android\TacomaAlarm.Android.csproj -c Release --no-incremental
```
