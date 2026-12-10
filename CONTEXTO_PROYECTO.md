# Contexto del Proyecto: Car Alarm (APK Personalizada + ESP32)

> Archivo de continuidad actualizado el 2026-11-27 para retomar el proyecto al abrir `D:\Proyectos\Active\Car Alarm` como espacio de trabajo activo.
> **Estado actual:** Fase 1 (APK Android) **completada y verificada en campo (`v1.3.0`)** · Fase 2 (ESP32 + PCB propia) **en pausa lista para diseño KiCad**.

---

## 1. Objetivo del proyecto

1. **Crear una APK Android personalizada y moderna** para reemplazar a `CarAlarm.apk` (que actualmente no convence en diseño/experiencia), manteniendo compatibilidad 100% con la alarma actual del auto.
2. **Explorar y construir un sistema propio con un ESP32 para el auto**, integrable en la misma APK para convertir el sistema en una solución inteligente y bidireccional.

---

## 2. Espacio de trabajo y archivos actuales

- **Carpeta de trabajo:** `D:\Proyectos\Active\Car Alarm`
- **APK original analizada:** `D:\Proyectos\Active\Car Alarm\CarAlarm.apk` (`2,590,976` bytes)
- **Manual de la alarma instalado en la camioneta:** `D:\Proyectos\Active\Car Alarm\AlarmaSerie2B_4bot_Se_V3.pdf` (Genius Serie 2B / 4 Botones G24 SE V3, 370 MHz, 21 págs.)
- **Especificación técnica del protocolo BLE:** `D:\Proyectos\Active\Car Alarm\PROTOCOLO_BLE.md`
- **Diseño técnico Fase 2 (integración ESP32):** `D:\Proyectos\Active\Car Alarm\DISENO_ESP32_FASE2.md`
- **Referencia ejecutable y verificador Python:** `D:\Proyectos\Active\Car Alarm\protocol_reference.py`
- **Solución .NET 10 for Android (Fase 1):**
  - `TacomaAlarm.sln`
  - `TacomaAlarm.Core` — Codificador RF puro (`BleProtocolEncoder.cs`)
  - `TacomaAlarm.Tests` — Suite unitaria verificada (`20/20` vectores BLE + Canal 37)
  - `TacomaAlarm.Android` — App nativa (`com.tacoma97.caralarm`, `net10.0-android`, `arm64-v8a`)
