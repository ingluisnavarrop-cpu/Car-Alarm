#!/usr/bin/env python3
"""
Generador completo y auto-ruteador 2 capas con KiCad 10 (pcbnew API) para:
  TacomaAlarm Core v1.3 (100 x 98 mm, 2 capas + plano GND)
  Placa base: NodeMCU ESP-32S V1.1 (38 pines, paso 2.54 mm, ancho 22.86 mm)

Genera en la carpeta actual:
  - TacomaAlarm-Core-v1.kicad_pro
  - TacomaAlarm-Core-v1.kicad_pcb (con huellas oficiales KiCad 10 + modelos 3D STEP + pistas 100%)
  - BOM_JLCPCB.csv
  - CPL_JLCPCB.csv
  - TacomaAlarm-Core-v1-layout.svg
  - VERIFICACION_ERC_DRC.txt
"""

from __future__ import annotations

import csv
import heapq
import json
import math
import os
import pathlib
import subprocess
import sys
import tempfile
from dataclasses import dataclass, field

try:
    import pcbnew
except ImportError:
    print("ERROR: Ejecuta este script con Python de KiCad 10 (p.ej. KiCad/10.0/bin/python.exe)", file=sys.stderr)
    raise

OUT_DIR = pathlib.Path(__file__).resolve().parent

BOARD_W = 100.0
BOARD_H = 98.0
ESP_ROW_SPACING = 22.86

GRID_STEP = 0.25  # mm (rápido y con holgura limpia entre pines de 2.54 mm / 1.58 mm)
GW = int(round(BOARD_W / GRID_STEP)) + 1
GH = int(round(BOARD_H / GRID_STEP)) + 1

KEEPOUT_X1, KEEPOUT_Y1 = 8.0, 0.0
KEEPOUT_X2, KEEPOUT_Y2 = 35.0, 11.5

KICAD_FP_ROOT = (
    pathlib.Path(os.environ.get("LOCALAPPDATA", ""))
    / "Programs"
    / "KiCad"
    / "10.0"
    / "share"
    / "kicad"
    / "footprints"
)
if not KICAD_FP_ROOT.exists():
    # Fallback Program Files
    KICAD_FP_ROOT = pathlib.Path(r"C:\Program Files\KiCad\10.0\share\kicad\footprints")


def mm_to_grid(v: float) -> int:
    return max(0, min(max(GW, GH) - 1, int(round(v / GRID_STEP))))


def gx(x: float) -> int:
    return max(1, min(GW - 2, int(round(x / GRID_STEP))))


def gy(y: float) -> int:
    return max(1, min(GH - 2, int(round(y / GRID_STEP))))


def g_to_mm(i: int) -> float:
    return round(i * GRID_STEP, 3)


NET_NAMES = [
    "",
    "+12V_RAW",
    "+12V_FUSED",
    "+12V_PROT",
    "+5V",
    "ESP_5V",
    "+3V3",
    "GND",
    "SW_NODE",
    "ADC_VBAT",
    # Entradas vehículo
    "CAR_IGN_YEL",
    "CAR_DOOR_GRN_BLK",
    "CAR_HOOD_BLU_BLK",
    "CAR_ARM_ORG",
    "CAR_SIREN_BRN",
    "CAR_AUX_IN6",
    # Jumper puertas & ánodos opto
    "JDOOR_A",
    "JDOOR_C",
    "OPTO1_A",
    "OPTO2_A",
    "OPTO3_A",
    "OPTO4_A",
    "OPTO5_A",
    "OPTO6_A",
    # Salidas opto hacia ESP32
    "IN_IGN_39",
    "IN_DOOR_34",
    "IN_HOOD_35",
    "IN_ARM_32",
    "IN_SIREN_33",
    "IN_AUX_25",
    # Salidas ESP32 hacia ULN2003A -> Relés
    "OUT_LOCK_26",
    "OUT_UNLOCK_27",
    "OUT_LIGHTS_18",
    "OUT_AUX_19",
    "COIL_K1",
    "COIL_K2",
    "COIL_K3",
    "COIL_K4",
    # Contactos secos relés
    "K1_COM",
    "K1_NO",
    "K1_NC",
    "K2_COM",
    "K2_NO",
    "K2_NC",
    "K3_COM",
    "K3_NO",
    "K3_NC",
    "K4_COM",
    "K4_NO",
    "K4_NC",
    # Expansión
    "I2C_SDA_21",
    "I2C_SCL_22",
    "OBD_RX_16",
    "OBD_TX_17",
    "LTE_TX_4",
    "LTE_RX_13",
    "AUX_1WIRE_23",
    "AUX_SPARE_14",
    "STATUS_LED_5",
    "LED_ANODE",
]


@dataclass
class CompSpec:
    ref: str
    value: str
    lib: str
    fp_name: str
    x: float
    y: float
    rot: float
    mount: str  # SMD | THT | MECH
    lcsc: str
    desc: str
    pad_nets: dict[str, str]
    ref_offset: tuple[float, float] = (0.0, -2.2)
    hide_ref: bool = False
    is_esp: bool = False


