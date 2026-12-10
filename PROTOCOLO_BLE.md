# Especificación Técnica del Protocolo BLE: `CarAlarm.apk`

> Documentación completa extraída del bytecode Dalvik (`classes.dex`) de [`CarAlarm.apk`](file:///d:/Proyectos/Active/Car%20Alarm/CarAlarm.apk) (`com.steelmate.appcontrol` / `com.zdun.appcontrol`, versión `1.1.1`, `targetSdkVersion 26`).

---

## 1. Resumen Arquitectónico (XN297 sobre BLE Canal 37)

- **Comunicación 100% unidireccional (teléfono → alarma):** la app utiliza exclusivamente [`BluetoothLeAdvertiser.startAdvertising`](https://developer.android.com/reference/android/bluetooth/le/BluetoothLeAdvertiser). No implementa `BluetoothGatt`, `BluetoothLeScanner`, `BluetoothSocket` ni solicita permiso `INTERNET` en `AndroidManifest.xml`.
- **Técnica RF real (emulación de transceptor XN297 en 2402 MHz):**
  - El módulo receptor instalado en la alarma del auto es un transceptor RF de **2.4 GHz compatible con XN297 / XN297L** sintonizado en **2402 MHz** (que coincide físicamente con el **Canal de Anuncio BLE 37**, modulación GFSK a 1 Mbps).
  - La app construye una trama completa estilo XN297 (preámbulo `71 0F 55`, dirección de 5 bytes invertida, payload de 6 bytes y `CRC16`), le aplica el blanqueo (*whitening*) propio del XN297 con semilla `63` (`0x3F`), y luego le aplica **pre-blanqueo** (*pre-whitening*) con la semilla del **Canal BLE 37** (`37` / `0x25`) sincronizado a partir del **offset de byte 15** de la PDU `ADV_IND`.
  - Este bloque resultante de **16 bytes** se inserta como *Manufacturer Specific Data* con Company ID `0xFFF0` (`65520`).
  - Cuando el controlador Bluetooth del teléfono transmite esa PDU por el Canal BLE 37, el hardware de radio BLE aplica su blanqueo estándar de Canal 37 sobre toda la trama; como XOR es involutivo ($A \oplus W_{37} \oplus W_{37} = A$), **la radio del teléfono cancela el pre-blanqueo a partir del byte 15 y emite por aire la trama XN297 pura y válida**.
- **Código muerto / residual en `CarAlarm.apk` (NO usado para la comunicación):**
  - `com.zdun.appcontrol.util.AESHelper`: utilidad AES-CFB sin llamadas desde ninguna ruta activa de Bluetooth.
  - `com.zdun.appcontrol.bluetooth.DataPacket` (`Command`, `LockStatus`, `MsgType`, `WarnningType`, `AutoLockFlag`): definiciones residuales de un diseño GATT anterior que nunca se emiten ni se parsean.
  - `BleHelper.controlCar(byte)` / `controlCar(byte, boolean)`: método legado que solo valida estado BT y actualiza el flag `isFromShake`, sin invocar `startSend` ni transmitir paquetes.
  - `assets/zuoduncar.key`: almacén Java KeyStore (`feedfeed00000002`) sin referencias en `classes.dex`.

---

## 2. Configuración Exacta del Anuncio BLE (`BleHelper`)

### 2.1 `AdvertiseSettings` (`BleHelper.initBleAdvertise`)

| Parámetro | Método / Constante | Valor exacto |
| :--- | :--- | :--- |
| Modo de anuncio | `setAdvertiseMode(2)` | `AdvertiseSettings.ADVERTISE_MODE_LOW_LATENCY` (~100 ms) |
| Conectable | `setConnectable(true)` | **`true` (CRÍTICO — ver §2.3)** |
| Timeout | `setTimeout(0)` | `0` (transmisión continua hasta `stopAdvertising`) |
| Potencia TX | `setTxPowerLevel(3)` | `AdvertiseSettings.ADVERTISE_TX_POWER_HIGH` |

### 2.2 `AdvertiseData` (`BleHelper.startSend`)

- `addManufacturerData(0xFFF0, rfPayload16Bytes)` — Company ID decimal **`65520`** (`0xFFF0`).
- `setIncludeDeviceName(false)` y `setIncludeTxPowerLevel(false)` (valores por defecto de `AdvertiseData.Builder`; **no deben activarse**, ya que alterarían la longitud y el offset dentro de la PDU BLE).

### 2.3 Desglose del Prefijo de 15 Bytes (`PDU_EXHEADER_LENGTH = 15`)

El cálculo del pre-blanqueo BLE asume que el payload de 16 bytes inicia exactamente en el **índice 15** de la PDU `ADV_IND` transmitida en el Canal 37:

| Offset (bytes) | Longitud | Campo en PDU `ADV_IND` | Valor típico / Notas |
| :---: | :---: | :--- | :--- |
| `0..1` | 2 B | Cabecera PDU `ADV_IND` | Tipo PDU (`0x00` para `ADV_IND` con TxAdd aleatorio) + longitud total de payload (`0x1D` = 29 bytes: 6 `AdvA` + 23 `AdvData`) |
| `2..7` | 6 B | `AdvA` | Dirección MAC BLE del teléfono (6 bytes) |
| `8..10` | 3 B | AD Structure 1: Flags | `02 01 06` (**inyectados automáticamente por Android solo cuando `setConnectable(true)`**) |
| `11..14` | 4 B | AD Structure 2: Cabecera Mfg Data | `13 FF F0 FF` (Len `0x13` = 19 bytes: 1 tipo `0xFF` + 2 Company ID `0xFFF0` LE + 16 datos) |
| `15..30` | **16 B** | **Payload RF (`getRfPayload`)** | Trama XN297 pre-blanqueada para Canal 37 |

> [!CAUTION]
> **Requisito crítico de `setConnectable(true)`:** El stack Bluetooth de Android inserta los 3 bytes de Flags (`02 01 06`) únicamente cuando el anuncio es conectable (`connectable = true`). Si se cambia a `false`, esos 3 bytes desaparecen, el payload pasa al offset `12` en lugar de `15`, el blanqueo del Canal 37 queda desfasado 24 bits respecto al cálculo de `BLEUtil` y **la alarma no reconocerá ningún comando**.

---

## 3. Formato Lógico del Payload y Direcciones RF

Cada transmisión lógica encapsula **6 bytes de datos** asociados a una **dirección RF de 5 bytes**:

```text
Payload lógico (6 bytes):
┌────────────────────────────────────┬──────────────┐
│     phone_identity (5 bytes)       │ cmd_code (1B)│
└────────────────────────────────────┴──────────────┘
  bytes [0..4]                         byte [5]
```

### Direcciones RF de 5 Bytes (`BleHelper`)

1. **Dirección de comando activo (`BleHelper.startSend(byte cmd, boolean fromUser)`):**
   - Dirección: **`C0 C1 C2 C3 C4`** (`new byte[]{(byte)0xC0, (byte)0xC1, (byte)0xC2, (byte)0xC3, (byte)0xC4}`)
   - Payload: `[id0, id1, id2, id3, id4, cmd]`
2. **Dirección de fin de transmisión / Reset (`BleHelper.stopSend()` → `BleHelper.startSend()`):**
   - Dirección: **`C3 C2 C0 C4 C1`** (`new byte[]{(byte)0xC3, (byte)0xC2, (byte)0xC0, (byte)0xC4, (byte)0xC1}`)
   - Payload: `[id0, id1, id2, id3, id4, 0x00]`
   - Duración: se transmite durante **300 ms** (`resetTask`) antes de llamar `stopAdvertising`.
   - **Importancia:** Aunque usa una dirección RF distinta y `cmd = 0x00`, actúa en la práctica como paquete de liberación / limpieza del ciclo de transmisión en el controlador BLE y en el firmware receptor; conviene replicarlo fielmente en la nueva APK.

---

## 4. Tabla Completa de Códigos de Comando (`Constant.DEFAULT_CODE`)

Los códigos configurables por defecto se almacenan en `SharedPreferences` como cadenas hexadecimales (`"0x80"`, etc.) y se convierten con `StringUtil.str2Byte`:

| Clave (`SharedPreferences`) | Valor por defecto | Función | Origen en `CarAlarm.apk` y notas reales |
| :--- | :---: | :--- | :--- |
| `lock_code` | `0x80` | Bloquear / armar alarma | Botón `iv_lock` (`ControlActivity`); reproduce `res/raw/bi_lock.mp3`. |
| `unlock_code` | `0x40` | Desbloquear / desarmar | Botón `iv_unlock` (`ControlActivity`); reproduce `res/raw/bibi_unlock.mp3`. |
| `mute_code` | `0x20` | Modo silencio | Botón **`iv_engine`** en `ControlActivity` (**nota importante:** aunque el ID de la vista en el APK original se llama `iv_engine`, `ControlActivity$3.onTouch` envía `PhoneUtil.getCmd("mute_code")` = `0x20`, **no** un comando de arranque de motor). |
| `find_car_code` | `0x10` | Buscar auto / pánico | Botón `iv_find_car` (`ControlActivity`). |
| `tailbox_code` | `0x30` | Abrir cajuela / salida aux. | Botón `iv_weix` (`ControlActivity`); si se mantiene ≥ 500 ms reproduce `res/raw/trunk.mp3`. |
| `freq_code` | `0x14` | Código de frecuencia | Botón oculto `freq_code` en `SettingActivity` (4 toques en < 1 s abren `InputDialog` para editarlo). |
| `study_code` | `0x17` | Aprendizaje (*Study Mode*) | Botón `study_code` en `SettingActivity` para emparejar `phone_identity` con el módulo de alarma. |
| `auto_code` | `0xE0` | Auto-desbloqueo / proximidad | Enviado por `AppService.autoUnlock()` en ráfagas de 500 ms cada `send_cmd_interval` segundos (default `3` s). |
| `shake_code` | `0xD0` | Agitar para bloquear/desbloquear | Enviado por `AppService.shakeUnLock()` durante hasta 1500 ms al detectar 2 picos en el acelerómetro. |
| *(reset en `stopSend`)* | `0x00` | Fin de trama / liberación | Enviado por `BleHelper.startSend()` con dirección `C3 C2 C0 C4 C1` durante 300 ms. |

> [!NOTE]
> **Menú oculto de códigos en `CarAlarm.apk`:** En `SettingActivity`, tocar **4 veces** el campo `app_ver` (en intervalos menores a `3000 ms`) abre un diálogo de contraseña (`Constant.ADMIN_PWD = "112233"`). Al validarla se habilitan las preferencias para inspeccionar y editar `send_code_duration`, `lock_code`, `unlock_code`, `mute_code`, `find_car_code`, `tailbox_code`, `freq_code`, `auto_code`, `shake_code` y `brand_logo`.

---

## 5. Algoritmo Bit a Bit (`BLEUtil`)

### 5.1 Constantes

```text
BLE_CHANNEL_INDEX   = 37   (0x25)
XN297_WHITEN_SEED   = 63   (0x3F)
PDU_EXHEADER_LENGTH = 15
PREAMBLE_LENGTH     = 3
CRC_LENGTH          = 2
XN297_PREAMBLE      = [0x71, 0x0F, 0x55]
```

### 5.2 Inversión de Bits (`invert_8`, `invert_16`)

Invierte el orden de los bits (MSB ↔ LSB):

```kotlin
fun invert8(value: Int): Int {
    var res = 0
    for (i in 0 until 8) {
        if ((value and (1 shl i)) != 0) {
            res = res or (1 shl (7 - i))
        }
    }
    return res and 0xFF
}

fun invert16(value: Int): Int {
    var res = 0
    for (i in 0 until 16) {
        if ((value and (1 shl i)) != 0) {
            res = res or (1 shl (15 - i))
        }
    }
    return res and 0xFFFF
}
```

### 5.3 Generador de Blanqueo LFSR de 7 bits (`whitening_init`, `whitening_output`, `whitening_encode`)

Polinomio estándar BLE ($x^7 + x^4 + 1$):

```kotlin
fun whiteningInit(seed: Int): IntArray {
    val ctx = IntArray(7)
    ctx[0] = 1
    for (i in 1 until 7) {
        ctx[i] = (seed shr (6 - i)) and 1
    }
    return ctx
}

fun whiteningOutput(ctx: IntArray): Int {
    val feedback = ctx[3] xor ctx[6]
    ctx[3] = ctx[2]
    ctx[2] = ctx[1]
    ctx[1] = ctx[0]
    ctx[0] = ctx[6]
    ctx[6] = ctx[5]
    ctx[5] = ctx[4]
    ctx[4] = feedback
    return ctx[0]
}

fun whiteningEncode(buf: IntArray, length: Int, ctx: IntArray) {
    for (i in 0 until length) {
        val current = buf[i]
        var encoded = 0
        for (bitIdx in 0 until 8) {
            val bit = ((current ushr bitIdx) and 1) xor whiteningOutput(ctx)
            encoded += (bit shl bitIdx)
        }
        buf[i] = encoded and 0xFFFF
    }
}
```

### 5.4 Cálculo de `check_crc16`

Usa CRC-16/CCITT con polinomio `0x1021` y valor inicial `0xFFFF`, con las particularidades exactas del bytecode:
1. Procesa la dirección `addr` en **orden inverso de bytes** (`addr[addrLen - 1 - i]`) **sin** `invert8`.
2. Procesa el payload `data` en **orden directo** (`data[i]`) **aplicando** `invert8` a cada byte.
3. Invierte los 16 bits del resultado con `invert16(crc)` y aplica complemento a uno (`^ 0xFFFF`).
4. Nota importante sobre aritmética Java en `CarAlarm.apk`: en Java `byte` tiene signo (`-128..127`). Al hacer `char c = (char) addrByte;` y luego `(c << 8) ^ crc` seguido de `(short)` (truncamiento a 16 bits), los bits altos de extensión de signo se descartan tras el desplazamiento `<< 8`, por lo que `byte & 0xFF` produce exactamente el mismo `short` de 16 bits.

```kotlin
fun checkCrc16(addr: ByteArray, data: ByteArray): Int {
    var crc = 0xFFFF
    // 1. Dirección en orden inverso, sin invert8
    for (i in addr.indices) {
        val b = addr[addr.size - 1 - i].toInt() and 0xFF
        crc = crc xor (b shl 8)
        for (bit in 0 until 8) {
            crc = if ((crc and 0x8000) != 0) ((crc shl 1) xor 0x1021) else (crc shl 1)
            crc = crc and 0xFFFF
        }
    }
    // 2. Payload en orden directo, con invert8
    for (i in data.indices) {
        val b = invert8(data[i].toInt() and 0xFF)
        crc = crc xor (b shl 8)
        for (bit in 0 until 8) {
            crc = if ((crc and 0x8000) != 0) ((crc shl 1) xor 0x1021) else (crc shl 1)
            crc = crc and 0xFFFF
        }
    }
    return (invert16(crc) xor 0xFFFF) and 0xFFFF
}
```

### 5.5 Secuencia Exacta de `getRfPayload(addr, data)` (10 Pasos)

Entrada: `addr` (5 bytes) y `data` (6 bytes). Salida: `outPayload` (**16 bytes** = `3 + 5 + 6 + 2`).

1. Inicializar dos estados LFSR:
   - `bleCtx = whiteningInit(37)` (`0x25`, Canal BLE 37)
   - `rfCtx  = whiteningInit(63)` (`0x3F`, semilla XN297)
2. Crear buffer temporal `buf` de tamaño `15 + 3 + addr.size + data.size + 2` (**`31`** elementos en `0`), representando la PDU BLE completa desde el byte `0`.
3. Escribir preámbulo XN297 en `buf[15..17]`:
   - `buf[15] = 0x71`, `buf[16] = 0x0F`, `buf[17] = 0x55`.
4. Copiar `addr` en **orden inverso** en `buf[18..22]`:
   - `buf[18 + i] = addr[4 - i] & 0xFF` (para `C0 C1 C2 C3 C4`, queda `C4 C3 C2 C1 C0`).
5. Copiar `data` en orden directo en `buf[23..28]`:
   - `buf[23 + i] = data[i] & 0xFF`.
6. Aplicar `invert8` bit a bit al preámbulo + dirección (`buf[15..22]`, 8 bytes en total). *(El payload `buf[23..28]` NO pasa por `invert8`, porque BLE transmite los bytes LSB-first mientras que el receptor XN297 los recibe MSB-first; al no invertir el payload, el receptor XN297 observa cada byte en el orden esperado o la lógica de la alarma lo espera así tal cual).*
7. Calcular `crc = checkCrc16(addr, data)` y escribirlo en `buf[29..30]` en formato **little-endian**:
   - `buf[29] = crc & 0xFF`
   - `buf[30] = (crc shr 8) & 0xFF`
8. Aplicar `whiteningEncode(..., 13, rfCtx)` sobre el bloque `buf[18..30]` (`addr + data + crc`, **13 bytes**), usando la semilla XN297 (`63`).
9. Aplicar `whiteningEncode(buf, 31, bleCtx)` sobre **todo el buffer `buf[0..30]`** (31 bytes), empezando desde el índice `0` con la semilla BLE (`37`). Los bytes `0..14` se rellenan con ceros únicamente para avanzar exactamente `15 * 8 = 120` ciclos el LFSR del Canal 37.
10. Extraer `buf[15..30]` (**16 bytes**) como resultado final para pasar a `addManufacturerData(0xFFF0, rfPayload)`.

**Verificación de la trama al aire (Canal BLE 37):**
Cuando el radio BLE toma `[15B cabecera PDU+AdvA+Flags+MfgHdr] + [16B rfPayload]` y lo blanquea con `whiteningInit(37)` desde el byte 0, los bytes `15..30` al aire (LSB-first) al invertirse/desblanquearse con `whiteningInit(63)` revelan exactamente:
- Preámbulo MSB-first: **`71 0F 55`**
- Dirección RF MSB-first: **`C4 C3 C2 C1 C0`** (para comando activo) o **`C1 C4 C0 C2 C3`** (para reset)
- Payload lógico: `[phone_identity (5B)][cmd_code (1B)]`
- CRC16 validado.

---

## 6. Identidad del Teléfono (`phone_identity`)

El identificador único del emisor tiene **5 bytes** (representado en ajustes como **10 caracteres hexadecimales**, p. ej. `107EE97F68`).

### 6.1 Cómo lo obtiene `CarAlarm.apk` (`PhoneUtil`)

1. Lee la preferencia `"phone_identity"` de `SharedPreferences`.
2. Si está vacía, calcula 5 bytes deterministas con `PhoneUtil.getIdentifyId()` a partir de `Settings.System.getString(contentResolver, "android_id")` (en formato UTF-8 bytes, usando aritmética Java `byte` con signo):
   ```text
   v8 = 0 (sum)
   v6 = 1 (star)
   v3 = 0 (fan)
   v4 = 0 (or)
   v9 = 0 (xor)
   Para cada byte b (con signo -128..127) de android_id:
     v8 = (byte) (v8 + b)
     v6 = (byte) ((b * v6) % 127)
     v3 = (byte) ((~b) + v3)
     v4 = (byte) (b | v4)
     v9 = (byte) (b ^ v9)
   Resultado: [v8, v6, v3, v4, v9]
   ```
3. Convierte esos 5 bytes a una cadena hexadecimal en mayúsculas (`StringUtil.formatPhoneIdentity`).

> [!TIP]
> **Migración sin volver a emparejar la alarma de la Tacoma:**
> `CarAlarm.apk` permite visualizar y editar el **Código de Identidad Telefónico** (`phone_identity`) en Ajustes (`SettingActivity` → `phone_identity`).
> - Si `CarAlarm.apk` ya está emparejada con tu Toyota Tacoma 1997, **basta con leer ese código de 10 dígitos hex** en la app actual e ingresarlo manualmente en la nueva APK para que funcione al instante sin tocar el botón de *Study Mode* en el módulo del vehículo.
> - También es importante conservar la capacidad de **generar o re-emparejar** un código nuevo enviando el comando `study_code` (`0x17`), ya que en Android moderno `android_id` cambia por firma de aplicación (SSAID por app + clave de firma desde Android 8.0), por lo que la nueva APK no leerá automáticamente el mismo `android_id` que `CarAlarm.apk` sin importarlo o volver a emparejar.

---

## 7. Temporización y Máquina de Estados (`ControlActivity`, `SettingActivity`, `AppService`)

### 7.1 Envío manual de botones (`ControlActivity$3`, `SettingActivity$1/$2`)

1. Al presionar el botón (`MotionEvent.ACTION_DOWN`):
   - Guarda `startTouchTime = System.currentTimeMillis()`.
   - Cancela cualquier tarea pendiente `stopSendTask`.
   - Llama `bleHelper.startSend(cmd, true)` (envía dirección `C0 C1 C2 C3 C4` + comando).
   - En `tailbox_code` (`0x30`), programa un temporizador de `500 ms` para reproducir `trunk.mp3` si el botón sigue presionado.
2. Al soltar o cancelar (`MotionEvent.ACTION_UP` / `MotionEvent.ACTION_CANCEL`):
   - Calcula `elapsed = System.currentTimeMillis() - startTouchTime`.
   - Lee `duration = Constant.getSendCodeDuration(context)` (default **`300 ms`**, rango configurable **`50–1000 ms`**).
   - Si `elapsed < duration`, programa `bleHelper.stopSend()` después de `duration - elapsed` ms.
   - Si `elapsed >= duration`, llama `bleHelper.stopSend()` de inmediato.
3. Dentro de `bleHelper.stopSend()`:
   - Detiene el anuncio del comando activo (`stopAdvertising`).
   - Emite `action_stop_send`.
   - Llama `startSend()` (sin argumentos): transmite el paquete de reset (`C3 C2 C0 C4 C1`, `cmd = 0x00`) y programa `resetTask` a los **`300 ms`** para llamar `stopAdvertising`.

### 7.2 Modos automáticos (`AppService`)

- **`auto_unlock` (`0xE0`):** al activarse, ejecuta un ciclo periódico cada `send_cmd_interval` segundos (default **`3` s**): transmite `auto_code` (`0xE0`) durante **`500 ms`** y luego llama `stopSend()`. (Nota: los campos `maxRssi`/`minRssi` existen en `AppService`, pero no hay escáner BLE activo en la app; solo transmite periódicamente).
- **`shake_lock` (`0xD0`):** escucha el acelerómetro (`Sensor.TYPE_ACCELEROMETER`) cada `> 100 ms`. Si $|x|$, $|y|$ o $|z|$ supera el umbral configurado (`Light = 20`, `Middle = 25`, `Heavy = 30`) **2 veces** dentro de `1500 ms`, vibra `300 ms`, reproduce `yaoyiyao.mp3` y transmite `shake_code` (`0xD0`) hasta que `countTimeoutTask` llama `stopSend()` a los **`1500 ms`**.

---

## 8. Vectores de Prueba Verificados

Todos los vectores siguientes han sido verificados contra el bytecode de `BLEUtil` (incluyendo el vector nativo de `BLEUtil.main()` con identidad `107EE97F68`):

### 8.1 Payloads RF de 16 bytes (Company ID `0xFFF0`) para identidad `107EE97F68`

| Comando | Byte Cmd | Dirección RF | Manufacturer Data `0xFFF0` (16 bytes hex) |
| :--- | :---: | :---: | :--- |
| `FIND_CAR` *(vector `BLEUtil.main()`)* | `0x10` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C739EA02F3` |
| `LOCK` | `0x80` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C7397A8B67` |
| `UNLOCK` | `0x40` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C739BA87A1` |
| `MUTE` | `0x20` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C739DA81C2` |
| `TAILBOX` | `0x30` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C739CA00D2` |
| `FREQ` | `0x14` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C739EE26B5` |
| `STUDY` | `0x17` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C739EDBD87` |
| `AUTO_UNLOCK` | `0xE0` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C7391A8D04` |
| `SHAKE` | `0xD0` | `C0C1C2C3C4` | `6DB6434F9E0F8791F56317C7392A0E35` |
| `STOP / RESET` | `0x00` | `C3C2C0C4C1` | `6DB643EF7E4F4751F56317C739FA41C5` |

### 8.2 Identidad desde `android_id`

- `getIdentifyId("9774d56d682e549c")` → **`182FD87F0C`**

---

## 9. Consideraciones para Samsung Galaxy S26 + Android Moderno (Android 15/16)

1. **Permisos en tiempo de ejecución (Android 12+ / API 31+):**
   - Declarar `<uses-permission android:name="android.permission.BLUETOOTH_ADVERTISE" />` y `<uses-permission android:name="android.permission.BLUETOOTH_CONNECT" />` (necesario si se consulta el nombre/estado del adaptador).
   - Para compatibilidad con Android ≤ 11 (si se desea), limitar `BLUETOOTH` y `BLUETOOTH_ADMIN` con `android:maxSdkVersion="30"`.
   - **No se requiere permiso de ubicación ni `BLUETOOTH_SCAN`** en Fase 1 (solo emitimos anuncios BLE, no escaneamos).
2. **Preservar el formato Legacy `ADV_IND` y `setConnectable(true)`:**
   - Utilizar la API estándar `startAdvertising(...)` (o si se usa `AdvertisingSetParameters.Builder().setLegacyMode(true)` en Android 8+, asegurar `setConnectable(true)` y `setScannable(true)` para que la PDU emitida sea `ADV_IND` con `02 01 06` en los bytes `8..10` y offset `15` exacto).
   - No activar nombre de dispositivo ni TX power en `AdvertiseData`.
3. **Evitar condición de carrera en `stopAdvertising` + `startAdvertising`:**
   - En `CarAlarm.apk`, `stopSend()` llama `stopAdvertising(myAdvertiseCallback)` e inmediatamente `startAdvertising(..., myAdvertiseCallback)` reutilizando el **mismo callback**. En el stack Bluetooth moderno de Android (Fluoride/Gabeldorsche) y chips Samsung/Qualcomm recientes, parar e iniciar enseguida con el mismo callback o sin esperar a que el controlador libere la instancia puede provocar `ADVERTISE_FAILED_TOO_MANY_ADVERTISERS` o `ADVERTISE_FAILED_ALREADY_STARTED`.
   - En la nueva APK se debe implementar una **cola secuencial de anuncios** (por ejemplo, esperar un breve margen o usar instancias separadas de `AdvertiseCallback` / `AdvertisingSetCallback` y manejar explícitamente `onStartFailure(errorCode)`).
4. **Ejecución en segundo plano vs. uso manual:**
   - Botones dentro de la app, **widgets de pantalla de inicio** y **Quick Settings Tile** pueden disparar anuncios breves en primer plano / interacción directa sin mantener un servicio permanente consumiendo batería.
   - Si posteriormente se activan funciones continuas en segundo plano (como *agitar* o *auto-desbloqueo*), Android 14–16 exige un **Foreground Service** declarado con `android:foregroundServiceType="connectedDevice"` (además del permiso `FOREGROUND_SERVICE_CONNECTED_DEVICE` y `POST_NOTIFICATIONS`).
5. **Validación en campo (Toyota Tacoma 1997 + Galaxy S26):**
   - Verificar qué salidas físicas de la alarma están cableadas actualmente en la **Toyota Tacoma 1997** (seguros eléctricos, sirena/claxon, luces/cuartos, liberación de compuerta/cajuela o canal auxiliar).
   - Confirmar si `CarAlarm.apk` ya logra operar la alarma desde el **Galaxy S26** (o qué `phone_identity` tiene configurado actualmente) antes de compilar la versión final.