- **Carpeta de Hardware Fase 2 (PCB Propia):** `D:\Proyectos\Active\Car Alarm\Hardware\TacomaAlarm-PCB-v1\`
  - [`DISENO_ELECTRICO_V1.md`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/DISENO_ELECTRICO_V1.md) — Manual eléctrico completo, diagrama por bloques y guía JLCPCB PCBA / soldadura manual.
  - [`TacomaAlarm-Core-v1.kicad_pro`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/TacomaAlarm-Core-v1.kicad_pro) y [`TacomaAlarm-Core-v1.kicad_pcb`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/TacomaAlarm-Core-v1.kicad_pcb) (`100 × 80 mm`, 2 capas, `NodeMCU ESP-32S V1.1` a `22.86 mm`).
  - [`BOM_JLCPCB.csv`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/BOM_JLCPCB.csv), [`CPL_JLCPCB.csv`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/CPL_JLCPCB.csv), [`TacomaAlarm-Core-v1-layout.svg`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/TacomaAlarm-Core-v1-layout.svg) y [`VERIFICACION_ERC_DRC.txt`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/VERIFICACION_ERC_DRC.txt) (`PASS`).
- **APKs personalizadas compiladas y firmadas:**
  - `D:\Proyectos\Active\Car Alarm\TacomaAlarm-v1.0.apk` (`20,871,159` bytes — primera versión verificada en campo)
  - `D:\Proyectos\Active\Car Alarm\TacomaAlarm-v1.1.apk` (`20,883,447` bytes — `versionCode 2`, estilo NovaDomos + macros G24 SE + Autoinducción opcional `0xE0`)
  - `D:\Proyectos\Active\Car Alarm\TacomaAlarm-v1.1.1.apk` (`20,883,447` bytes — `versionCode 3`, contraste corregido en interruptores `Switch`, secuencia `B1→B2` sin impacto/puertas y aviso de 10 destellos en Buscador)
  - `D:\Proyectos\Active\Car Alarm\TacomaAlarm-v1.3.0.apk` (`versionCode 9`, soporte multi-vehículo con **Perfiles de Vehículos**, generador de **ID RF aleatorio** en *Ajustes*, campo editable de **Año** en la placa grabada, selector rápido en barra superior cuando hay ≥ 2 autos y **guía de emparejamiento de nuevas alarmas BLE compatibles** en *Manual*)

### Contexto confirmado del usuario (2026-11-27)
- **Vehículo principal:** Toyota Tacoma 1997 (color **Verde**, placa **`ES 11839`**, VIN **`4TANL427VZ276252`**, propietario **Luis Navarro**).
- **Alarma instalada:** Genius Serie 2B / 4 Botones G24 SE V3 (`370 MHz`, módulo receptor BLE puente).
- **Funciones cableadas y verificadas en campo:** Seguros eléctricos, corte/desconexión de motor al armar alarma, destello de luces laterales al activar/desactivar, y **Botón 3 (`*`) confirmado como `0x10`** (armado/desarmado silencioso `0x10 → 0x80` / `0x10 → 0x40` funcionando correctamente en pruebas reales).
- **Código de Identidad Telefónico activo (`phone_identity`):** `677C897F03` (mantenido por defecto; ahora soporta perfiles multi-vehículo con generador de ID aleatorio).
- **Teléfono objetivo:** Samsung Galaxy S26 (Android 16 / API 36, `arm64-v8a`).
- **Hardware disponible y especificaciones confirmadas para Fase 2:** [`20261127_151436.jpg`](file:///D:/Proyectos/Active/Car%20Alarm/20261127_151436.jpg) y reverso [`CM261127-170548001.jpg`](file:///D:/Proyectos/Active/Car%20Alarm/CM261127-170548001.jpg) — **`NodeMCU ESP-32S V1.1` de 38 pines** (`ESP-WROOM-32`, USB-C, puente `CP2102`, `AMS1117-3.3`, **ancho entre hileras `22.86 mm` / `0.900"`**). Modalidad confirmada: **PCB híbrida dual** (apta para **PCBA SMD en JLCPCB** con encapsulados grandes `0805`/`SOIC`/`SOP-4` y también **soldable a mano en casa**).
- **Nota crítica de compilación (.NET 10 for Android):** Antes de generar APKs Release finales, limpiar `TacomaAlarm.Android\obj\Release` y `TacomaAlarm.Android\bin\Release` y compilar con `--no-incremental`. La compilación incremental puede truncar `lib/arm64-v8a/libxamarin-app.so` (`746 KB` en vez de `~1.05 MB`) provocando cierre al iniciar.
- **Estrategia:** Fase 1 cerrada en `TacomaAlarm-v1.3.0.apk` (`versionCode 9`, `20,903,927` bytes) con la misma llave de firma `tacoma-release.keystore`; Fase 2 (**ESP32 + PCB propia**) queda pausada y documentada en [`DISENO_ESP32_FASE2.md`](file:///D:/Proyectos/Active/Car%20Alarm/DISENO_ESP32_FASE2.md).

---

## 3. Hallazgos técnicos del análisis preliminar de `CarAlarm.apk`

- **Identidad y compilación:**
  - Paquete: `com.steelmate.appcontrol` (app Steelmate / ZuoDun `com.zdun.appcontrol`, versión `1.1.1`, objetivo Android `8.0.0`).
  - Un solo `classes.dex` (`1,800,812` bytes), código sin ofuscación y sin librerías nativas (`.so`).
- **Permisos y red:**
  - **No solicita permiso `INTERNET`** ni depende de servidores en la nube.
  - Permisos declarados: `BLUETOOTH`, `BLUETOOTH_ADMIN`, `VIBRATE`, `WAKE_LOCK`, almacenamiento (`READ_EXTERNAL_STORAGE`, `WRITE_EXTERNAL_STORAGE`, `MOUNT_UNMOUNT_FILESYSTEMS`).
- **Protocolo de comunicación (ver detalle completo en `PROTOCOLO_BLE.md`):**
  - **100% unidireccional (celular → alarma) mediante BLE Legacy Advertising (`BluetoothLeAdvertiser`)**: la app no usa `BluetoothGatt`, `BluetoothLeScanner` ni `BluetoothSocket`.
  - **Encapsulación XN297 sobre Canal BLE 37:** construye una trama RF compatible con transceptores **XN297/XN297L** (preámbulo `71 0F 55`, dirección de 5 bytes invertida, 5 bytes de `phone_identity` + 1 byte de comando y `CRC16`), aplica *whitening* XN297 (`0x3F`) y pre-*whitening* BLE Canal 37 (`0x25`) sincronizado al offset `15` (`PDU_EXHEADER_LENGTH = 15`), enviando los 16 bytes resultantes bajo el Manufacturer ID **`0xFFF0`** con `setConnectable(true)` (para que Android inserte los 3 bytes de Flags `02 01 06`).
  - **Direcciones RF activas:** `C0 C1 C2 C3 C4` para comandos (`0x80` Lock, `0x40` Unlock, `0x20` Mute, `0x10` Find Car, `0x30` Tailbox, `0x14` Freq, `0x17` Study, `0xE0` Auto, `0xD0` Shake) y `C3 C2 C0 C4 C1` con código `0x00` durante `300 ms` como paquete de fin/reset al soltar (`stopSend()`).
  - **Código muerto descartado:** `AESHelper`, `DataPacket`, `BleHelper.controlCar(...)` y `assets/zuoduncar.key` no participan en la transmisión BLE actual; la alarma no reporta estado de vuelta.
- **Clases clave identificadas:**
  - `com.zdun.appcontrol.bluetooth.BleHelper`: gestión de `BluetoothLeAdvertiser`, `startSend`, `stopSend`, `controlCar`.
  - `com.zdun.appcontrol.util.BLEUtil`: generación del payload RF y codificación (`getRfPayload`, `check_crc16`, `whitening_init`, `whitening_encode`, `whitening_output`, `invert_8`, `invert_16`, `BLE_CHANNEL_INDEX`, `CRC_LENGTH`, `PDU_EXHEADER_LENGTH`, `PREAMBLE_LENGTH`).
  - `com.zdun.appcontrol.util.Constant`: constantes y códigos por defecto (`DEFAULT_LOCK_CODE`, `DEFAULT_UNLOCK_CODE`, `DEFAULT_TAILBOX_CODE`, `DEFAULT_FIND_CAR_CODE`, `DEFAULT_MUTE_CODE`, `DEFAULT_AUTO_CODE`, `DEFAULT_SHAKE_CODE`, `DEFAULT_FREQ_CODE`, `STUDY_CODE`, `KEY_SEND_CODE_DURATION`, `KEY_SEND_CMD_INTERVAL`).
  - `com.zdun.appcontrol.bluetooth.DataPacket`:
    - `Command`: `LOCK`, `UNLOCK`, `OPEN_TAILBOX`, `FIND_CAR`, `START`, `STOP`.
    - Enums residuales de alertas (`WarnningType`: `DOOR_OPEN`, `TRUNK_OPEN`, `SHOCK`, `ENGINE`; `MsgType`; `LockStatus`; `AutoLockFlag`) sin receptor activo en la app.
  - `com.zdun.appcontrol.AppService`, `ControlActivity`, `SettingActivity`: función *shake* (agitar para activar/desactivar), *auto-unlock*, reproducción de audios en `res/raw/`, y menú oculto de códigos en ajustes mediante pulsaciones sobre la versión (`appVerClickCount`).
  - `assets/zuoduncar.key`: archivo Java KeyStore (`\xfe\xed\xfe\xed`) empaquetado dentro de los assets del APK.

---

## 4. Entorno detectado en la PC

- **Herramientas instaladas y verificadas:**
  - `.NET 10 SDK` (`10.0.303`) con workload `android` (`36.1.43`)
  - **Android SDK** ya instalado por Visual Studio en `C:\Program Files (x86)\Android\android-sdk` (`android-36`, `build-tools 36.0.0`, `platform-tools` / `adb`)
  - Python 3.11 (`C:\Users\lnava\AppData\Local\Programs\Python\Python311\python.exe`)
  - JDK 11 (`java` / `javac` / `keytool` en `C:\Program Files\Microsoft\jdk-11.0.31.11-hotspot\bin\`)
  - Node.js y npm (`C:\Program Files\nodejs\`)

---

## 5. Roadmap propuesto

### Fase 1 — Nueva APK personalizada (100% compatible con la alarma actual)
1. [x] Extraer al detalle el bytecode/lógica de `BLEUtil`, `BleHelper`, `Constant` y `DataPacket` para documentar la trama exacta de cada comando BLE (ver `PROTOCOLO_BLE.md` y `protocol_reference.py`).
2. [x] Verificar los códigos reales que usa la alarma en la Toyota Tacoma 1997 y el `phone_identity` actual (`677C897F03`).
3. [x] Reutilizar el **Android SDK** local (`C:\Program Files (x86)\Android\android-sdk`) y construir `TacomaAlarm-v1.0.apk` compatible con Samsung Galaxy S26 / Android 16 (`BLUETOOTH_ADVERTISE`, `BLUETOOTH_CONNECT`, `setConnectable(true)` y cola segura de anuncios).
4. [x] Personalización de interfaz y experiencia (`v1.0.0` a `v1.1.1`):
   - **v1.0.0:** Primera APK nativa funcional en la Tacoma '97 (TacomaHeroView, HoldActionButtonView, Widget, Quick Settings Tile, ShakeMonitorService `0xD0`).
   - **v1.1.0 / v1.1.1 (`versionCode 2` → `3`):**
     - Rediseño visual estilo **NovaDomos** (`#050b18` con halos difusos en `NovaBackgroundView`, barra superior con `.clock-box`, tarjetas translúcidas, badges `.badge-hw` y barra inferior de 4 pestañas: *Control*, *Funciones*, *Manual*, *Ajustes*; tipografías explícitas `sans-serif` / `monospace` para evitar sustitución por fuente del sistema en One UI, e interruptores `Switch` estilizados con `StyleNovaSwitch` en cyan `#38bdf8` / gris pizarra `#334155` para alto contraste en Samsung One UI).
     - Secuenciador `BleTransmitter.SendSequence` + funciones secuenciales Genius G24 SE: Armado/Desarmado Silencioso (`B3→B1` / `B3→B2`), Exclusión de Impacto (`B1→B3`) y Puertas/Capó (`B1→B2`), Doble Pulso Abrir (`B2→B2`), Modo Valet (`B2→B3 3s`), Canal 2 (`B4 · 3s`) y Buscador (`B1` cuando está armada, 10 destellos), con selector de código para Botón 3 (`0x20` vs `0x10`). Nota documentada en UI sobre combinaciones simultáneas (`1+2` Anti-asalto, `3+4` Canal 3) no representables en trama BLE de 1 byte y cierre de seguros sin alarma (solo con Ignición ON o Modo Valet LED fijo en G24 SE).
     - Pestaña *Manual* integrada con diagnóstico LED (7 estados), emergencia con botón Reset/Valet, programación/jumpers J1–J4 y colores de cableado G24 SE.
     - **Proximidad / Autoinducción opcional (`0xE0`, `AutoInductionService`):** emite pulsos periódicos de `500 ms` cada `2/3/5/8 s` (mutuamente excluyente con Agitar `0xD0`), equivalente exacto a `auto_unlock` de `CarAlarm.apk`. Sin lectura RSSI (unidireccional): solo desbloquea/bloquea por cercanía si el módulo receptor instalado soporta `0xE0`.

   - **v1.2.0 – v1.3.0 (`versionCode 4` → `9`):**
     - Nuevo **Control Remoto Interactivo (`KeyFobView`)** ocupando la pantalla completa como vista principal en *Control*, con barra superior minimalista de una sola línea (`CAR ALARM` + reloj) y acceso integrado **`PANEL TACOMA ›`** en la base de la tapa para alternar con la vista clásica (`TacomaHeroView`).
     - **Llave física tipo navaja (*switchblade*) + Tapa blindada corrediza:** al abrir la app la tapa blindada (fibra de carbono twill fina + titanio cepillado grabado a láser con `TOYOTA TACOMA`, `1997 · COLOR VERDE`, placa `ES 11839`, dueño `LUIS NAVARRO` y `VIN 4TANL427VZ276252`) protege los 4 botones neón contra toques accidentales. Al pulsar el botón metálico superior derecho o deslizar la tapa hacia abajo, el espadín metálico rota `0°→180°` con animación de resorte, chasquido metálico real (`BuildMetallicKeyOpen` / `BuildMetallicKeyClose` en `FeedbackHelper`), la tapa se retrae y los botones quedan activos.
     - **4 botones laterales simétricos en el chasis:** Sup. Izq = Indicador/acceso Bluetooth (`BLE`), Sup. Der = Llave navaja/Tapa, Inf. Izq = Autoinducción BLE (`0xE0`, violeta = ON), Inf. Der = Armado Silencioso rápido (`B3→B1`).
     - **Botón 3 (`*`) confirmado y persistente en `0x10`:** Silencio inteligente (`B3→B1/B2`) tanto en el botón 3 del Control Remoto como en el Panel Tacoma y en el Widget (`AlarmActionReceiver`). Pausa entre pasos de macro configurable de `200–2000 ms`.
     - **Soporte multi-vehículo y emparejamiento (`v1.3.0`):** *Perfiles de Vehículos* en *Ajustes* (cada uno con su Identidad RF, año/placa/color/VIN/dueño y mapeo de Botón 3), selector rápido en barra superior cuando hay ≥ 2 autos, generador criptográfico de **ID RF aleatorio** (`Nuevo ID`) y guía de emparejamiento de nuevas alarmas BLE compatibles integrada en *Manual*.

### Fase 2 — Integración con ESP32 (sistema bidireccional inteligente)
Sumar un ESP32 en el vehículo conectado por **BLE GATT bidireccional** con la misma APK (manteniendo o complementando la alarma actual):
- Estado real en vivo de puertas, cajuela, cofre e ignición.
- Lectura del voltaje de batería del auto y temperatura interior.
- Proximidad real por BLE con autenticación cifrada (*challenge-response* anti-replay).
- Sensor de impacto/movimiento con bitácora de eventos y alertas.
- Control de salidas auxiliares por relevadores (luces de bienvenida, seguros, etc.).
- Expansión futura: bus CAN / OBD-II (RPM, temperatura motor, códigos) y/o rastreo GPS + 4G LTE.

#### Reglas de oro de electrónica automotriz para Fase 2
1. **Energía limpia y bajo consumo:** protección contra picos y fluctuaciones (~11 V–14.8 V) con fusible, diodo TVS, regulador Buck confiable y *deep sleep* para no descargar la batería del auto.
2. **Aislamiento eléctrico:** el ESP32 trabaja a `3.3 V`; toda entrada/salida de `12 V` debe aislarse mediante relevadores, MOSFETs u optoacopladores.
3. **Seguridad vial (*fail-safe*):** ninguna falla o reinicio del ESP32 debe poder apagar o interferir con el auto en movimiento.
4. **Seguridad inalámbrica:** autenticación cifrada con *challenge-response* para evitar ataques de repetición (*replay*).

---

## 6. Estado actual y próximos pasos al retomar

1. **Fase 1 (APK Android) — Cerrada en `v1.3.0`:**
   - Última APK estable, firmada y verificada: [`TacomaAlarm-v1.3.0.apk`](file:///D:/Proyectos/Active/Car%20Alarm/TacomaAlarm-v1.3.0.apk) (`20,903,927` bytes, `versionCode 9`, `20/20` pruebas unitarias BLE aprobadas).
   - Si en el futuro se compilan nuevas versiones, mantener siempre limpieza previa de `obj/Release` y `bin/Release` + `--no-incremental`.
2. **Fase 2 (ESP32 + PCB Propia) — Diseño KiCad v1.0 generado:**
   - Paquete completo generado y verificado (`PASS`) en [`Hardware\TacomaAlarm-PCB-v1`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/DISENO_ELECTRICO_V1.md) para tu **`NodeMCU ESP-32S V1.1`** (`38 pines`, `22.86 mm`).
   - Siguiente paso práctico: abrir [`TacomaAlarm-Core-v1.kicad_pcb`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/TacomaAlarm-Core-v1.kicad_pcb) en KiCad 8/9 para completar el rutado fino de señales y exportar Gerbers a JLCPCB (PCBA + THT en casa), y medir con multímetro en la Tacoma la polaridad/corriente de los cables de seguros (`Verde`/`Azul`).