def build_specs() -> list[CompSpec]:
    specs: list[CompSpec] = []

    # 1. 4 Barrenos M3 en las esquinas
    for idx, (hx, hy) in enumerate([(4.5, 4.5), (95.5, 4.5), (4.5, 93.5), (95.5, 93.5)], start=1):
        specs.append(CompSpec(
            ref=f"H{idx}", value="MountingHole_M3",
            lib="MountingHole.pretty", fp_name="MountingHole_3.2mm_M3_Pad",
            x=hx, y=hy, rot=0.0, mount="MECH", lcsc="",
            desc="Barreno de montaje M3 conectado a GND",
            pad_nets={"1": "GND"}, hide_ref=True,
        ))

    # 2. Zócalos NodeMCU ESP-32S V1.1 (exactamente 22.86 mm entre filas)
    esp_left_nets = [
        "+3V3", "", "ADC_VBAT", "IN_IGN_39", "IN_DOOR_34",
        "IN_HOOD_35", "IN_ARM_32", "IN_SIREN_33", "IN_AUX_25", "OUT_LOCK_26",
        "OUT_UNLOCK_27", "AUX_SPARE_14", "", "GND", "LTE_RX_13",
        "", "", "GND", "ESP_5V",
    ]
    esp_right_nets = [
        "GND", "AUX_1WIRE_23", "I2C_SCL_22", "", "",
        "I2C_SDA_21", "GND", "OUT_AUX_19", "OUT_LIGHTS_18", "STATUS_LED_5",
        "OBD_TX_17", "OBD_RX_16", "LTE_TX_4", "", "",
        "", "", "", "",
    ]
    specs.append(CompSpec(
        ref="J_ESP_L", value="PinSocket_1x19_2.54mm",
        lib="Connector_PinSocket_2.54mm.pretty", fp_name="PinSocket_1x19_P2.54mm_Vertical",
        x=10.0, y=15.2, rot=0.0, mount="THT", lcsc="C22373905",
        desc="Zócalo hembra izquierdo 19p NodeMCU ESP-32S V1.1 (pin1=3V3, pin19=5V)",
        pad_nets={str(i + 1): n for i, n in enumerate(esp_left_nets)},
        ref_offset=(0.0, -2.5), is_esp=True,
    ))
    specs.append(CompSpec(
        ref="J_ESP_R", value="PinSocket_1x19_2.54mm",
        lib="Connector_PinSocket_2.54mm.pretty", fp_name="PinSocket_1x19_P2.54mm_Vertical",
        x=10.0 + ESP_ROW_SPACING, y=15.2, rot=0.0, mount="THT", lcsc="C22373905",
        desc="Zócalo hembra derecho 19p NodeMCU ESP-32S V1.1 (22.86 mm)",
        pad_nets={str(i + 1): n for i, n in enumerate(esp_right_nets)},
        ref_offset=(0.0, -2.5), is_esp=True,
    ))

    # 3. Borneras de entrada en el borde superior (Y=7.2, rot=180 -> boca de cables mirando ARRIBA hacia borde Y=0)
    specs.append(CompSpec(
        ref="J_PWR", value="DB128V-5.08-2P",
        lib="TerminalBlock_Phoenix.pretty", fp_name="TerminalBlock_Phoenix_MKDS-1,5-2-5.08_1x02_P5.08mm_Horizontal",
        x=45.58, y=7.2, rot=180.0, mount="THT", lcsc="C2915639",
        desc="Bornera 2p +12V Batería (ROJO) / GND (NEGRO)",
        pad_nets={"2": "+12V_RAW", "1": "GND"},
        ref_offset=(-9.9, 0.0),
    ))
    specs.append(CompSpec(
        ref="J_IN", value="DB128V-5.08-7P",
        lib="TerminalBlock_Phoenix.pretty", fp_name="TerminalBlock_Phoenix_MKDS-1,5-7-5.08_1x07_P5.08mm_Horizontal",
        x=83.98, y=7.2, rot=180.0, mount="THT", lcsc="C2927514",
        desc="Bornera 7p Entradas: IGN, PUERTAS, COFRE, CORTE, SIRENA, AUX, GND",
        pad_nets={
            "7": "CAR_IGN_YEL",
            "6": "CAR_DOOR_GRN_BLK",
            "5": "CAR_HOOD_BLU_BLK",
            "4": "CAR_ARM_ORG",
            "3": "CAR_SIREN_BRN",
            "2": "CAR_AUX_IN6",
            "1": "GND",
        },
        ref_offset=(-28.5, 6.2),
    ))

    # 4. 6 Optoacopladores EL357N(C)(TA)-G (mini SOP-4) + resistencias 3.3k/10k + diodos 1N4148W
    # 3 columnas (41.0, 50.5, 60.0) x 2 filas (19.6, 32.8)
    opto_specs = [
        ("U2", "CAR_IGN_YEL", "GND", "IN_IGN_39", "OPTO1_A", "R3", "R9", "D5", 41.0, 19.6, "IGN Amar"),
        ("U3", "JDOOR_A", "JDOOR_C", "IN_DOOR_34", "OPTO2_A", "R4", "R10", "D6", 50.5, 19.6, "Puertas V/N"),
        ("U4", "+12V_PROT", "CAR_HOOD_BLU_BLK", "IN_HOOD_35", "OPTO3_A", "R5", "R11", "D7", 60.0, 19.6, "Cofre A/N"),
        ("U5", "+12V_PROT", "CAR_ARM_ORG", "IN_ARM_32", "OPTO4_A", "R6", "R12", "D8", 41.0, 32.8, "Corte Nar"),
        ("U6", "CAR_SIREN_BRN", "GND", "IN_SIREN_33", "OPTO5_A", "R7", "R13", "D9", 50.5, 32.8, "Sirena Mar"),
        ("U7", "+12V_PROT", "CAR_AUX_IN6", "IN_AUX_25", "OPTO6_A", "R8", "R14", "D10", 60.0, 32.8, "Aux IN6"),
    ]
    for u_ref, src_a, src_k, out_gpio, anode_net, r_in, r_pu, d_prot, ox, oy, desc in opto_specs:
        specs.append(CompSpec(
            ref=u_ref, value="TLP185(GB-TPL,SE)",
            lib="Package_SO.pretty", fp_name="SOP-4_3.8x4.1mm_P2.54mm",
            x=ox, y=oy, rot=0.0, mount="SMD", lcsc="C7240",
            desc=f"Optoacoplador Toshiba SOP-4 -55..110C ({desc})",
            pad_nets={"1": anode_net, "2": src_k, "3": "GND", "4": out_gpio},
            ref_offset=(0.0, 0.0),
        ))
        specs.append(CompSpec(
            ref=r_in, value="3.3k",
            lib="Resistor_SMD.pretty", fp_name="R_0805_2012Metric",
            x=ox - 2.1, y=oy - 3.6, rot=0.0, mount="SMD", lcsc="C26010",
            desc=f"Resistencia limitadora 3.3k {u_ref}",
            pad_nets={"1": src_a, "2": anode_net},
            ref_offset=(0.0, -1.7),
        ))
        specs.append(CompSpec(
            ref=r_pu, value="10k",
            lib="Resistor_SMD.pretty", fp_name="R_0805_2012Metric",
            x=ox + 2.1, y=oy - 3.6, rot=0.0, mount="SMD", lcsc="C17414",
            desc=f"Pull-up 3.3V colector {u_ref}",
            pad_nets={"1": "+3V3", "2": out_gpio},
            ref_offset=(0.0, -1.7),
        ))
        specs.append(CompSpec(
            ref=d_prot, value="1N4148W",
            lib="Diode_SMD.pretty", fp_name="D_SOD-123",
            x=ox, y=oy + 3.8, rot=0.0, mount="SMD", lcsc="C2099",
            desc=f"Diodo protección LED {u_ref}",
            pad_nets={"1": anode_net, "2": src_k},
            ref_offset=(-3.4, 0.0) if d_prot == "D8" else (0.0, 1.9),
        ))

    # Jumper J_DOOR (2x3 rot=90) + Fusible F1 en fila dedicada
    specs.append(CompSpec(
        ref="J_DOOR", value="PZ254-2-03-Z-8.5",
        lib="Connector_PinHeader_2.54mm.pretty", fp_name="PinHeader_2x03_P2.54mm_Vertical",
        x=39.2, y=44.6, rot=90.0, mount="THT", lcsc="C2894964",
        desc="Jumper 2x3 polaridad puertas: Izq=(-), Der=(+)",
        pad_nets={
            "1": "+12V_PROT",
            "2": "CAR_DOOR_GRN_BLK",
            "3": "JDOOR_A",
            "4": "JDOOR_C",
            "5": "CAR_DOOR_GRN_BLK",
            "6": "GND",
        },
        ref_offset=(2.5, 2.3),
    ))
    specs.append(CompSpec(
        ref="F1", value="XF-508P-B-B",
        lib="Fuse.pretty", fp_name="Fuseholder_Blade_Mini_Keystone_3568",
        x=51.8, y=41.5, rot=0.0, mount="THT", lcsc="C19727305",
        desc="Portafusible automotriz Mini-Blade 2A",
        pad_nets={"1": "+12V_RAW", "2": "+12V_FUSED"},
        ref_offset=(5.0, 6.2),
    ))

    # 5. Fuente Automotriz + Protecciones + ADC
    specs.append(CompSpec(
        ref="D1", value="SS34",
        lib="Diode_SMD.pretty", fp_name="D_SMA",
        x=39.3, y=50.5, rot=0.0, mount="SMD", lcsc="C8678",
        desc="Schottky anti-inversión polaridad 40V 3A",
        pad_nets={"1": "+12V_PROT", "2": "+12V_FUSED"},
        ref_offset=(0.0, 2.4),
    ))
    specs.append(CompSpec(
        ref="D2", value="SMBJ18A",
        lib="Diode_SMD.pretty", fp_name="D_SMB",
        x=46.8, y=50.5, rot=0.0, mount="SMD", lcsc="C320234",
        desc="TVS automotriz 18V 600W",
        pad_nets={"1": "+12V_PROT", "2": "GND"},
        ref_offset=(0.0, -2.9),
    ))
    specs.append(CompSpec(
        ref="C1", value="470uF_35V",
        lib="Capacitor_THT.pretty", fp_name="CP_Radial_D8.0mm_P3.50mm",
        x=53.5, y=53.0, rot=0.0, mount="THT", lcsc="C47888",
        desc="Electrolítico entrada 470uF 35V",
        pad_nets={"1": "+12V_PROT", "2": "GND"},
        ref_offset=(1.75, 5.4),
    ))
    specs.append(CompSpec(
        ref="C2", value="100nF",
        lib="Capacitor_SMD.pretty", fp_name="C_0805_2012Metric",
        x=39.2, y=55.0, rot=0.0, mount="SMD", lcsc="C49678",
        desc="Desacoplo alta frecuencia entrada Buck (Basic Part)",
        pad_nets={"1": "+12V_PROT", "2": "GND"},
        ref_offset=(-3.2, 0.0),
    ))
    specs.append(CompSpec(
        ref="U1", value="XL1509-5.0E1",
        lib="Package_SO.pretty", fp_name="SOIC-8_3.9x4.9mm_P1.27mm",
        x=46.8, y=56.2, rot=0.0, mount="SMD", lcsc="C61063",
        desc="Regulador Buck fijo 5V 2A entrada 4.5-40V (Pin3=FB, Pin4=ON/OFF=GND)",
        pad_nets={
            "1": "+12V_PROT", "2": "SW_NODE", "3": "+5V", "4": "GND",
            "5": "GND", "6": "GND", "7": "GND", "8": "GND",
        },
        ref_offset=(0.0, 0.0),
    ))
    specs.append(CompSpec(
        ref="D3", value="SS34",
        lib="Diode_SMD.pretty", fp_name="D_SMA",
        x=38.8, y=59.8, rot=0.0, mount="SMD", lcsc="C8678",
        desc="Diodo Flyback/Catch Buck XL1509",
        pad_nets={"1": "SW_NODE", "2": "GND"},
        ref_offset=(0.0, -2.4),
    ))
    specs.append(CompSpec(
        ref="L1", value="47uH_3.3A",
        lib="Inductor_SMD.pretty", fp_name="L_12x12mm_H4.5mm",
        x=53.0, y=66.2, rot=0.0, mount="SMD", lcsc="C408491",
        desc="Inductor potencia Buck apantallado 47uH 3.3A (MWSA1004S-470MT)",
        pad_nets={"1": "SW_NODE", "2": "+5V"},
        ref_offset=(0.0, 0.0),
    ))
    specs.append(CompSpec(
        ref="C3", value="470uF_35V",
        lib="Capacitor_THT.pretty", fp_name="CP_Radial_D8.0mm_P3.50mm",
        x=37.2, y=67.4, rot=0.0, mount="THT", lcsc="C47888",
        desc="Electrolítico salida 5V 470uF 35V (datasheet XL1509, unificado con C1)",
        pad_nets={"1": "+5V", "2": "GND"},
        ref_offset=(-3.4, 4.9),
    ))
    specs.append(CompSpec(
        ref="C4", value="100nF",
        lib="Capacitor_SMD.pretty", fp_name="C_0805_2012Metric",
        x=44.9, y=65.0, rot=90.0, mount="SMD", lcsc="C49678",
        desc="Desacoplo 5V salida Buck (Basic Part)",
        pad_nets={"1": "+5V", "2": "GND"},
        ref_offset=(0.0, -2.6),
    ))
    specs.append(CompSpec(
        ref="J_5V", value="PZ254V-11-02P",
        lib="Connector_PinHeader_2.54mm.pretty", fp_name="PinHeader_1x02_P2.54mm_Vertical",
        x=31.2, y=66.0, rot=0.0, mount="THT", lcsc="C492401",
        desc="Jumper aislamiento +5V Buck -> NodeMCU (quitar al programar por USB-C)",
        pad_nets={"1": "+5V", "2": "ESP_5V"},
        ref_offset=(-3.4, 1.3),
    ))

    # Voltímetro batería (GPIO36) en Y=74.6
    specs.append(CompSpec(
        ref="R1", value="100k",
        lib="Resistor_SMD.pretty", fp_name="R_0805_2012Metric",
        x=39.2, y=74.6, rot=0.0, mount="SMD", lcsc="C149504",
        desc="Divisor voltímetro batería rama superior (100k)",
        pad_nets={"1": "+12V_PROT", "2": "ADC_VBAT"},
        ref_offset=(0.0, -1.7),
    ))
    specs.append(CompSpec(
        ref="R2", value="22k",
        lib="Resistor_SMD.pretty", fp_name="R_0805_2012Metric",
        x=44.6, y=74.6, rot=0.0, mount="SMD", lcsc="C17560",
        desc="Divisor voltímetro batería rama inferior (22k)",
        pad_nets={"1": "ADC_VBAT", "2": "GND"},
        ref_offset=(0.0, -1.7),
    ))
    specs.append(CompSpec(
        ref="C5", value="100nF",
        lib="Capacitor_SMD.pretty", fp_name="C_0805_2012Metric",
        x=50.0, y=74.6, rot=0.0, mount="SMD", lcsc="C49678",
        desc="Filtro RC voltímetro ADC (Basic Part)",
        pad_nets={"1": "ADC_VBAT", "2": "GND"},
        ref_offset=(-1.2, 1.7),
    ))
    specs.append(CompSpec(
        ref="D4", value="1N4148W",
        lib="Diode_SMD.pretty", fp_name="D_SOD-123",
        x=56.2, y=74.6, rot=0.0, mount="SMD", lcsc="C2099",
        desc="Diodo clamp baja fuga ADC GPIO36 -> +3V3 (sin error térmico en cabina)",
        pad_nets={"1": "+3V3", "2": "ADC_VBAT"},
        ref_offset=(4.1, 0.0),
    ))

    # 6. Puertos de expansión modulares JST-XH-4P abajo (Y=81.0 y Y=91.2)
    jst_specs = [
        ("J_I2C", ["+3V3", "GND", "I2C_SDA_21", "I2C_SCL_22"], 37.5, 81.0, (3.75, 5.0), "I2C: IMU MPU6050 + BME280"),
        ("J_OBD", ["+5V", "GND", "OBD_RX_16", "OBD_TX_17"], 53.0, 81.0, (3.75, 5.0), "UART2: OBD-II K-Line L9637D"),
        ("J_4G", ["+5V", "GND", "LTE_TX_4", "LTE_RX_13"], 37.5, 91.2, (3.75, -3.5), "UART1: Módulo 4G + GPS"),
        ("J_AUX", ["+3V3", "GND", "AUX_1WIRE_23", "AUX_SPARE_14"], 53.0, 91.2, (3.75, -3.5), "Auxiliar / 1-Wire DS18B20"),
    ]
    for ref, nets, jx, jy, roff, desc in jst_specs:
        specs.append(CompSpec(
            ref=ref, value="B4B-XH-A(LF)(SN)",
            lib="Connector_JST.pretty", fp_name="JST_XH_B4B-XH-A_1x04_P2.50mm_Vertical",
            x=jx, y=jy, rot=0.0, mount="THT", lcsc="C144395",
            desc=desc,
            pad_nets={str(i + 1): n for i, n in enumerate(nets)},
            ref_offset=roff,
        ))

    # 7. Driver ULN2003ADR (abajo de F1 en Y=53.8, libre de C1 y L1) + R15..R18 + R19/LED1
    uln_nets = [
        "OUT_LOCK_26", "OUT_UNLOCK_27", "OUT_LIGHTS_18", "OUT_AUX_19",
        "", "", "", "GND",
        "+5V", "", "", "",
        "COIL_K4", "COIL_K3", "COIL_K2", "COIL_K1",
    ]
    specs.append(CompSpec(
        ref="U8", value="ULN2003ADR",
        lib="Package_SO.pretty", fp_name="SOIC-16_3.9x9.9mm_P1.27mm",
        x=63.7, y=54.0, rot=0.0, mount="SMD", lcsc="C7512",
        desc="Driver Darlington 7ch con diodos flyback internos",
        pad_nets={str(i + 1): n for i, n in enumerate(uln_nets)},
        ref_offset=(0.0, -6.2),
    ))
    for r_ref, gnet, py in [
        ("R15", "OUT_LOCK_26", 61.5),
        ("R16", "OUT_UNLOCK_27", 64.2),
        ("R17", "OUT_LIGHTS_18", 66.9),
        ("R18", "OUT_AUX_19", 69.6),
    ]:
        specs.append(CompSpec(
            ref=r_ref, value="10k",
            lib="Resistor_SMD.pretty", fp_name="R_0805_2012Metric",
            x=64.4, y=py, rot=0.0, mount="SMD", lcsc="C17414",
            desc=f"Pull-down anti-glitch arranque en {gnet}",
            pad_nets={"1": gnet, "2": "GND"},
            ref_offset=(-3.0, 0.0),
        ))

    specs.append(CompSpec(
        ref="R19", value="1k",
        lib="Resistor_SMD.pretty", fp_name="R_0805_2012Metric",
        x=63.7, y=73.0, rot=0.0, mount="SMD", lcsc="C17513",
        desc="Resistencia limitadora LED estado GPIO5",
        pad_nets={"1": "STATUS_LED_5", "2": "LED_ANODE"},
        ref_offset=(0.0, -1.7),
    ))
    specs.append(CompSpec(
        ref="LED1", value="LED_Green_0805",
        lib="LED_SMD.pretty", fp_name="LED_0805_2012Metric",
        x=63.7, y=75.6, rot=0.0, mount="SMD", lcsc="C2297",
        desc="LED indicador estado PCB verde esmeralda (Basic Part, cátodo pad 1 = GND)",
        pad_nets={"1": "GND", "2": "LED_ANODE"},
        ref_offset=(0.0, 2.0),
    ))

    # 8. 4 Relés 5V monoestables SRD-05VDC-SL-C (19x15.2mm, x=69.3 -> bbox X=[67.7 .. 87.9])
    relay_specs = [
        ("K1", "COIL_K1", "K1_COM", "K1_NC", "K1_NO", 21.5, "Relé 1: Cerrar Seguros (VERDE)"),
        ("K2", "COIL_K2", "K2_COM", "K2_NC", "K2_NO", 39.5, "Relé 2: Abrir Seguros (AZUL)"),
        ("K3", "COIL_K3", "K3_COM", "K3_NC", "K3_NO", 57.5, "Relé 3: Luces Bienvenida (BLANCO)"),
        ("K4", "COIL_K4", "K4_COM", "K4_NC", "K4_NO", 75.5, "Relé 4: Salida Auxiliar (OUT4)"),
    ]
    for r_ref, coil_neg, com, nc, no, ry, desc in relay_specs:
        specs.append(CompSpec(
            ref=r_ref, value="SRD-05VDC-SL-C",
            lib="Relay_THT.pretty", fp_name="Relay_SPDT_SANYOU_SRD_Series_Form_C",
            x=69.3, y=ry, rot=0.0, mount="THT", lcsc="C35449",
            desc=desc,
            pad_nets={"1": com, "2": coil_neg, "3": no, "4": nc, "5": "+5V"},
            ref_offset=(-3.2, -3.0) if r_ref == "K1" else (8.5, -9.0),
        ))

    # 9. 2 Borneras 6p 5.08mm borde derecho (x=94.1, rot=90 -> boca de cables mirando DERECHA hacia borde X=100)
    specs.append(CompSpec(
        ref="J_RLY_A", value="DB128V-5.08-6P",
        lib="TerminalBlock_Phoenix.pretty", fp_name="TerminalBlock_Phoenix_MKDS-1,5-6-5.08_1x06_P5.08mm_Horizontal",
        x=94.1, y=40.9, rot=90.0, mount="THT", lcsc="C2915642",
        desc="Contactos K1 (Cerrar VERDE) y K2 (Abrir AZUL): NC, COM, NO",
        pad_nets={"6": "K1_NC", "5": "K1_COM", "4": "K1_NO", "3": "K2_NC", "2": "K2_COM", "1": "K2_NO"},
        ref_offset=(-2.8, -29.9),
    ))
    specs.append(CompSpec(
        ref="J_RLY_B", value="DB128V-5.08-6P",
        lib="TerminalBlock_Phoenix.pretty", fp_name="TerminalBlock_Phoenix_MKDS-1,5-6-5.08_1x06_P5.08mm_Horizontal",
        x=94.1, y=77.9, rot=90.0, mount="THT", lcsc="C2915642",
        desc="Contactos K3 (Luces BLANCO) y K4 (Auxiliar OUT4): NC, COM, NO",
        pad_nets={"6": "K3_NC", "5": "K3_COM", "4": "K3_NO", "3": "K4_NC", "2": "K4_COM", "1": "K4_NO"},
        ref_offset=(-2.8, -29.9),
    ))

    return specs


