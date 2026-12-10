# Guía de Migración a Nueva PC — Car Alarm (Tacoma '97)

> **Objetivo:** Migrar el proyecto completo `Car Alarm` (`TacomaAlarm.sln`, APK Android `.NET 10`, diseñador KiCad/Gerbers y verificador Python) sin perder `tacoma-release.keystore` ni los binarios/documentación de referencia.  
> **Nota:** Este proyecto actualmente **no usa Git**, por lo que el respaldo copia el árbol completo excluyendo `bin/`, `obj/`, `.vs/` y `__pycache__/`.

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

1. **.NET 10 SDK** (`10.0.303` o superior) + workload `android`:
   ```powershell
   dotnet workload install android
   ```
2. **Android SDK** en `C:\Program Files (x86)\Android\android-sdk` (instalado con Visual Studio + carga **.NET MAUI / Android**, con API 36 / `build-tools 36.0.0`).
3. **Microsoft OpenJDK 11 o 17** con variable de entorno `JAVA_HOME` configurada.
4. **Python 3.11+** (para `protocol_reference.py` y utilidades KiCad en `Hardware\TacomaAlarm-PCB-v1\`).
5. **Opcional:** KiCad 8+ si vas a editar `Hardware\TacomaAlarm-PCB-v1\TacomaAlarm-Core-v1.kicad_pcb`.

---

## Verificación Manual y Compilación Release Segura

```powershell
# Verificar huella exacta del keystore de firma (debe ser 810B897350B3389ED867BC1A88E8894E3BE2B3DB5C0BCF6538CE687735BCC7E7)
(Get-FileHash "TacomaAlarm.Android\tacoma-release.keystore" -Algorithm SHA256).Hash

# Pruebas unitarias (20/20 vectores BLE)
dotnet test TacomaAlarm.Tests\TacomaAlarm.Tests.csproj

# Compilación Release limpia SIN incremental (regla crítica anti-truncado libxamarin-app.so)
Remove-Item "TacomaAlarm.Android\bin\Release","TacomaAlarm.Android\obj\Release" -Recurse -Force -ErrorAction SilentlyContinue
dotnet build TacomaAlarm.Android\TacomaAlarm.Android.csproj -c Release --no-incremental
```
