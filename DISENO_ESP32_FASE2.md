# Diseño Técnico Fase 2: Integración ESP32 ("Co-piloto" Bidireccional)

> Documento de arquitectura para la Fase 2 del proyecto **Tacoma '97 Car Alarm**, diseñado para convivir de forma segura (*fail-safe*) con la alarma **Genius Serie 2B / 4 Botones G24 SE V3** (`AlarmaSerie2B_4bot_Se_V3.pdf`) y la app Android **TacomaAlarm** (`com.tacoma97.caralarm`, actualmente en **`v1.3.0`**, `versionCode 9`).
> **Estado actual (2026-11-27):** Diseño PCB v1.0 (`TacomaAlarm Core v1.0`) **generado y verificado** en [`Hardware/TacomaAlarm-PCB-v1/DISENO_ELECTRICO_V1.md`](file:///D:/Proyectos/Active/Car%20Alarm/Hardware/TacomaAlarm-PCB-v1/DISENO_ELECTRICO_V1.md).

---

## 1. Arquitectura recomendada: ESP32 en paralelo (*Co-piloto* fail-safe)

En lugar de retirar o sustituir la central Genius desde el primer día, la ESP32 se conecta **en paralelo** con aislamiento eléctrico total (optoacopladores en entradas y relés/MOSFETs en salidas):

```mermaid
flowchart LR
    Phone["Samsung Galaxy S26\nTacomaAlarm App"]
    ESP["ESP32-S3 / ESP32-C3\nBLE GATT + HMAC-SHA256"]
    Pwr["Etapa Alimentación\nFusible 2A + TVS + Buck"]
    Opto["Entradas Aisladas\nOptoacopladores 12V -> 3.3V"]
    Relay["Salidas Aisladas\nRelés / MOSFETs"]
    Genius["Alarma Genius G24 SE\n+ Ramal Toyota Tacoma 1997"]

    Phone <-->|"BLE GATT Bidireccional\n+ RSSI real"| ESP
    Phone -.->|"Respaldo Fase 1\nBLE 0xFFF0 Ch.37"| Genius
    Genius -->|"12V Bat (Rojo)"| Pwr -->|"3.3V / 5V"| ESP
    Genius -->|"Ignición, Puertas, Cofre,\nSirena, Corte, LED"| Opto --> ESP
    ESP --> Relay -->|"Solo Seguros (Verde/Azul)\nLuces (Blanco)"| Genius
```

### Ventajas clave de este esquema
- **Respaldo total (*fail-safe*):** si la ESP32 se desconecta, se reinicia o entra en suspensión por batería baja, los controles originales de `370 MHz`, la alarma Genius y la transmisión directa `0xFFF0` de Fase 1 siguen funcionando sin cambios.
- **No interviene el corte de motor:** el cable **Naranja** (`- 250 mA` corta corriente) se lee únicamente para confirmar si la alarma está armada; ninguna falla de software puede cortar el motor en marcha.
- **Resuelve las limitantes de Fase 1:** añade telemetría real, proximidad medida por RSSI y control independiente de **cierre/apertura de seguros sin armar la alarma**.

---

## 2. Funcionalidades posibles por niveles

### Nivel 1 — Esenciales (resuelven limitaciones de la Fase 1)
1. **Cerrar / abrir SOLO seguros sin activar alarma (`Ignición OFF`):**
   - Emite un pulso negativo aislado (`500–800 ms`) sobre los cables **Verde** (*Cierra Seguros*) y **Azul** (*Abre Seguros*) independientemente del módulo Genius.
   - Permite asegurar las puertas sin activar sirena, corte de motor ni entrar en Modo Valet.
2. **Proximidad manos libres real (RSSI + Histéresis):**
   - A diferencia de `0xE0` unidireccional (`AutoInductionService`), con **BLE GATT** el enlace valida identidad cifrada y mide RSSI suavizado:
     - *Acercamiento:* desbloquear tras sostener señal superior al umbral configurado (ej. `> -65 dBm` durante `1.5 s`).
     - *Alejamiento:* bloquear tras perder enlace o caer debajo del umbral (ej. `< -85 dBm` durante `8–10 s`).
   - Configurable en la app para accionar **solo seguros** o **armado/desarmado**, bloqueando automáticamente cualquier disparo por proximidad mientras `Ignición == ON`.
3. **Telemetría en vivo en el dashboard NovaDomos:**
   - Voltaje real de batería (`12 V`) con alerta de batería baja (`< 11.8 V`).
   - Estado de puertas (`Verde/Negro`), cofre/maletera (`Azul/Negro`) e ignición (`Amarillo`).
   - Estado real de armado/corte (`Naranja`) y detección de disparo de sirena (`Marrón`) con historial guardado en flash.

### Nivel 2 — Seguridad y confort (bajo costo adicional)
4. **Sensor de impacto e inclinación inteligente (`MPU6050` o `LSM6DS3` por I²C):**
   - Detección de cambio de ángulo (`> 2–3°`, intento de grúa o robo de llantas/gato) y golpes con sensibilidad ajustable desde la app + bitácora con marca de tiempo.
5. **Luces de bienvenida (*Coming Home / Welcome*):**
   - Activación temporal (`10–15 s`) de cuartos/direccionales mediante relé sobre cable **Blanco** (*Blinker*) al acercarse o desbloquear.
6. **Temperatura interior de cabina:** sensor `BME280` o `DS18B20` mostrado en el panel NovaDomos.
7. **Seguros automáticos por ignición desde app:** cierre automático al pasar llave a `ON` (si puertas están cerradas) y apertura al pasar a `OFF`, sin depender de programación con el botón físico `Reset`.

### Nivel 3 — Expansión futura (módulos externos)
8. **Rastreo GPS + alertas 4G LTE (`SIM7670G` / `A7670SA` + GNSS):**
   - Notificaciones remotas fuera del alcance BLE si se dispara la sirena o se detecta movimiento, coordenadas en tiempo real y geocerca *(requiere SIM de datos IoT y control estricto de consumo)*.
9. **Diagnóstico motor OBD-II específico para Toyota Tacoma 1997:**
   - La **Toyota Tacoma 1997** utiliza puerto OBD-II de 16 pines bajo estándar **ISO 9141-2 (K-Line)** (anterior al bus CAN automotriz). Para leer RPM, temperatura de refrigerante y códigos DTC se requiere transceptor **K-Line (`L9637D` o `STN1110`)**, no un módulo CAN `MCP2515`.

---

## 3. Mapeo con el ramal Genius Serie 2B G24 SE V3 (`AlarmaSerie2B_4bot_Se_V3.pdf`, pág. 18)

| Cable Genius G24 SE | Función en manual (pág. 18) | Rol en ESP32 Fase 2 | Aislamiento requerido |
|---|---|---|---|
| **Rojo** | `+12V` directo de batería | Alimentación etapa potencia + lectura voltaje | Fusible `2 A` + Diodo inverso + TVS + divisor RC + Zener `3.3 V` |
| **Negro** | Masa / Chasis (`-`) | Referencia común GND | Conexión sólida a chasis |
| **Amarillo** | `+12V` bajo llave (`Ignición ON`) | **Entrada:** saber si llave está en ON/OFF | Optoacoplador (`PC817` / `TLP281`) + R `1.8–2.2 kΩ` |
| **Verde/Negro** | Pulsadores de puertas (`-` / `+` según J3) | **Entrada:** puertas abiertas/cerradas | Optoacoplador (adaptado a polaridad J3 de la Tacoma) |
| **Azul/Negro** | Pulsadores negativos baúl / capó | **Entrada:** cofre abierto/cerrado | Optoacoplador invertido (pull-up a `+12V` vía diodo) |
| **Naranja** | Salida `- 250 mA` Corta corriente | **Entrada (solo lectura):** confirmar armado real | Optoacoplador + diodo de bloqueo (`1N4148`) |
| **Marrón (Café)** | Salida `+` Sirena electrónica | **Entrada:** detectar disparo / eventos | Optoacoplador + R `2.2 kΩ` |
| **Verde** | Cierra seguros eléctricos | **Salida:** cerrar solo seguros sin armar | Relé aislado con diodo *flyback* *(verificar polaridad/corriente en camioneta antes de conectar)* |
| **Azul** | Abre seguros eléctricos | **Salida:** abrir solo seguros | Relé aislado con diodo *flyback* |
| **Blanco** | Salida `+` Blinker de luces | **Salida:** luces de bienvenida | Relé automotriz aislado con diodo *flyback* |

---

## 4. Reglas de electrónica automotriz y presupuesto energético

1. **Protección de alimentación (`12 V → 5 V / 3.3 V`):**
   - Fusible de `2 A` lo más cerca posible del empalme a batería (`Rojo`).
   - Diodo contra inversión de polaridad + diodo supresor de transitorios **TVS (`SMBJ18A` o `SMBJ22A`)** para picos del alternador y caída de arranque (`~8–9 V`).
   - Regulador **Buck DC-DC de amplio rango (`8–36 V`)** con baja corriente en reposo (`Iq < 0.5 mA`, ej. serie `TPS54302` o `MP2451`). Evitar módulos genéricos `LM2596` en instalaciones conectadas `24/7`.
2. **Consumo en estacionamiento:**
   - Con *BLE Light Sleep* (intervalo de anuncio `500–1000 ms`), el objetivo de consumo en reposo para Nivel 1–2 es **≤ `5–15 mA`**.
   - **Protección automática de batería:** si el voltaje filtrado cae debajo de `11.6 V` sostenido, la ESP32 entra en *Deep Sleep* (`< 1 mA`) y despierta únicamente por interrupción física de `Ignición` o `Puerta`.
3. **Verificación previa en vehículo (antes de cablear Nivel 1):**
   - Comprobar con multímetro en la Tacoma si los cables **Verde** y **Azul** disparan señal negativa de baja corriente hacia un relé/módulo de seguros existente o si los seguros fueron cableados con relés externos.

---

## 5. Seguridad inalámbrica (Anti-Replay) y perfil BLE GATT

A diferencia de la Fase 1 (código fijo RF sobre Canal 37), el enlace **Galaxy S26 ↔ ESP32** implementa autenticación resistente a captura y repetición:

1. **Emparejamiento BLE cifrado** + protocolo **Challenge-Response (`HMAC-SHA256`)**:
   - Al conectar, la ESP32 genera un **Nonce aleatorio de 16 bytes** con `esp_random()`.
   - `TacomaAlarm` firma `[Comando | Contador monotónico | Nonce | Parámetros]` usando una llave secreta local de 256 bits (sin nube ni servidores).
   - La ESP32 valida firma y contador creciente antes de activar cualquier salida.
2. **Perfil GATT propuesto (1 servicio personalizado):**
   - `AUTH_NONCE` (*Read / Notify*): reto aleatorio por sesión.
   - `TX_CMD` (*Write*): comandos autenticados (`LOCK_DOORS_ONLY`, `UNLOCK_DOORS_ONLY`, `FLASH_LIGHTS`, `PROXIMITY_PING`, `SET_CONFIG`).
   - `RX_TELEMETRY` (*Notify / Read*): estado compacto (`batteryMv`, `ignOn`, `doorsOpen`, `hoodOpen`, `alarmArmed`, `sirenActive`, `tempC`, `rssi`, `lastEvent`).
   - `EVENT_LOG` (*Read / Notify*): últimas ~50 alertas almacenadas en NVS/Flash.

---

## 6. Integración prevista en `TacomaAlarm` (.NET 10 for Android)

- **Permisos mínimos (mantiene política *Zero Internet / Zero GPS*):** añadir únicamente `BLUETOOTH_SCAN` con bandera `neverForLocation` (`usesPermissionFlags="neverForLocation"`) para Android 12–16.
- **UI NovaDomos unificada:**
  - Tarjeta superior de la Tacoma con estado real en vivo (puertas, cofre, ignición, voltaje `V`, `RSSI` y temperatura).
  - Accesos dedicados **"Cerrar Solo Seguros"** y **"Abrir Solo Seguros"** sin armar la alarma.
- **Modo Dual Automático:** cuando la ESP32 no esté conectada o se encuentre fuera de rango GATT, los comandos principales mantienen respaldo completo vía transmisión directa BLE `0xFFF0` (`BleTransmitter`, ver [PROTOCOLO_BLE.md](file:///D:/Proyectos/Active/Car%20Alarm/PROTOCOLO_BLE.md)).

---

## 7. Decisiones pendientes antes de pasar a esquema de pines, BOM y firmware

1. **Alcance inicial a construir (CONFIRMADO):** PCB *Carrier* expandible v1.0 con Nivel 1 + Nivel 2 + puertos reservados para Nivel 3 (4G/GPS + K-Line OBD-II).
2. **Placa base ESP32 (CONFIRMADA):** El usuario cuenta con una **`NodeMCU ESP-32S V1.1`** de 38 pines (`ESP-WROOM-32`, USB-C, puente `CP2102`, ver `20261127_151436.jpg` y reverso `CM261127-170548001.jpg`), con **ancho entre filas confirmado de `22.86 mm` (`0.900"`)**.
3. **Modalidad de PCB (CONFIRMADA — Híbrida PCBA + Soldable en casa):**
   - **Opción dual desde un mismo diseño KiCad:** usar componentes **SMD grandes/amigables** de librería *Basic* en JLCPCB (`0805`, `SOIC-16` para `ULN2003A`, `SOP-4` para optoacopladores `EL817`/`PC817`, `SMB` para `SMBJ18A`/`SS34`, Buck en encapsulado fácil de soldar), acompañados de zócalos/borneras/relés *through-hole* (`5 V`, `5.08 mm`, JST-XH).
   - Permite pedirla **pre-ensamblada SMD en fábrica (PCBA)** pagando mínimo cargo de montaje **o pedir solo los Gerbers/PCB vacía y soldarla en casa con cautín estándar**.
4. **Verificación física de seguros (pendiente en camioneta antes de cablear):** confirmar polaridad e intensidad del circuito de seguros eléctricos en la Tacoma 1997 (cables `Verde` / `Azul`).

---

## 8. Placa disponible y Arquitectura PCB Propia v1.0 (`TacomaAlarm Core`)

- **Placa base confirmada ([`20261127_151436.jpg`](file:///D:/Proyectos/Active/Car%20Alarm/20261127_151436.jpg) y reverso [`CM261127-170548001.jpg`](file:///D:/Proyectos/Active/Car%20Alarm/CM261127-170548001.jpg)):** **`NodeMCU ESP-32S V1.1`** de 38 pines (19 por lado, paso `2.54 mm`, **ancho entre filas confirmado `22.86 mm` / `0.900"`**, módulo `ESP-WROOM-32`, USB-C + puente Silicon Labs `CP2102` + regulador `AMS1117-3.3` + botones `EN` / `IO0`).
- **Formato confirmado:** PCB *Carrier* híbrida de 2 capas (`~85 × 65 mm`) compatible tanto con **PCBA ensamblado en JLCPCB** (SMDs grandes `0805` / `SOIC-16` / `SOP-4` / `SMB` categoría *Basic*) como con **soldadura manual en casa**, más zócalos hembra `2×19` (`22.86 mm`), 4 relés `5 V` y borneras automotrices `5.08 mm` etiquetadas con los colores del ramal Genius G24 SE.

### Pinout exacto verificado en `CM261127-170548001.jpg` (vista superior, antena arriba / USB-C abajo)

| Pin | Lado Izquierdo (vista superior) | Lado Derecho (vista superior) |
| :---: | :--- | :--- |
| `1` | `3V3` | `GND` |
| `2` | `EN` | `P23` (`GPIO23`) |
| `3` | `SVP` (`GPIO36`) | `P22` (`GPIO22`) |
| `4` | `SVN` (`GPIO39`) | `TX` (`GPIO1` — UART0) |
| `5` | `P34` (`GPIO34`) | `RX` (`GPIO3` — UART0) |
| `6` | `P35` (`GPIO35`) | `P21` (`GPIO21`) |
| `7` | `P32` (`GPIO32`) | `GND` |
| `8` | `P33` (`GPIO33`) | `P19` (`GPIO19`) |
| `9` | `P25` (`GPIO25`) | `P18` (`GPIO18`) |
| `10` | `P26` (`GPIO26`) | `P5` (`GPIO5`) |
| `11` | `P27` (`GPIO27`) | `P17` (`GPIO17`) |
| `12` | `P14` (`GPIO14`) | `P16` (`GPIO16`) |
| `13` | `P12` (`GPIO12` — strapping) | `P4` (`GPIO4`) |
| `14` | `GND` | `P0` (`GPIO0` — boot) |
| `15` | `P13` (`GPIO13`) | `P2` (`GPIO2` — LED/boot) |
| `16` | `SD2` (`GPIO9` — Flash) | `P15` (`GPIO15` — strapping) |
| `17` | `SD3` (`GPIO10` — Flash) | `SD1` (`GPIO8` — Flash) |
| `18` | `GND` *(en esta variante V1.1)* | `SD0` (`GPIO7` — Flash) |
| `19` | `5V` | `CLK` (`GPIO6` — Flash) |

### Mapa propuesto de 20 GPIOs seguros (19 asignados + `GPIO14` de reserva; sin Flash `6–10`, UART0 `1/3` ni strapping `0/2/12/15`)

| Bloque en PCB v1.0 | Pines ESP32 38P | Componentes asociados / Notas |
| :--- | :--- | :--- |
| **Voltímetro Batería (`12 V`)** | `GPIO36 (VP)` | Divisor `100 kΩ / 22 kΩ` + `100 nF` + Zener `3.3 V` (`ADC1`, compatible con BLE activo). |
| **6 Entradas `12 V` aisladas** | `GPIO39 (VN)`, `GPIO34`, `GPIO35`, `GPIO32`, `GPIO33`, `GPIO25` | Optoacopladores **`PC817`** + `2.2 kΩ` + pull-up externo `10 kΩ` (`39/34/35` son solo-entrada). Cubre Ignición, Puertas (con jumper polaridad), Cofre, Corte, Sirena y Auxiliar. |
| **4 Salidas de potencia** | `GPIO26`, `GPIO27`, `GPIO18`, `GPIO19` | Pull-down `10 kΩ` + 1 driver **`ULN2003A`** (diodos *flyback* integrados) + **4 relés `5 V`** (`COM/NO/NC`: Cerrar seguros, Abrir seguros, Luces bienvenida, Auxiliar). |
| **Puerto I²C (JST-XH 4p)** | `GPIO21 (SDA)`, `GPIO22 (SCL)` | Para `MPU6050`/`LSM6DS3` (impacto/inclinación) y `BME280` (temperatura cabina). |
| **Puerto UART2 (OBD-II)** | `GPIO16 (RX2)`, `GPIO17 (TX2)` | Reservado para transceptor **K-Line `L9637D`** (Tacoma '97 ISO 9141-2) o módulo CAN. |
| **Puerto UART1 (4G + GPS)** | `GPIO4 (TX1)`, `GPIO13 (RX1)` | Reservado para módem **4G LTE + GNSS (`A7670SA` / `SIM7670G`)**. |
| **1-Wire / Aux + LED** | `GPIO23`, `GPIO5` | `GPIO23` para `DS18B20` o botón oculto; `GPIO5` para LED indicador en PCB. |

### Protección de alimentación prevista (`12 V → 5 V`)
- Fusible `2 A` + diodo contra polaridad inversa (`1N5822`) + supresor **TVS (`P6KE18A` / `SMBJ18A`)** + capacitor de entrada `470 µF / 35 V` + regulador **Buck `8–36 V → 5 V`** de bajo consumo en reposo (`Iq < 0.5 mA`).