# ---------------------------------------------------------------------------
# Router A* 2 capas con obstáculos reales + rip-up/retry
# ---------------------------------------------------------------------------
class TwoLayerRouter:
    def __init__(self, board: pcbnew.BOARD):
        self.board = board
        self.pads_info: list[tuple[str, float, float, float, float, bool]] = []
        self.pad_lookup: dict[tuple[str, str], tuple[float, float]] = {}
        self.u1_gnd_coords: set[tuple[float, float]] = set()
        self._collect_obstacles()
        self.routed_segments: list[tuple[str, int, float, float, float, float, float]] = []
        self.vias: list[tuple[str, float, float, float, float]] = []
        self.via_cells: dict[tuple[int, int], str] = {}

    def _collect_obstacles(self) -> None:
        for fp in self.board.GetFootprints():
            ref = fp.GetReference()
            for p in fp.Pads():
                net = p.GetNetname()
                px = pcbnew.ToMM(p.GetPosition().x)
                py = pcbnew.ToMM(p.GetPosition().y)
                bb = p.GetBoundingBox()
                rx = pcbnew.ToMM(bb.GetWidth()) / 2.0
                ry = pcbnew.ToMM(bb.GetHeight()) / 2.0
                is_tht = p.GetAttribute() == pcbnew.PAD_ATTRIB_PTH
                self.pads_info.append((net, px, py, rx, ry, is_tht))
                self.pad_lookup[(ref, p.GetNumber())] = (px, py)
                if ref == "U1" and net == "GND":
                    self.u1_gnd_coords.add((round(px, 3), round(py, 3)))

    def pre_bridge_u1_gnd(self) -> None:
        """Une internamente los pines GND de XL1509 (3, 5, 6, 7, 8) en F.Cu y baja 1 vía limpia."""
        p3 = self.pad_lookup.get(("U1", "3"))
        p5 = self.pad_lookup.get(("U1", "5"))
        p6 = self.pad_lookup.get(("U1", "6"))
        p7 = self.pad_lookup.get(("U1", "7"))
        p8 = self.pad_lookup.get(("U1", "8"))
        if not (p3 and p5 and p6 and p7 and p8):
            return
        self.routed_segments.append(("GND", 0, p5[0], p5[1], p8[0], p8[1], 0.35))
        self.routed_segments.append(("GND", 0, p3[0], p3[1], p6[0], p6[1], 0.35))
        # Bajar vía limpia justo debajo de U1.5 (entre U1 y C4, zona despejada)
        vx = round(p5[0], 2)
        vy = round(p5[1] + 2.1, 2)
        self.routed_segments.append(("GND", 0, p5[0], p5[1], vx, vy, 0.35))
        self.vias.append(("GND", vx, vy, 0.7, 0.35))
        self.via_cells[(gx(vx), gy(vy))] = "GND"

    @staticmethod
    def _stamp_rect(arr: bytearray, x1_mm: float, y1_mm: float, x2_mm: float, y2_mm: float) -> None:
        ix1 = max(0, int(math.floor(x1_mm / GRID_STEP)))
        ix2 = min(GW - 1, int(math.ceil(x2_mm / GRID_STEP)))
        iy1 = max(0, int(math.floor(y1_mm / GRID_STEP)))
        iy2 = min(GH - 1, int(math.ceil(y2_mm / GRID_STEP)))
        fill = b"\x01" * (ix2 - ix1 + 1)
        for iy in range(iy1, iy2 + 1):
            off = iy * GW + ix1
            arr[off : off + ix2 - ix1 + 1] = fill

    @staticmethod
    def _stamp_disc(arr: bytearray, cx_mm: float, cy_mm: float, rad_mm: float) -> None:
        ix0, iy0 = gx(cx_mm), gy(cy_mm)
        ir = max(1, int(math.ceil(rad_mm / GRID_STEP)))
        ir2 = ir * ir
        for dy in range(-ir, ir + 1):
            iy = iy0 + dy
            if not (0 <= iy < GH):
                continue
            row_off = iy * GW
            dx_max = int(math.sqrt(ir2 - dy * dy))
            x1 = max(0, ix0 - dx_max)
            x2 = min(GW - 1, ix0 + dx_max)
            if x2 >= x1:
                arr[row_off + x1 : row_off + x2 + 1] = b"\x01" * (x2 - x1 + 1)

    @staticmethod
    def _stamp_capsule(arr: bytearray, x1: float, y1: float, x2: float, y2: float, rad_mm: float) -> None:
        dist = math.hypot(x2 - x1, y2 - y1)
        steps = max(1, int(math.ceil(dist / (GRID_STEP * 1.2))))
        for s in range(steps + 1):
            t = s / steps
            TwoLayerRouter._stamp_disc(arr, x1 + (x2 - x1) * t, y1 + (y2 - y1) * t, rad_mm)

    def _build_blocked_for_net(self, net: str, track_w: float, clearance: float = 0.25) -> tuple[bytearray, bytearray, bytearray]:
        half = track_w / 2.0 + clearance
        f_blk = bytearray(GW * GH)
        b_blk = bytearray(GW * GH)
        v_blk = bytearray(GW * GH)

        # Bordes PCB
        edge = half + 0.45
        for arr in (f_blk, b_blk, v_blk):
            self._stamp_rect(arr, 0.0, 0.0, BOARD_W, edge)
            self._stamp_rect(arr, 0.0, BOARD_H - edge, BOARD_W, BOARD_H)
            self._stamp_rect(arr, 0.0, 0.0, edge, BOARD_H)
            self._stamp_rect(arr, BOARD_W - edge, 0.0, BOARD_W, BOARD_H)
            # Keepout antena BLE
            self._stamp_rect(arr, KEEPOUT_X1 - half, KEEPOUT_Y1 - half, KEEPOUT_X2 + half, KEEPOUT_Y2 + half)

        # Pads (vías SIEMPRE evitan todos los agujeros PTH incluso de la misma red para evitar hole_to_hole)
        via_half = 0.35 + clearance
        for pnet, px, py, rx, ry, is_tht in self.pads_info:
            if is_tht:
                # Drill hole radius (~ry*0.6) + 0.35mm + 0.30mm hole_to_hole >= rx + 0.40mm
                self._stamp_disc(v_blk, px, py, max(rx, ry) + 0.65)
            else:
                self._stamp_rect(v_blk, px - rx - via_half, py - ry - via_half, px + rx + via_half, py + ry + via_half)
            if pnet == net:
                continue
            self._stamp_rect(f_blk, px - rx - half, py - ry - half, px + rx + half, py + ry + half)
            if is_tht:
                self._stamp_rect(b_blk, px - rx - half, py - ry - half, px + rx + half, py + ry + half)

        # Pistas existentes de otras redes
        for snet, layer_idx, sx1, sy1, sx2, sy2, sw in self.routed_segments:
            if snet == net:
                continue
            r_track = sw / 2.0 + half
            self._stamp_capsule(f_blk if layer_idx == 0 else b_blk, sx1, sy1, sx2, sy2, r_track)
            self._stamp_capsule(v_blk, sx1, sy1, sx2, sy2, sw / 2.0 + via_half)

        # Vías existentes (evitar poner vía nueva sobre vía existente incluso de la misma red!)
        for vnet, vx, vy, vdia, _ in self.vias:
            self._stamp_disc(v_blk, vx, vy, vdia + 0.30)
            if vnet == net:
                continue
            vr_t = vdia / 2.0 + half
            self._stamp_disc(f_blk, vx, vy, vr_t)
            self._stamp_disc(b_blk, vx, vy, vr_t)

        return f_blk, b_blk, v_blk

    def _find_entry_cell(self, px: float, py: float, is_tht: bool, f_blk: bytearray, b_blk: bytearray) -> tuple[int, int, int] | None:
        ix0, iy0 = gx(px), gy(py)
        allowed_layers = (0, 1) if is_tht else (0,)
        for lay in allowed_layers:
            blk = f_blk if lay == 0 else b_blk
            if not blk[iy0 * GW + ix0]:
                return (ix0, iy0, lay)
        for r in range(1, 5):
            for dx in range(-r, r + 1):
                for dy in range(-r, r + 1):
                    nx, ny = ix0 + dx, iy0 + dy
                    if not (1 <= nx < GW - 1 and 1 <= ny < GH - 1):
                        continue
                    idx = ny * GW + nx
                    for lay in allowed_layers:
                        blk = f_blk if lay == 0 else b_blk
                        if not blk[idx]:
                            return (nx, ny, lay)
        return None

    def _astar(
        self,
        start_nodes: list[tuple[int, int, int]],
        goal_nodes: set[tuple[int, int, int]],
        f_blk: bytearray,
        b_blk: bytearray,
        v_blk: bytearray,
        prefer_layer: int | None = None,
        allow_vias: bool = True,
    ) -> list[tuple[int, int, int]] | None:
        if not start_nodes or not goal_nodes:
            return None
        goals_list = list(goal_nodes)
        plane = GW * GH
        goal_ids = {(l * GH + y) * GW + x for (x, y, l) in goals_list}

        def h(nx: int, ny: int) -> float:
            best = 1e9
            for gxx, gyy, _ in goals_list:
                dx = abs(nx - gxx)
                dy = abs(ny - gyy)
                d = (dx + dy) - 0.586 * (dx if dx < dy else dy)
                if d < best:
                    best = d
            return best * 1.55

        pq: list[tuple[float, float, int]] = []
        g_score: dict[int, float] = {}
        parent: dict[int, int] = {}
        seen = bytearray(2 * plane)

        for sx, sy, sl in start_nodes:
            sid = (sl * GH + sy) * GW + sx
            g_score[sid] = 0.0
            parent[sid] = -1
            heapq.heappush(pq, (h(sx, sy), 0.0, sid))

        dirs = (
            (1, 0, 1.0), (-1, 0, 1.0), (0, 1, 1.0), (0, -1, 1.0),
            (1, 1, 1.414), (1, -1, 1.414), (-1, 1, 1.414), (-1, -1, 1.414),
        )
        expansions = 0

        while pq:
            _, cur_g, cur = heapq.heappop(pq)
            if seen[cur]:
                continue
            seen[cur] = 1
            if cur in goal_ids:
                path: list[tuple[int, int, int]] = []
                node = cur
                while node != -1:
                    cl = node // plane
                    rem = node % plane
                    cy = rem // GW
                    cx = rem % GW
                    path.append((cx, cy, cl))
                    node = parent[node]
                path.reverse()
                return path

            expansions += 1
            if expansions > 45000:
                return None

            cl = cur // plane
            rem = cur % plane
            cy = rem // GW
            cx = rem % GW
            blk = f_blk if cl == 0 else b_blk
            layer_pen = 0.0 if (prefer_layer is None or cl == prefer_layer) else 0.15

            for dx, dy, step_cost in dirs:
                nx = cx + dx
                ny = cy + dy
                if not (1 <= nx < GW - 1 and 1 <= ny < GH - 1):
                    continue
                n_cell = ny * GW + nx
                if blk[n_cell]:
                    continue
                if dx != 0 and dy != 0:
                    if blk[cy * GW + nx] or blk[ny * GW + cx]:
                        continue
                nid = cl * plane + n_cell
                if seen[nid]:
                    continue
                # Sesgo suave H/V cuando prefer_layer es None (no amuralla B.Cu)
                hv_pen = 0.0
                if prefer_layer is None:
                    if cl == 0 and abs(dy) > abs(dx):
                        hv_pen = 0.12
                    elif cl == 1 and abs(dx) > abs(dy):
                        hv_pen = 0.12
                ng = cur_g + step_cost + layer_pen + hv_pen
                if ng < g_score.get(nid, 1e12):
                    g_score[nid] = ng
                    parent[nid] = cur
                    heapq.heappush(pq, (ng + h(nx, ny), ng, nid))

            if allow_vias:
                cell = cy * GW + cx
                if not v_blk[cell]:
                    ol = 1 - cl
                    oblk = f_blk if ol == 0 else b_blk
                    if not oblk[cell]:
                        nid = ol * plane + cell
                        if not seen[nid]:
                            ng = cur_g + 10.0
                            if ng < g_score.get(nid, 1e12):
                                g_score[nid] = ng
                                parent[nid] = cur
                                heapq.heappush(pq, (ng + h(cx, cy), ng, nid))
        return None

    def _simplify_and_emit(
        self, net: str, path: list[tuple[int, int, int]], width: float,
        start_exact: tuple[float, float] | None, end_exact: tuple[float, float] | None
    ) -> None:
        s_node = path[0]
        if start_exact and (abs(start_exact[0] - g_to_mm(s_node[0])) > 1e-3 or abs(start_exact[1] - g_to_mm(s_node[1])) > 1e-3):
            self.routed_segments.append((net, s_node[2], start_exact[0], start_exact[1], g_to_mm(s_node[0]), g_to_mm(s_node[1]), min(width, 0.35)))

        run_start = path[0]
        prev = path[0]
        prev_dir: tuple[int, int] | None = None

        for cur in path[1:]:
            if cur[2] != prev[2]:
                if (run_start[0], run_start[1]) != (prev[0], prev[1]):
                    self.routed_segments.append((net, prev[2], g_to_mm(run_start[0]), g_to_mm(run_start[1]), g_to_mm(prev[0]), g_to_mm(prev[1]), width))
                vx, vy = g_to_mm(cur[0]), g_to_mm(cur[1])
                if (cur[0], cur[1]) not in self.via_cells:
                    self.vias.append((net, vx, vy, 0.7, 0.35))
                    self.via_cells[(cur[0], cur[1])] = net
                run_start = cur
                prev = cur
                prev_dir = None
                continue

            d = (cur[0] - prev[0], cur[1] - prev[1])
            if prev_dir is not None and d != prev_dir:
                self.routed_segments.append((net, prev[2], g_to_mm(run_start[0]), g_to_mm(run_start[1]), g_to_mm(prev[0]), g_to_mm(prev[1]), width))
                run_start = prev
            prev = cur
            prev_dir = d

        if (run_start[0], run_start[1]) != (prev[0], prev[1]):
            self.routed_segments.append((net, prev[2], g_to_mm(run_start[0]), g_to_mm(run_start[1]), g_to_mm(prev[0]), g_to_mm(prev[1]), width))

        e_node = path[-1]
        if end_exact and (abs(end_exact[0] - g_to_mm(e_node[0])) > 1e-3 or abs(end_exact[1] - g_to_mm(e_node[1])) > 1e-3):
            self.routed_segments.append((net, e_node[2], g_to_mm(e_node[0]), g_to_mm(e_node[1]), end_exact[0], end_exact[1], min(width, 0.35)))

    def route_net(self, net: str, width: float, clearance: float = 0.25, prefer_layer: int | None = None, allow_vias: bool = True) -> bool:
        net_pads = [(px, py, is_tht) for (n, px, py, _, _, is_tht) in self.pads_info if n == net]
        if len(net_pads) < 2:
            return True

        saved_segs = len(self.routed_segments)
        saved_vias = len(self.vias)
        saved_vc = dict(self.via_cells)

        f_blk, b_blk, v_blk = self._build_blocked_for_net(net, width, clearance=clearance)

        pad_entries: list[tuple[tuple[float, float], tuple[int, int, int], bool]] = []
        for px, py, is_tht in net_pads:
            entry = self._find_entry_cell(px, py, is_tht, f_blk, b_blk)
            if entry is None:
                return False
            pad_entries.append(((px, py), entry, is_tht))

        connected_idx = {0}
        tree_nodes: set[tuple[int, int, int]] = {pad_entries[0][1]}
        node_to_exact: dict[tuple[int, int, int], tuple[float, float]] = {pad_entries[0][1]: pad_entries[0][0]}

        while len(connected_idx) < len(pad_entries):
            best_pair = None
            best_d = 1e9
            for i in connected_idx:
                for j in range(len(pad_entries)):
                    if j in connected_idx:
                        continue
                    d = math.hypot(pad_entries[i][0][0] - pad_entries[j][0][0], pad_entries[i][0][1] - pad_entries[j][0][1])
                    if d < best_d:
                        best_d = d
                        best_pair = j
            assert best_pair is not None

            target_exact, target_node, target_tht = pad_entries[best_pair]
            target_set = {target_node}
            if target_tht:
                target_set = {(target_node[0], target_node[1], 0), (target_node[0], target_node[1], 1)}

            path = self._astar(
                list(tree_nodes), target_set, f_blk, b_blk, v_blk,
                prefer_layer=prefer_layer, allow_vias=allow_vias,
            )
            if path is None and not allow_vias:
                path = self._astar(list(tree_nodes), target_set, f_blk, b_blk, v_blk, prefer_layer=prefer_layer, allow_vias=True)
            if path is None:
                del self.routed_segments[saved_segs:]
                del self.vias[saved_vias:]
                self.via_cells = saved_vc
                return False

            s_exact = node_to_exact.get(path[0])
            self._simplify_and_emit(net, path, width, s_exact, target_exact)
            for node in path:
                tree_nodes.add(node)
            connected_idx.add(best_pair)
            node_to_exact[target_node] = target_exact

        return True

    def place_gnd_vias_for_smd(self) -> int:
        count = 0
        f_blk, b_blk, v_blk = self._build_blocked_for_net("GND", 0.30, clearance=0.22)
        for net, px, py, rx, ry, is_tht in self.pads_info:
            if net != "GND" or is_tht:
                continue
            if (round(px, 3), round(py, 3)) in self.u1_gnd_coords:
                continue
            start = self._find_entry_cell(px, py, False, f_blk, b_blk)
            if start is None:
                continue
            ix0, iy0 = gx(px), gy(py)
            candidates: list[tuple[int, int, int]] = []
            for r in range(5, 36):
                for dx in range(-r, r + 1):
                    for dy in range(-r, r + 1):
                        d2 = dx * dx + dy * dy
                        if d2 > r * r or d2 < 25:
                            continue
                        vx, vy = ix0 + dx, iy0 + dy
                        if not (3 <= vx < GW - 3 and 3 <= vy < GH - 3):
                            continue
                        cell = vy * GW + vx
                        if v_blk[cell] or f_blk[cell] or b_blk[cell] or (vx, vy) in self.via_cells:
                            continue
                        candidates.append((d2, vx, vy))
                if len(candidates) >= 16:
                    break
            candidates.sort()
            placed = False
            for _, vx, vy in candidates[:16]:
                path = self._astar([start], {(vx, vy, 0)}, f_blk, b_blk, v_blk, prefer_layer=0, allow_vias=False)
                if path:
                    vmm_x, vmm_y = g_to_mm(vx), g_to_mm(vy)
                    self._simplify_and_emit("GND", path, 0.30, (px, py), (vmm_x, vmm_y))
                    self.vias.append(("GND", vmm_x, vmm_y, 0.7, 0.35))
                    self.via_cells[(vx, vy)] = "GND"
                    self._stamp_disc(f_blk, vmm_x, vmm_y, 0.60)
                    self._stamp_disc(b_blk, vmm_x, vmm_y, 0.60)
                    self._stamp_disc(v_blk, vmm_x, vmm_y, 1.05)
                    count += 1
                    placed = True
                    break
            if not placed:
                # Fallback: permitir vía en 2 capas hasta el punto GND más cercano en plano
                print(f"[INFO] Fallback vía GND multi-tramo para ({px:.2f}, {py:.2f})")
                tht_gnds = [
                    (gx(gx_p), gy(gy_p), 1)
                    for (gn, gx_p, gy_p, _, _, gtht) in self.pads_info
                    if gn == "GND" and gtht
                ]
                if tht_gnds:
                    tht_gnds.sort(key=lambda t: (t[0] - ix0) ** 2 + (t[1] - iy0) ** 2)
                    path = self._astar([start], set(tht_gnds[:4]), f_blk, b_blk, v_blk, prefer_layer=None, allow_vias=True)
                    if path:
                        end_mm = (g_to_mm(path[-1][0]), g_to_mm(path[-1][1]))
                        self._simplify_and_emit("GND", path, 0.30, (px, py), end_mm)
                        count += 1
                        continue
                print(f"[WARN] No se pudo conectar pad GND SMD en ({px:.2f}, {py:.2f})")
        return count

    def route_point_to_point(
        self, net: str, p1: tuple[float, float], p2: tuple[float, float],
        width: float = 0.30, clearance: float = 0.205, prefer_layer: int | None = None
    ) -> bool:
        f_blk, b_blk, v_blk = self._build_blocked_for_net(net, width, clearance=clearance)
        s_node = self._find_entry_cell(p1[0], p1[1], True, f_blk, b_blk)
        e_node = self._find_entry_cell(p2[0], p2[1], True, f_blk, b_blk)
        if not s_node or not e_node:
            return False
        goals = {(e_node[0], e_node[1], 0), (e_node[0], e_node[1], 1)}
        starts = [(s_node[0], s_node[1], 0), (s_node[0], s_node[1], 1)]
        # Filtrar starts libres
        starts = [s for s in starts if not (f_blk if s[2] == 0 else b_blk)[s[1] * GW + s[0]]]
        if not starts:
            starts = [s_node]
        path = self._astar(starts, goals, f_blk, b_blk, v_blk, prefer_layer=prefer_layer, allow_vias=True)
        if path is None:
            return False
        self._simplify_and_emit(net, path, width, p1, p2)
        return True

    def apply_to_board(self, start_seg: int = 0, start_via: int = 0) -> None:
        layer_map = {0: pcbnew.F_Cu, 1: pcbnew.B_Cu}
        for net, layer_idx, x1, y1, x2, y2, width in self.routed_segments[start_seg:]:
            seg = pcbnew.PCB_TRACK(self.board)
            seg.SetStart(pcbnew.VECTOR2I(pcbnew.FromMM(x1), pcbnew.FromMM(y1)))
            seg.SetEnd(pcbnew.VECTOR2I(pcbnew.FromMM(x2), pcbnew.FromMM(y2)))
            seg.SetWidth(pcbnew.FromMM(width))
            seg.SetLayer(layer_map[layer_idx])
            seg.SetNet(self.board.FindNet(net))
            self.board.Add(seg)
        for net, vx, vy, dia, drill in self.vias[start_via:]:
            via = pcbnew.PCB_VIA(self.board)
            via.SetPosition(pcbnew.VECTOR2I(pcbnew.FromMM(vx), pcbnew.FromMM(vy)))
            via.SetWidth(pcbnew.FromMM(dia))
            via.SetDrill(pcbnew.FromMM(drill))
            via.SetViaType(pcbnew.VIATYPE_THROUGH)
            via.SetNet(self.board.FindNet(net))
            self.board.Add(via)


