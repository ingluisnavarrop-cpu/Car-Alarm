# Manual de Operación, Seguridad y Mantenimiento — TacomaAlarm ESP32 (Fase 2)

> **Proyecto:** Car Alarm (Toyota Tacoma '97) · **Firmware base:** `v0.3.3` (`NodeMCU ESP-32S V1.1`, 4 MB Flash, particiones OTA dual `app0`/`app1` + `LittleFS`)  
> **App Android:** `TacomaAlarm v1.4.4` (`com.tacoma97.caralarm`) · **Integración hogar:** `NovaDomos_Centralita` (ESP-NOW Canal 1 + HMAC-SHA256)  
> **Regla de seguridad:** Este documento **no contiene llaves ni contraseñas secretas**. La llave HMAC-SHA256 de 64 caracteres hex vive únicamente en la memoria NVS de la ESP32, en tu celular autorizado y en tu archivo local excluido de Git (`CrowSmartAlarm\firmware\include\secrets.h`).

---

## 1. Respaldo Personal Obligatorio (Guardar Fuera de GitHub)

Conserva siempre en un lugar seguro (gestor de contraseñas o memoria USB personal) **estas 2 cosas**:

1. **Tu último instalador Android firmado:** `TacomaAlarm-v1.4.4.apk` (o versión posterior).
2. **Tu llave maestra HMAC-SHA256 (64 caracteres hex):** respaldada localmente en `CrowSmartAlarm\firmware\include\secrets.h` bajo `#define TACOMA_HMAC_KEY_HEX "..."`.

*(La identidad RF de la Tacoma `677C897F03` y la MAC BLE de la ESP32 `20:50:0D:DA:45:FE` ya vienen preconfiguradas por defecto dentro de la APK).*

---

## 2. Cambiar de Teléfono o Autorizar un Segundo Android

**No necesitas sacar la ESP32 del tablero ni reprogramarla.** En el teléfono nuevo:

1. Instala el APK **`TacomaAlarm-v1.4.4.apk`**.
2. Abre la app y ve a la pestaña **`Ajustes`** → tarjeta **`CO-PILOTO ESP32 · BLE GATT (FASE 2)`**.
3. Verifica que la MAC BLE sea `20:50:0D:DA:45:FE`.
4. Copia tu llave HMAC-SHA256 de 64 hex y pulsa **`📋 Pegar llave`** (o pégala manualmente en el campo), luego pulsa **`Guardar ESP32`**.
5. Ve a la pestaña **`Co-Piloto`** y pulsa **Conectar**.
   - El celular nuevo sincroniza automáticamente el *nonce* de sesión y el contador anti-replay con la ESP32.
   - Si **`Strict=ON`** está activo, los 4 relés (`K1–K4`) responderán de inmediato al nuevo teléfono.

---

## 3. Si Pierdes o te Roban el Teléfono (Revocación con `newkey`)

Por seguridad, el comando **`newkey` solo funciona conectado físicamente por cable USB-C** (nadie puede rotar tu llave por Bluetooth ni Wi-Fi).

### Procedimiento de emergencia
1. Conecta la ESP32 por cable **USB-C** a tu PC y abre un Monitor Serie a **`115200 baud`** (puerto `COM7` o el asignado por Windows).
2. Escribe **`newkey`** + `Enter`:
   - La ESP32 genera **256 bits aleatorios por hardware** (`esp_fill_random`), sobrescribe la NVS y **bloquea permanentemente el teléfono perdido/robado**.
3. Escribe **`key`** + `Enter`:
   - Copia los **64 caracteres hex** de la nueva llave.
4. Actualiza la nueva llave en **los 2 destinos**:
   - **En tu celular nuevo:** `TacomaAlarm → Ajustes → Co-Piloto ESP32` → pega la nueva llave → **`Guardar ESP32`**.
   - **En NovaDomos (`NovaDomos_Centralita`):** actualiza `#define TACOMA_HMAC_KEY_HEX "<nueva_llave_64_hex>"` en `CrowSmartAlarm\firmware\include\secrets.h` y sube el firmware por OTA a `192.168.1.210` (si compilas desde tu otra PC, recuerda replicar ese archivo local; ver `Firmware/TacomaAlarm-ESP32/GUIA_SINCRONIZACION_NOVADOMOS_OTRA_PC.txt`).
5. Verifica que **`Strict=ON`** siga activo escribiendo **`s`** + `Enter` (si estuviera en `OFF`, envía **`strict on`**).

---

## 4. Actualización Inalámbrica de Firmware por OTA Wi-Fi (Sin Cable USB-C)

La ESP32 usa **particiones OTA duales (`app0` y `app1` de 1.75 MB cada una)** con *rollback* automático si una actualización llegara corrupta.

### Paso A — Generar el archivo `firmware.bin` en la PC
Desde PowerShell en `C:\Proyectos\Active\Car Alarm\Firmware\TacomaAlarm-ESP32`:

```powershell
pio run
```

El binario listo para subir se genera en:
`Firmware\TacomaAlarm-ESP32\.pio\build\esp32dev\firmware.bin`

### Paso B — Abrir el Portal OTA y subir el binario
1. **Abrir el portal temporal (3 minutos):**
   - **Desde tu celular (sin cables):** en `TacomaAlarm` conectado por BLE (`Co-Piloto`), ve a **`Ajustes`** y pulsa **`Portal OTA (3m)`** (viaja firmado con HMAC-256).
   - **Alternativa por USB-C:** escribe **`ota`** + `Enter` en el Monitor Serie.
2. **Conectarte a la red Wi-Fi temporal de la ESP32** (desde tu PC o desde tu celular):
   - **Red (SSID):** `TacomaAlarm-OTA`
   - **Contraseña:** `Tacoma97-<XXXX>` donde `<XXXX>` son los **4 primeros caracteres de la huella pública** mostrada al consultar `s` (no es la llave secreta; cambia automáticamente si rotas la llave con `newkey`).
   - *En Android:* si aparece el aviso *"Sin acceso a internet"*, elige **Mantener conexión**.
3. **Subir el firmware:**
   - Abre el navegador y entra a **`http://192.168.4.1/`**.
   - Pulsa **Elegir archivo** y selecciona **`firmware.bin`** (si lo haces desde el celular, pásalo primero a la carpeta *Descargas*).
   - Pulsa **`Subir Firmware`** y espera el mensaje **`OTA OK! Reiniciando...`**.
4. **Cierre seguro:**
   - Al terminar, la ESP32 reinicia automáticamente en el slot alterno (`app0` ↔ `app1`) y apaga el Wi-Fi.
   - Si abriste el portal por error y no subes nada, **se cierra automáticamente al cumplirse los 3 minutos** (o de inmediato con `ota off` por serial).

---

## 5. Comandos de Consola USB-C (`115200 baud`)

| Comando | Función |
| :--- | :--- |
| `s` o `status` | Muestra estado general (BLE, RSSI, batería, entradas `IN`, relés `RLY`, huella HMAC, `Strict`, ESP-NOW). |
| `1`, `2`, `3`, `4` | Pulso manual de prueba en relés `K1` (Cerrar), `K2` (Abrir), `K3` (Luces), `K4` (Auxiliar). |
| `log` / `log clear` | Muestra los últimos eventos guardados en `LittleFS` o borra la bitácora. |
| `strict on` / `strict off` | Activa (producción) o desactiva (banco) el rechazo de comandos BLE sin firma HMAC-SHA256. |
| `ota` / `ota off` | Abre (3 min) o cierra de inmediato el portal Wi-Fi `TacomaAlarm-OTA` (`192.168.4.1`). |
| `key` / `newkey` | Muestra la llave HMAC actual o genera una llave nueva (revoca celulares anteriores). |
| `selftest` | Ejecuta autoprueba criptográfica RFC 4231 + Anti-Replay. |
| `m AA:BB:CC:DD:EE:FF` | Guarda la MAC Wi-Fi de `NovaDomos_Centralita` en NVS. |
| `c <1..13>` | Guarda el canal Wi-Fi de `NovaDomos_Centralita` para ESP-NOW (actualmente Canal `1`). |
| `t` / `arrive` | Envía paquete de prueba `test_ping` o aviso manual `Llegando a casa` a NovaDomos. |

---

## 6. Estado Validado en Laboratorio y Notas de Montaje PCB

### Validaciones completadas en protoboard (`v0.3.3`)
- **Salidas de potencia (`K1–K4`):** 4 relés reales `SRD-05VDC-SL-C` accionados vía BLE GATT desde Galaxy S26 con **`Strict=ON` (HMAC-SHA256 + Anti-Replay)**.
- **Entrada Sirena (`P33`):** Disparo en vivo → ESP-NOW Canal 1 → `NovaDomos_Centralita` → HiveMQ TLS → Azure → Notificación Push Crítica + Defensa Perimetral (sin tocar la sirena física Crow Runner de la casa).
- **Entradas de estado (`SVN` Ignición, `P34` Puertas, `P35` Cofre, `P32` Armada):** Las 4 entradas estabilizadas con *pull-up* `10 kΩ` (`IN=0x00` en reposo) y sincronizadas al instante y en silencio hacia `TacomaAlarm` (BLE) y `NovaDomos → Tacoma` (ESP-NOW).
- **Actualización OTA Wi-Fi real (`192.168.4.1`):** Apertura remota por BLE firmado y carga real de `firmware.bin` (`v0.3.2` → `v0.3.3`) desde el celular con reinicio automático sin cable USB-C verificada.

### Notas importantes para montaje de la PCB (`TacomaAlarm-Core-v1`)
1. **Entradas `SVN (P39)` Ignición, `P34` Puertas y `P35` Cofre:** en el ESP32 son pines *solo entrada* sin *pull-up* interno; en protoboard flotan como `ON/ABIERTA`, pero en la PCB final ya llevan sus resistencias externas de `10 kΩ` a `3V3` junto a los optoacopladores `EL357N`.
2. **Pines `SD0–SD3` (Memoria Flash interna):** nunca conectar nada a estos pines (en protoboard, el pin `[17] SD3` está justo al lado de `[18] GND` y aterrizarlo bloquea el arranque). En la PCB final quedan totalmente aislados.
3. **Expansión futura lista en PCB:** `J_I2C` (`P21/P22`, Plug & Play automático para `BME280`/`MPU6050`), `J_4G` (`P4/P13`, módem 4G+GPS o receptor GPS NMEA `9600 bps`) y `J_OBD` (`P16/P17`).
