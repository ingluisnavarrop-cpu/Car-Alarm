# Diseño Eléctrico y Guía de Fabricación: `TacomaAlarm Core v1.3`

> Placa *Carrier* Automotriz Híbrida (`100.0 × 98.0 mm`, 2 capas, dentro del nivel promocional `≤ 100 × 100 mm`) con huellas oficiales y modelos 3D STEP de **KiCad 10.0.9**, enrutada al **100 %** con **FreeRouting CLI 2.6.0**, diseñada para **`NodeMCU ESP-32S V1.1`** (38 pines, paso `2.54 mm`, ancho confirmado **`22.86 mm`**), compatible en paralelo (*Co-piloto* fail-safe) con la alarma **Genius Serie 2B / G24 SE V3** de la **Toyota Tacoma 1997** y expandible a Nivel 3 (4G/GPS + OBD-II K-Line).
> **Historial v1.2–v1.3 (auditoría automotriz previa a fabricación):** corregido pinout `XL1509-5.0E1` (`Pin 3 = FB/+5V`, `Pin 4 = ON/OFF=GND`), relés monoestables `SRD-05VDC-SL-C` (`C35449`), optos mini-SOP-4 `EL357N(C)(TA)-G` (`C29981`), jumper `J_5V` de aislamiento USB-C, resistencias `R3..R8` a `3.3 kΩ`, `D4` cambiado a diodo clamp baja fuga `1N4148W` hacia `+3V3` (cero deriva térmica en cabina), `C3` unificado a `470 µF 35V` (`C47888`, datasheet `XL1509`), pistas `Power` ampliadas a `1.00 mm`, pistas `Relay` a `1.50 mm`, vías GND dedicadas (`0.8/0.4 mm`) en `D2` TVS / `D3` / `U1` térmico y BOM optimizado a **24 líneas únicas**.

---

## 1. Archivos generados en esta carpeta

| Archivo | Propósito |
| :--- | :--- |
| [`TacomaAlarm-Core-v1.kicad_pro`](./TacomaAlarm-Core-v1.kicad_pro) | Proyecto KiCad 10 con reglas de diseño (`Default` `0.30 mm`, `Power3V3` `0.40 mm`, `Power` `1.00 mm`, `Relay` `1.50 mm`). |
| [`TacomaAlarm-Core-v1.kicad_pcb`](./TacomaAlarm-Core-v1.kicad_pcb) | Placa PCB 2 capas (`100.0 × 98.0 mm`), 4 barrenos M3, keepout antena BLE, plano GND `B.Cu`, huellas oficiales KiCad 10 + modelos 3D STEP y enrutado al **100 %**. |
| [`preview_3d_v1.3.png`](./preview_3d_v1.3.png) | Render 3D oficial generado por KiCad 10 con todos los conectores, relés, portafusible e inductor montados. |
| [`kicad_drc_report.json`](./kicad_drc_report.json) | Reporte oficial `kicad-cli pcb drc`: **`0 errores`, `0 advertencias`, `0 objetos sin conectar`**. |
| [`TacomaAlarm-Core-v1-layout.svg`](./TacomaAlarm-Core-v1-layout.svg) | Vista previa vectorial a escala (`1 mm = 10 px`) con pistas y huellas. |
| [`BOM_JLCPCB.csv`](./BOM_JLCPCB.csv) | Lista de materiales oficial en formato JLCPCB con códigos LCSC reales. |
| [`CPL_JLCPCB.csv`](./CPL_JLCPCB.csv) | Archivo Pick-and-Place (`Mid X / Mid Y / Rotation`) para ensamble SMD en fábrica (PCBA). |
| [`VERIFICACION_ERC_DRC.txt`](./VERIFICACION_ERC_DRC.txt) | Reporte automático del generador (`RESULTADO GENERADOR: PASS`). |
| [`generate_kicad_project.py`](./generate_kicad_project.py) | Script generador determinista usando API nativa de KiCad 10 (`pcbnew`) + FreeRouting CLI 2.6.0. |

---

## 2. Diagrama eléctrico por bloques