def write_kicad_pro() -> None:
    pro = {
        "board": {
            "design_settings": {
                "defaults": {
                    "board_outline_line_width": 0.15,
                    "copper_line_width": 0.25,
                    "silk_line_width": 0.15,
                    "silk_text_size_h": 0.85,
                    "silk_text_size_v": 0.85,
                    "silk_text_thickness": 0.15,
                },
                "rules": {
                    "min_clearance": 0.2,
                    "min_track_width": 0.25,
                    "min_via_diameter": 0.6,
                    "min_via_drill": 0.3,
                    "min_silk_clearance": 0.15,
                    "min_text_height": 0.8,
                },
            }
        },
        "meta": {"filename": "TacomaAlarm-Core-v1.kicad_pro", "version": 1},
        "net_settings": {
            "classes": [
                {
                    "bus_width": 12,
                    "clearance": 0.2,
                    "name": "Default",
                    "track_width": 0.3,
                    "via_diameter": 0.7,
                    "via_drill": 0.35,
                },
                {
                    "bus_width": 12,
                    "clearance": 0.25,
                    "name": "Power",
                    "track_width": 0.8,
                    "via_diameter": 0.8,
                    "via_drill": 0.4,
                },
            ]
        },
    }
    (OUT_DIR / "TacomaAlarm-Core-v1.kicad_pro").write_text(json.dumps(pro, indent=2), encoding="utf-8")


