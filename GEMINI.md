# GEMINI.md — Contexto Maestro del Proyecto Car Alarm (Tacoma '97)

> Guía rápida para desarrolladores y agentes IA al abrir `C:\Proyectos\Active\Car Alarm`.  
> **Última actualización:** 10 de diciembre de 2026 · **Versión App:** `v1.3.0` (Build `9`) · **Rama:** `master` (`origin` privado en GitHub: `https://github.com/ingluisnavarrop-cpu/Car-Alarm.git`).

---

## 1. Arquitectura del Sistema

**Tacoma '97 (`com.tacoma97.caralarm`)** es una app nativa Android (.NET 10 for Android) y documentación de hardware ESP32 + PCB propia para controlar la alarma **Genius Serie 2B / 4 Botones G24 SE V3** (`370 MHz`) mediante **BLE Legacy Advertising** (encapsulación **XN297 sobre Canal BLE 37**, Manufacturer ID `0xFFF0`).

```text
Car Alarm/
├── TacomaAlarm.sln
├── TacomaAlarm.Core/              # Codificador RF puro (BleProtocolEncoder.cs) - net10.0
├── TacomaAlarm.Tests/             # Pruebas de consola (20/20 vectores BLE + Canal 37, OutputType=Exe) - net10.0
├── TacomaAlarm.Android/           # App Android nativa (net10.0-android, arm64-v8a, tacoma-release.keystore)
├── Hardware/TacomaAlarm-PCB-v1/   # Diseño KiCad 2 capas + BOM/CPL/Gerbers JLCPCB + DISENO_ELECTRICO_V1.md
├── CONTEXTO_PROYECTO.md           # Bitácora técnica completa Fase 1 (cerrada) y Fase 2 (ESP32 pausada)
├── PROTOCOLO_BLE.md               # Ingeniería inversa del protocolo BLE XN297 Canal 37
├── DISENO_ESP32_FASE2.md          # Arquitectura propuesta Fase 2 (NodeMCU ESP-32S V1.1 38 pines)
├── protocol_reference.py          # Referencia ejecutable y verificador Python 3.11
└── GUIA-MIGRACION-NUEVA-PC.md     # Guía paso a paso + scripts de migración
```

---

## 2. Reglas de Trabajo (Golden Rules)

1. **Compilación Release Android SIN incremental (`--no-incremental`):** Antes de generar APKs Release, limpiar `TacomaAlarm.Android\bin\Release` y `TacomaAlarm.Android\obj\Release` y compilar con `--no-incremental`. La compilación incremental en `.NET 10 for Android` puede truncar `lib/arm64-v8a/libxamarin-app.so` provocando cierre al iniciar.
2. **Conservar `tacoma-release.keystore` intacto:** El APK Release se firma con `TacomaAlarm.Android\tacoma-release.keystore` (huella SHA-256 `810B897350B3389ED867BC1A88E8894E3BE2B3DB5C0BCF6538CE687735BCC7E7`). Cambiarlo impide actualizar encima de `TacomaAlarm-v1.3.0.apk`.
3. **Cero secretos en Markdown nuevos:** Los parámetros de firma viven en `TacomaAlarm.Android.csproj`; no replicar contraseñas ni claves en archivos `.md` o scripts.
4. **Protocolo BLE validado por pruebas:** Toda modificación en `BleProtocolEncoder.cs` debe aprobar los vectores exactos de `TacomaAlarm.Tests` (`20/20`) y coincidir bit a bit con `protocol_reference.py`.
5. **Sincronización Git y respaldo de firma:** `.gitignore` excluye `*.keystore`, `*.apk`, `bin/` y `obj/`; conservar siempre `TacomaAlarm.Android\tacoma-release.keystore` idéntico en ambas PCs y aplicar la Regla de Oro Global (`git pull` al iniciar / `git push` al cerrar).

---

## 3. Comandos Clave de Build y Test (PowerShell)

```powershell
# 1. Ejecutar pruebas del protocolo BLE (proyecto de consola, NO usar `dotnet test`)
dotnet run --project TacomaAlarm.Tests\TacomaAlarm.Tests.csproj

# 2. Compilar APK Release limpio (NO incremental)
Remove-Item "TacomaAlarm.Android\bin\Release","TacomaAlarm.Android\obj\Release" -Recurse -Force -ErrorAction SilentlyContinue
dotnet build TacomaAlarm.Android\TacomaAlarm.Android.csproj -c Release --no-incremental

# 3. Verificador Python del protocolo BLE
python protocol_reference.py
```

---

## 4. Guía de Migración y Estado

- **Procedimiento detallado y scripts automatizados:** ver [`GUIA-MIGRACION-NUEVA-PC.md`](./GUIA-MIGRACION-NUEVA-PC.md) y [`scripts/migration/`](./scripts/migration/).
- **Prerrequisitos verificados en esta PC:** `.NET 10 / 11 SDK` (compatible con `net10.0`) + workload `android`, Android SDK con **API 36+** en `C:\Program Files (x86)\Android\android-sdk` (ruta usada por `TacomaAlarm.Android.csproj`; `ANDROID_HOME` en `C:\Android\Sdk` solo tiene API 35), Microsoft OpenJDK 17 (`JAVA_HOME`) y Python 3.11+ (opcional KiCad 10+ para editar `TacomaAlarm-Core-v1.kicad_pcb`).
- **Control de versiones:** repositorio privado activo en GitHub (`origin/master`), con `*.keystore` y `*.apk` excluidos por `.gitignore`.