### 2.1 Alimentación Automotriz (`12 V → 5 V / 2 A`) + Voltímetro ADC
```text
J_PWR.1 (+12V ROJO) ──► F1 (2A Mini-Blade) ──► D1 (SS34) ──┬──► D2 (SMBJ18A TVS) ──► GND
                                                           ├──► C1 (470uF/35V) + C2 (100nF) ──► GND
                                                           ├──► U1 (XL1509-5.0E1) Pin1 (VIN), Pin4 (ON/OFF -> GND)
                                                           │      Pin2 (SW) ──► L1 (47uH 3.3A SMD) ──┬──► +5V ──► C3 (470uF/35V) + C4 (100nF)
                                                           │                                         ├──► Pin3 (FB)
                                                           │                                         └──► J_5V (Jumper) ──► J_ESP_L.19 (ESP_5V)
                                                           │                  D3 (SS34)
                                                           └──► R1 (100k) ──┬──► R2 (22k) + C5 (100nF) ──► GND
                                                                            ├──► D4 (1N4148W clamp) ──► +3V3
                                                                            └──► ADC_VBAT (GPIO36 / SVP)
```
- **Divisor de voltaje:** $V_{ADC} = V_{BAT} \times \frac{22}{100 + 22} = 0.1803 \times V_{BAT}$. A `14.4 V` del alternador entrega `2.60 V` limpios. `D4` (`1N4148W` hacia `+3V3`) protege contra sobretensión sin la deriva térmica por fuga de un Zener de `3.3 V` en cabina caliente (`60–85 °C`).
- **Aislamiento USB-C (`J_5V`):** Quita el jumper `J_5V` al programar/depurar la NodeMCU por USB-C en banco (sin 12 V) para evitar retroalimentar el Buck `XL1509` y las bobinas de relés; déjalo puesto para operación normal en la camioneta.

### 2.2 Entradas `12 V` Optoaisladas (`U2..U7` · `EL357N`) + Jumper Polaridad Puertas (`J_DOOR`)
- **Activas por `+12 V` (`U2` Ignición Amarillo, `U6` Sirena Marrón):** `Cable → 3.3 kΩ → Ánodo EL357N`; `Cátodo → GND`.
- **Activas por masa `-` (`U4` Cofre Azul/Negro, `U5` Corte Naranja, `U7` Aux IN6):** `+12V_PROT → 3.3 kΩ → Ánodo EL357N`; `Cátodo → Cable`.
- **Puertas seleccionables (`U3` + `J_DOOR` 2×3, jumpers HORIZONTALES únicamente):**
  - **2 jumpers a la IZQUIERDA (`1-3` y `2-4`):** Disparo negativo `-` *(valor de fábrica Genius J3)*.
  - **2 jumpers a la DERECHA (`3-5` y `4-6`):** Disparo positivo `+`.
  - ⚠️ **Nunca colocar jumpers verticales** en `J_DOOR` (`1-2` uniría `+12V_PROT` directo al cable de puertas).
- **Protección:** Diodo `1N4148W` en antiparalelo (`D5..D10`) en cada entrada + pull-up externo `10 kΩ` a `+3V3` (`R9..R14`, indispensable para `GPIO34/35/39` que no tienen pull-up interno).

### 2.3 Salidas de Potencia (`U8` `ULN2003ADR` + Relés `K1..K4`)
- `GPIO26, GPIO27, GPIO18, GPIO19` con resistencias pull-down `10 kΩ` (`R15..R18`) a `GND` para impedir activación accidental durante el arranque/reinicio de la ESP32.
- `U8` (`ULN2003ADR`, `SOIC-16`, categoría *Basic* JLCPCB) integra los **7 diodos *flyback* internos** (Pin 9 a `+5V`, Pin 8 a `GND`), excitando directamente las bobinas de `K1..K4` (`SRD-05VDC-SL-C`).
- `J_RLY_A` y `J_RLY_B` (`5.08 mm`, mirando al borde derecho) entregan los contactos secos independientes en orden recto **`NC / COM / NO`** de arriba hacia abajo (`K1: 1-3`, `K2: 4-6`, `K3: 1-3`, `K4: 4-6`), eliminando cruces de cobre de potencia.

---

## 3. Mapa completo de conexiones (ESP32 ↔ PCB ↔ Tacoma / Genius G24 SE)