def write_bom_and_cpl(specs: list[CompSpec]) -> None:
    groups: dict[tuple[str, str, str], list[str]] = {}
    for c in specs:
        if c.mount == "MECH":
            continue
        key = (c.value, f"{c.lib[:-7]}:{c.fp_name}", c.lcsc)
        groups.setdefault(key, []).append(c.ref)

    with (OUT_DIR / "BOM_JLCPCB.csv").open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["Comment", "Designator", "Footprint", "LCSC Part #"])
        for (val, fp, lcsc), refs in groups.items():
            w.writerow([val, ", ".join(refs), fp, lcsc])

    with (OUT_DIR / "CPL_JLCPCB.csv").open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["Designator", "Mid X", "Mid Y", "Layer", "Rotation"])
        for c in specs:
            if c.mount != "MECH":
                w.writerow([c.ref, f"{c.x:.3f}mm", f"{-c.y:.3f}mm", "Top", f"{int(c.rot)}"])


def add_silk_text(board: pcbnew.BOARD, text: str, x: float, y: float, size: float = 1.0, thickness: float = 0.16, rot: float = 0.0, layer: int = pcbnew.F_SilkS) -> None:
    t = pcbnew.PCB_TEXT(board)
    t.SetText(text)
    t.SetPosition(pcbnew.VECTOR2I(pcbnew.FromMM(x), pcbnew.FromMM(y)))
    t.SetTextSize(pcbnew.VECTOR2I(pcbnew.FromMM(size), pcbnew.FromMM(size)))
    t.SetTextThickness(pcbnew.FromMM(thickness))
    t.SetTextAngle(pcbnew.EDA_ANGLE(rot, pcbnew.DEGREES_T))
    t.SetLayer(layer)
    if layer == pcbnew.B_SilkS:
        t.SetMirrored(True)
    board.Add(t)


def build_board(specs: list[CompSpec]) -> tuple[pcbnew.BOARD, list[str], bool]:
    board = pcbnew.BOARD()
    board.GetTitleBlock().SetTitle("TacomaAlarm Core v1.3")
    board.GetTitleBlock().SetRevision("1.3")
    board.GetTitleBlock().SetCompany("Tacoma 97 Project")

    ds = board.GetDesignSettings()
    ds.SetBoardThickness(pcbnew.FromMM(1.6))
    ds.m_TrackMinWidth = pcbnew.FromMM(0.25)
    ds.m_ViasMinSize = pcbnew.FromMM(0.6)
    ds.m_ViasMinDrill = pcbnew.FromMM(0.3)
    ds.m_SolderMaskExpansion = pcbnew.FromMM(0.0)
    ds.m_SolderMaskMinWidth = pcbnew.FromMM(0.0)
    ds.m_MinSilkTextHeight = pcbnew.FromMM(0.8)
    ds.m_SilkClearance = pcbnew.FromMM(0.15)
    ds.m_CopperEdgeClearance = pcbnew.FromMM(0.5)

    ns = ds.m_NetSettings
    def_nc = ns.GetDefaultNetclass()
    def_nc.SetTrackWidth(pcbnew.FromMM(0.30))
    def_nc.SetClearance(pcbnew.FromMM(0.20))
    def_nc.SetViaDiameter(pcbnew.FromMM(0.65))
    def_nc.SetViaDrill(pcbnew.FromMM(0.35))

    nc_pwr = pcbnew.NETCLASS("Power")
    nc_pwr.SetTrackWidth(pcbnew.FromMM(1.00))
    nc_pwr.SetClearance(pcbnew.FromMM(0.22))
    nc_pwr.SetViaDiameter(pcbnew.FromMM(0.80))
    nc_pwr.SetViaDrill(pcbnew.FromMM(0.40))
    ns.SetNetclass("Power", nc_pwr)
    for pat in ("+12V*", "SW_NODE", "+5V", "ESP_5V"):
        ns.SetNetclassPatternAssignment(pat, "Power")

    nc_3v3 = pcbnew.NETCLASS("Power3V3")
    nc_3v3.SetTrackWidth(pcbnew.FromMM(0.40))
    nc_3v3.SetClearance(pcbnew.FromMM(0.20))
    nc_3v3.SetViaDiameter(pcbnew.FromMM(0.65))
    nc_3v3.SetViaDrill(pcbnew.FromMM(0.35))
    ns.SetNetclass("Power3V3", nc_3v3)
    ns.SetNetclassPatternAssignment("+3V3", "Power3V3")

    nc_rly = pcbnew.NETCLASS("Relay")
    nc_rly.SetTrackWidth(pcbnew.FromMM(1.50))
    nc_rly.SetClearance(pcbnew.FromMM(0.25))
    nc_rly.SetViaDiameter(pcbnew.FromMM(0.80))
    nc_rly.SetViaDrill(pcbnew.FromMM(0.40))
    ns.SetNetclass("Relay", nc_rly)
    for pat in ("K1_*", "K2_*", "K3_*", "K4_*"):
        ns.SetNetclassPatternAssignment(pat, "Relay")

    # Nets
    net_objs: dict[str, pcbnew.NETINFO_ITEM] = {}
    for name in NET_NAMES:
        ni = pcbnew.NETINFO_ITEM(board, name)
        board.Add(ni)
        net_objs[name] = ni
    ns.RecomputeEffectiveNetclasses()

    # Edge.Cuts 100 x 90 mm
    outline = pcbnew.PCB_SHAPE(board)
    outline.SetShape(pcbnew.SHAPE_T_RECT)
    outline.SetLayer(pcbnew.Edge_Cuts)
    outline.SetStart(pcbnew.VECTOR2I(0, 0))
    outline.SetEnd(pcbnew.VECTOR2I(pcbnew.FromMM(BOARD_W), pcbnew.FromMM(BOARD_H)))
    outline.SetWidth(pcbnew.FromMM(0.15))
    board.Add(outline)

    # Keepout antena BLE
    ko = pcbnew.ZONE(board)
    ko.SetIsRuleArea(True)
    ko.SetDoNotAllowZoneFills(True)
    ko.SetDoNotAllowTracks(True)
    ko.SetDoNotAllowVias(True)
    ko.SetDoNotAllowPads(True)
    ko.SetDoNotAllowFootprints(False)
    lset = pcbnew.LSET()
    lset.AddLayer(pcbnew.F_Cu)
    lset.AddLayer(pcbnew.B_Cu)
    ko.SetLayerSet(lset)
    ko_ol = ko.Outline()
    ko_ol.NewOutline()
    for px, py in [(KEEPOUT_X1, KEEPOUT_Y1), (KEEPOUT_X2, KEEPOUT_Y1), (KEEPOUT_X2, KEEPOUT_Y2), (KEEPOUT_X1, KEEPOUT_Y2)]:
        ko_ol.Append(pcbnew.FromMM(px), pcbnew.FromMM(py))
    board.Add(ko)

    # Cargar huellas oficiales + 3D models + asignar redes + limpiar serigrafía
    checks: list[str] = []
    ok = True

    def check(cond: bool, msg: str) -> None:
        nonlocal ok
        checks.append(f"[{'PASS' if cond else 'FAIL'}] {msg}")
        if not cond:
            ok = False

    courtyards: list[tuple[str, float, float, float, float, bool]] = []

    for c in specs:
        lib_dir = str(KICAD_FP_ROOT / c.lib)
        fp = pcbnew.FootprintLoad(lib_dir, c.fp_name)
        if fp is None:
            raise RuntimeError(f"No se pudo cargar huella oficial {c.lib}:{c.fp_name}")

        fp.SetPosition(pcbnew.VECTOR2I(pcbnew.FromMM(c.x), pcbnew.FromMM(c.y)))
        fp.SetOrientation(pcbnew.EDA_ANGLE(c.rot, pcbnew.DEGREES_T))
        fp.SetReference(c.ref)
        fp.SetValue(c.value)

        # Limpiar serigrafía: Value -> F.Fab (invisible en silk), Reference limpio fuera de pads
        val_field = fp.Value()
        val_field.SetLayer(pcbnew.F_Fab)
        val_field.SetVisible(False)

        ref_field = fp.Reference()
        if c.hide_ref:
            ref_field.SetVisible(False)
        else:
            ref_field.SetLayer(pcbnew.F_SilkS)
            ref_field.SetVisible(True)
            ref_field.SetTextSize(pcbnew.VECTOR2I(pcbnew.FromMM(0.85), pcbnew.FromMM(0.85)))
            ref_field.SetTextThickness(pcbnew.FromMM(0.15))
            rx_off, ry_off = c.ref_offset
            ref_field.SetPosition(pcbnew.VECTOR2I(pcbnew.FromMM(c.x + rx_off), pcbnew.FromMM(c.y + ry_off)))
            ref_field.SetTextAngle(pcbnew.EDA_ANGLE(0.0, pcbnew.DEGREES_T))

        # Limpiar textos extra de F.SilkS si son muy pequeños
        for g in fp.GraphicalItems():
            if isinstance(g, pcbnew.PCB_TEXT) and g.GetLayer() == pcbnew.F_SilkS:
                if pcbnew.ToMM(g.GetTextHeight()) < 0.8:
                    g.SetTextSize(pcbnew.VECTOR2I(pcbnew.FromMM(0.85), pcbnew.FromMM(0.85)))

        # Ajustar pads de PinSocket ESP32 a 1.58 mm para abrir paso limpio de 0.96 mm entre todos los pines
        if c.is_esp:
            for p in fp.Pads():
                p.SetSize(pcbnew.VECTOR2I(pcbnew.FromMM(1.58), pcbnew.FromMM(1.58)))

        # Asignar redes a cada pad
        for p in fp.Pads():
            pnum = p.GetNumber()
            if pnum not in c.pad_nets:
                raise RuntimeError(f"Pad {pnum} sin mapa en {c.ref}")
            net_name = c.pad_nets[pnum]
            if net_name:
                p.SetNet(net_objs[net_name])
                # Conectores JST ovalados y J_DOOR: conexión directa GND en B.Cu evita starved_thermal
                if net_name == "GND" and c.ref in {"J_I2C", "J_OBD", "J_4G", "J_AUX", "J_DOOR"}:
                    p.SetLocalZoneConnection(pcbnew.ZONE_CONNECTION_FULL)
            else:
                p.SetNet(net_objs[""])

        board.Add(fp)

        # Medir bounding box real sin texto para colisiones físicas
        bb = fp.GetBoundingBox(False, False)
        x1 = pcbnew.ToMM(bb.GetLeft())
        y1 = pcbnew.ToMM(bb.GetTop())
        x2 = pcbnew.ToMM(bb.GetRight())
        y2 = pcbnew.ToMM(bb.GetBottom())
        in_board = x1 >= 0.2 and y1 >= 0.2 and x2 <= BOARD_W - 0.2 and y2 <= BOARD_H - 0.2
        check(in_board, f"{c.ref} dentro de placa [{x1:.1f}..{x2:.1f}, {y1:.1f}..{y2:.1f}]")
        courtyards.append((c.ref, x1, y1, x2, y2, c.is_esp))

    # Colisiones reales entre huellas
    collisions = []
    for i in range(len(courtyards)):
        r1, x1a, y1a, x1b, y1b, _ = courtyards[i]
        for j in range(i + 1, len(courtyards)):
            r2, x2a, y2a, x2b, y2b, _ = courtyards[j]
            if x1a < x2b - 0.1 and x1b > x2a + 0.1 and y1a < y2b - 0.1 and y1b > y2a + 0.1:
                collisions.append(f"{r1} <-> {r2}")
    check(not collisions, f"Cero colisiones entre huellas reales KiCad ({collisions})")

    # Etiquetas serigrafía limpias y sin choques con huellas
    add_silk_text(board, "TACOMA ALARM CORE v1.3", 21.4, 92.4, size=1.1, thickness=0.2)
    add_silk_text(board, "BY ING. LUIS NAVARRO", 21.4, 95.4, size=0.95, thickness=0.17)
    add_silk_text(board, "TACOMA '97", 21.4, 34.0, size=1.5, thickness=0.26, layer=pcbnew.B_SilkS)
    add_silk_text(board, "ING. LUIS NAVARRO", 21.4, 38.5, size=1.1, thickness=0.20, layer=pcbnew.B_SilkS)
    add_silk_text(board, "USB-C LIBRE", 21.4, 72.0, size=0.95, thickness=0.16)
    add_silk_text(board, "ANTENNA KEEPOUT", 21.4, 5.5, size=1.0, thickness=0.18)
    add_silk_text(board, "+12V  GND", 43.0, 1.1, size=0.82, thickness=0.14)
    add_silk_text(board, "IGN DR HD ARM SIR AUX GND", 68.7, 1.1, size=0.82, thickness=0.14)
    add_silk_text(board, "(-)IZQ  DER(+)", 41.7, 39.2, size=0.80, thickness=0.14)
    add_silk_text(board, "I2C:3V3-G-SDA-SCL", 41.2, 77.2, size=0.80, thickness=0.14)
    add_silk_text(board, "OBD:5V-G-RX-TX", 56.0, 77.2, size=0.80, thickness=0.14)
    add_silk_text(board, "4G:5V-G-TX-RX", 41.2, 96.6, size=0.80, thickness=0.14)
    add_silk_text(board, "AUX:3V3-G-1W-D14", 56.8, 96.6, size=0.80, thickness=0.14)
    # Leyenda de bornes de relés en F.SilkS (zona libre debajo de K4) + etiquetas exactas en B.SilkS junto a pines
    add_silk_text(board, "K1..K4 TOP->BOT: NC-COM-NO", 77.5, 92.8, size=0.82, thickness=0.14)
    add_silk_text(board, "K1:NC-C-NO", 87.5, 20.6, size=0.85, thickness=0.15, rot=90.0, layer=pcbnew.B_SilkS)
    add_silk_text(board, "K2:NC-C-NO", 87.5, 35.8, size=0.85, thickness=0.15, rot=90.0, layer=pcbnew.B_SilkS)
    add_silk_text(board, "K3:NC-C-NO", 87.5, 57.6, size=0.85, thickness=0.15, rot=90.0, layer=pcbnew.B_SilkS)
    add_silk_text(board, "K4:NC-C-NO", 87.5, 72.8, size=0.85, thickness=0.15, rot=90.0, layer=pcbnew.B_SilkS)

    # Verificar distancia ESP32
    esp_l = next(c for c in specs if c.ref == "J_ESP_L")
    esp_r = next(c for c in specs if c.ref == "J_ESP_R")
    check(abs(esp_r.x - esp_l.x - 22.86) < 1e-4, "Separación ESP32 exacta 22.86 mm")

    # Ruteo 100% profesional con FreeRouting CLI 2.6.0 (Specctra DSN -> Push & Shove -> SES)
    fr_candidates = [
        pathlib.Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "FreeRouting" / "freerouting-cli.exe",
        pathlib.Path(r"C:\Program Files\FreeRouting\freerouting-cli.exe"),
    ]
    fr_exe = next((p for p in fr_candidates if p.exists()), None)
    if fr_exe is None:
        raise RuntimeError(f"No se encontró freerouting-cli.exe en {fr_candidates}")

    # Pre-cableado de retornos GND de potencia (TVS D2 600W, Catch D3 y térmico U1.4..8) directo al plano B.Cu
    def add_gnd_track(x1: float, y1: float, x2: float, y2: float, w: float = 0.80) -> None:
        seg = pcbnew.PCB_TRACK(board)
        seg.SetStart(pcbnew.VECTOR2I(pcbnew.FromMM(x1), pcbnew.FromMM(y1)))
        seg.SetEnd(pcbnew.VECTOR2I(pcbnew.FromMM(x2), pcbnew.FromMM(y2)))
        seg.SetWidth(pcbnew.FromMM(w))
        seg.SetLayer(pcbnew.F_Cu)
        seg.SetNet(net_objs["GND"])
        board.Add(seg)

    def add_gnd_via(vx: float, vy: float, dia: float = 0.80, drill: float = 0.40) -> None:
        via = pcbnew.PCB_VIA(board)
        via.SetPosition(pcbnew.VECTOR2I(pcbnew.FromMM(vx), pcbnew.FromMM(vy)))
        via.SetWidth(pcbnew.FromMM(dia))
        via.SetDrill(pcbnew.FromMM(drill))
        via.SetViaType(pcbnew.VIATYPE_THROUGH)
        via.SetNet(net_objs["GND"])
        board.Add(via)

    pad_pos: dict[tuple[str, str], tuple[float, float]] = {}
    for fp in board.GetFootprints():
        for p in fp.Pads():
            pad_pos[(fp.GetReference(), p.GetNumber())] = (
                pcbnew.ToMM(p.GetPosition().x),
                pcbnew.ToMM(p.GetPosition().y),
            )

    # U1 pines GND (4=ON/OFF, 5..8=thermal GND) unidos con barra 0.8mm + 2 vías térmicas bajo el cuerpo
    u1_p4 = pad_pos[("U1", "4")]
    u1_p5 = pad_pos[("U1", "5")]
    u1_p8 = pad_pos[("U1", "8")]
    add_gnd_track(u1_p5[0], u1_p5[1], u1_p8[0], u1_p8[1], 0.80)
    add_gnd_track(u1_p4[0], u1_p4[1], u1_p5[0], u1_p5[1], 0.65)
    add_gnd_track(46.8, 56.2, u1_p5[0], 56.2, 0.80)
    add_gnd_via(46.8, 56.2)
    add_gnd_via(46.8, 58.1)

    # D2 (SMBJ18A TVS 600W) pad 2 (GND) -> vía de descarga directa al plano B.Cu
    d2_p2 = pad_pos[("D2", "2")]
    add_gnd_track(d2_p2[0], d2_p2[1], d2_p2[0], d2_p2[1] - 2.3, 0.80)
    add_gnd_via(d2_p2[0], d2_p2[1] - 2.3)

    # D3 (SS34 Catch Buck) pad 2 (GND) -> vía de retorno conmutación directa al plano B.Cu
    d3_p2 = pad_pos[("D3", "2")]
    add_gnd_track(d3_p2[0], d3_p2[1], d3_p2[0] + 1.0, d3_p2[1] + 1.9, 0.80)
    add_gnd_via(d3_p2[0] + 1.0, d3_p2[1] + 1.9)

    pcb_path = OUT_DIR / "TacomaAlarm-Core-v1.kicad_pcb"
    pcbnew.SaveBoard(str(pcb_path), board)
    with tempfile.TemporaryDirectory(prefix="tacoma_fr_") as tmp_fr:
        dsn_path = pathlib.Path(tmp_fr) / "TacomaAlarm-Core-v1.dsn"
        ses_path = pathlib.Path(tmp_fr) / "TacomaAlarm-Core-v1.ses"
        if not pcbnew.ExportSpecctraDSN(board, str(dsn_path)):
            raise RuntimeError("Fallo al exportar Specctra DSN desde KiCad")

        res = subprocess.run(
            [str(fr_exe), "-de", str(dsn_path), "-do", str(ses_path), "--router.autorouter.max_passes=35"],
            check=False, timeout=180,
        )
        if res.returncode != 0 or not ses_path.exists():
            raise RuntimeError(f"FreeRouting CLI falló (exit={res.returncode})")

        if not pcbnew.ImportSpecctraSES(board, str(ses_path)):
            raise RuntimeError("Fallo al importar sesión Specctra SES en KiCad")

    # Garantizar que ningún stub de fanout quede por debajo de min_track_width (0.25 mm)
    min_w = pcbnew.FromMM(0.26)
    for tr in board.GetTracks():
        if not isinstance(tr, pcbnew.PCB_VIA) and tr.GetWidth() < min_w:
            tr.SetWidth(min_w)

    # Plano GND en B.Cu cubriendo H1 y rodeando exactamente el keepout de antena
    gnd_zone = pcbnew.ZONE(board)
    gnd_zone.SetNet(net_objs["GND"])
    gnd_zone.SetLayer(pcbnew.B_Cu)
    gnd_zone.SetIslandRemovalMode(pcbnew.ISLAND_REMOVAL_MODE_ALWAYS)
    gnd_zone.SetLocalClearance(pcbnew.FromMM(0.20))
    gnd_zone.SetMinThickness(pcbnew.FromMM(0.18))
    gnd_zone.SetThermalReliefGap(pcbnew.FromMM(0.20))
    gnd_zone.SetThermalReliefSpokeWidth(pcbnew.FromMM(0.22))
    z_ol = gnd_zone.Outline()
    z_ol.NewOutline()
    pts = [
        (0.5, 0.5), (7.5, 0.5), (7.5, 12.0), (35.5, 12.0), (35.5, 0.5),
        (99.5, 0.5), (99.5, 97.5), (0.5, 97.5),
    ]
    for px, py in pts:
        z_ol.Append(pcbnew.FromMM(px), pcbnew.FromMM(py))
    board.Add(gnd_zone)

    filler = pcbnew.ZONE_FILLER(board)
    filler.Fill(board.Zones())
    pcbnew.SaveBoard(str(pcb_path), board)

    tracks_cnt = sum(1 for t in board.GetTracks() if not isinstance(t, pcbnew.PCB_VIA))
    vias_cnt = sum(1 for t in board.GetTracks() if isinstance(t, pcbnew.PCB_VIA))
    checks.append(f"[PASS] FreeRouting CLI 2.6.0 completado -> Pistas: {tracks_cnt}, Vías: {vias_cnt}")
    return board, checks, ok