| Pin ESP32 (`NodeMCU V1.1`) | Net PCB | Bloque / Cable Genius G24 SE |
| :--- | :--- | :--- |
| `J_ESP_L.1` (`3V3`) | `+3V3` | Pull-ups optos + `J_I2C` + `J_AUX` |
| `J_ESP_L.3` (`SVP / GPIO36`) | `ADC_VBAT` | Lectura voltaje batería (`100k / 22k`) |
| `J_ESP_L.4` (`SVN / GPIO39`) | `IN_IGN_39` | `U2` ← `J_IN.1` (**Amarillo** `+12V` Ignición ON) |
| `J_ESP_L.5` (`GPIO34`) | `IN_DOOR_34` | `U3` + `J_DOOR` ← `J_IN.2` (**Verde/Negro** Puertas) |
| `J_ESP_L.6` (`GPIO35`) | `IN_HOOD_35` | `U4` ← `J_IN.3` (**Azul/Negro** Cofre/Baúl) |
| `J_ESP_L.7` (`GPIO32`) | `IN_ARM_32` | `U5` ← `J_IN.4` (**Naranja** `-250 mA` Corte armado) |
| `J_ESP_L.8` (`GPIO33`) | `IN_SIREN_33` | `U6` ← `J_IN.5` (**Marrón** `+12V` Sirena) |
| `J_ESP_L.9` (`GPIO25`) | `IN_AUX_25` | `U7` ← `J_IN.6` (Entrada auxiliar libre) |
| `J_ESP_L.10` (`GPIO26`) | `OUT_LOCK_26` | `U8.1 → K1` → `J_RLY_A.1..3` (**Verde** Cerrar seguros) |
| `J_ESP_L.11` (`GPIO27`) | `OUT_UNLOCK_27` | `U8.2 → K2` → `J_RLY_A.4..6` (**Azul** Abrir seguros) |
| `J_ESP_R.9` (`GPIO18`) | `OUT_LIGHTS_18` | `U8.3 → K3` → `J_RLY_B.1..3` (**Blanco** Luces bienvenida) |
| `J_ESP_R.8` (`GPIO19`) | `OUT_AUX_19` | `U8.4 → K4` → `J_RLY_B.4..6` (Salida auxiliar / Canal 2) |
| `J_ESP_R.6 / R.3` (`GPIO21/22`) | `I2C_SDA / SCL` | `J_I2C` (`3V3, GND, SDA, SCL` — `MPU6050` + `BME280`) |
| `J_ESP_R.12 / R.11` (`GPIO16/17`) | `OBD_RX / TX` | `J_OBD` (`5V, GND, RX2, TX2` — K-Line `L9637D`) |
| `J_ESP_R.13 / L.15` (`GPIO4/13`) | `LTE_TX / RX` | `J_4G` (`5V, GND, TX1, RX1` — 4G + GPS) |
| `J_ESP_R.2 / L.12` (`GPIO23/14`) | `AUX_1W / SPARE` | `J_AUX` (`3V3, GND, IO23, IO14` — `DS18B20` / botón) |
| `J_ESP_R.10` (`GPIO5`) | `STATUS_LED_5` | `R19 (1k)` → `LED1` indicador de estado en PCB |
| `J_ESP_L.19` (`5V`) | `+5V` | Salida `5 V` Buck `XL1509` + relés + puertos `5 V` |
| `J_ESP_L.14, L.18, R.1, R.7` | `GND` | Plano GND común (`J_PWR.2` **Negro** chasis) |

---

## 4. Cómo fabricar y ensamblar (2 rutas posibles)

### Ruta A — Híbrida recomendada (SMD ensamblado en JLCPCB + THT en casa)
1. Abre [`TacomaAlarm-Core-v1.kicad_pcb`](./TacomaAlarm-Core-v1.kicad_pcb) en **KiCad 10.0** (ya verificada con **0 errores, 0 advertencias y 0 sin conectar** en DRC) si quieres inspeccionarla en 2D o `Alt+3`.
2. Exporta Gerbers (`F.Cu, B.Cu, F.Mask, B.Mask, F.SilkS, B.SilkS, Edge.Cuts`) + Drill (`.drl`).
3. En **JLCPCB.com**, sube el `.zip` de Gerbers (`100.0 × 98.0 mm`, 2 capas = **\$2 USD** por 5 placas), activa **PCB Assembly (PCBA)** en cara **Top** y sube:
   - [`BOM_JLCPCB.csv`](./BOM_JLCPCB.csv)
   - [`CPL_JLCPCB.csv`](./CPL_JLCPCB.csv)
4. En el paso de revisión de BOM de JLCPCB, **desmarca** las piezas `THT_*` (zócalos, relés, portafusible, capacitores grandes, inductor, borneras y JST) para que **JLCPCB solo suelde los SMDs** (`U1..U8`, `D1..D10`, `R1..R19`, `C2/C4/C5`, `LED1`).
5. Al recibir las tarjetas, solo sueldas en casa con cautín común los zócalos hembra `1×19`, los 4 relés `SRD-05VDC-SL-C`, `F1`, `L1`, `C1/C3`, los JST-XH y las borneras enchufables `5.08 mm`, e insertas tu **`NodeMCU ESP-32S V1.1`**.

### Ruta B — 100% soldada en casa (máxima economía)
1. Sube solo el `.zip` de Gerbers sin PCBA (**\$2 USD** por 5 PCBs vacías + envío).
2. Todos los SMDs elegidos (`0805`, `SOD-123`, `SMA`, `SMB`, `SOP-4`, `SOIC-8`, `SOIC-16`) tienen pines grandes (`1.27 mm` / `2.54 mm`) y pads amplios diseñados para soldarse cómodamente a mano con cautín punta fina, estaño `0.6 mm` y flux.