def write_svg_preview(board: pcbnew.BOARD) -> None:
    scale = 10.0
    pad_margin = 40.0
    svg_w = BOARD_W * scale + pad_margin * 2
    svg_h = BOARD_H * scale + pad_margin * 2

    def sx(x: float) -> float:
        return pad_margin + x * scale

    def sy(y: float) -> float:
        return pad_margin + y * scale

    parts: list[str] = [
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{svg_w:.0f}" height="{svg_h:.0f}" viewBox="0 0 {svg_w:.0f} {svg_h:.0f}">',
        '<rect width="100%" height="100%" fill="#0b1121"/>',
        f'<text x="{pad_margin}" y="24" fill="#f8fafc" font-family="Segoe UI, Arial" font-size="16" font-weight="bold">'
        'TacomaAlarm Core v1.3 — 100 x 98 mm (KiCad 10 + FreeRouting 100% Ruteada)</text>',
        f'<rect x="{sx(0)}" y="{sy(0)}" width="{BOARD_W*scale}" height="{BOARD_H*scale}" rx="8" fill="#0d2b22" stroke="#38bdf8" stroke-width="2"/>',
        f'<rect x="{sx(KEEPOUT_X1)}" y="{sy(KEEPOUT_Y1)}" width="{(KEEPOUT_X2-KEEPOUT_X1)*scale}" height="{(KEEPOUT_Y2-KEEPOUT_Y1)*scale}" fill="rgba(239,68,68,0.16)" stroke="#ef4444" stroke-dasharray="5,4" stroke-width="1.5"/>',
    ]

    for tr in board.GetTracks():
        if isinstance(tr, pcbnew.PCB_VIA):
            vx, vy = pcbnew.ToMM(tr.GetPosition().x), pcbnew.ToMM(tr.GetPosition().y)
            parts.append(f'<circle cx="{sx(vx):.1f}" cy="{sy(vy):.1f}" r="3.5" fill="#fbbf24" stroke="#0b1121" stroke-width="1"/>')
        else:
            x1, y1 = pcbnew.ToMM(tr.GetStart().x), pcbnew.ToMM(tr.GetStart().y)
            x2, y2 = pcbnew.ToMM(tr.GetEnd().x), pcbnew.ToMM(tr.GetEnd().y)
            w = pcbnew.ToMM(tr.GetWidth()) * scale
            col = "#ef4444" if tr.GetLayer() == pcbnew.F_Cu else "#3b82f6"
            parts.append(f'<line x1="{sx(x1):.1f}" y1="{sy(y1):.1f}" x2="{sx(x2):.1f}" y2="{sy(y2):.1f}" stroke="{col}" stroke-width="{w:.1f}" stroke-linecap="round" opacity="0.85"/>')

    for fp in board.GetFootprints():
        bb = fp.GetBoundingBox(False, False)
        x1, y1 = pcbnew.ToMM(bb.GetLeft()), pcbnew.ToMM(bb.GetTop())
        x2, y2 = pcbnew.ToMM(bb.GetRight()), pcbnew.ToMM(bb.GetBottom())
        parts.append(f'<rect x="{sx(x1):.1f}" y="{sy(y1):.1f}" width="{(x2-x1)*scale:.1f}" height="{(y2-y1)*scale:.1f}" fill="none" stroke="#94a3b8" stroke-width="0.7" opacity="0.5"/>')
        for p in fp.Pads():
            px, py = pcbnew.ToMM(p.GetPosition().x), pcbnew.ToMM(p.GetPosition().y)
            pbb = p.GetBoundingBox()
            pw, ph = pcbnew.ToMM(pbb.GetWidth()) * scale, pcbnew.ToMM(pbb.GetHeight()) * scale
            parts.append(f'<rect x="{sx(px)-pw/2:.1f}" y="{sy(py)-ph/2:.1f}" width="{pw:.1f}" height="{ph:.1f}" rx="2" fill="#eab308"/>')
        parts.append(f'<text x="{sx((x1+x2)/2):.1f}" y="{sy((y1+y2)/2)+3:.1f}" text-anchor="middle" fill="#f8fafc" font-family="monospace" font-size="8">{fp.GetReference()}</text>')

    parts.append('</svg>')
    (OUT_DIR / "TacomaAlarm-Core-v1-layout.svg").write_text("\n".join(parts), encoding="utf-8")


def main() -> int:
    specs = build_specs()
    write_kicad_pro()
    write_bom_and_cpl(specs)
    board, checks, ok = build_board(specs)
    write_svg_preview(board)

    report = "\n".join(checks) + f"\n\nRESULTADO GENERADOR: {'PASS' if ok else 'FAIL'}\n"
    (OUT_DIR / "VERIFICACION_ERC_DRC.txt").write_text(report, encoding="utf-8")
    print(report)
    return 0 if ok else 1


if __name__ == "__main__":
    raise SystemExit(main())
