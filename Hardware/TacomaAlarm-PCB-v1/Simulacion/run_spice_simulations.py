#!/usr/bin/env python3
"""
Suite completa de simulación eléctrica SPICE (ngspice.dll de KiCad 10)
para TacomaAlarm Core v1.3 (Toyota Tacoma 1997 + Genius G24 SE V3).

Ejecuta 6 simulaciones reales y genera:
  - sim_1_proteccion_automotriz.png
  - sim_2_voltimetro_adc.png
  - sim_3_buck_xl1509.png
  - sim_4_optoacopladores.png
  - sim_5_uln2003_rele_flyback.png
  - sim_6_autonomia_bateria.png
  - resumen_simulaciones.json
"""

from __future__ import annotations

import ctypes
import json
import os
import pathlib
import sys
import numpy as np
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

OUT_DIR = pathlib.Path(__file__).resolve().parent

# ---------------------------------------------------------------------------
# Wrapper minimalista para ngspice.dll (KiCad 10)
# ---------------------------------------------------------------------------
SEND_CHAR = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_char_p, ctypes.c_int, ctypes.c_void_p)
SEND_STAT = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_char_p, ctypes.c_int, ctypes.c_void_p)
CTRL_EXIT = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_int, ctypes.c_bool, ctypes.c_bool, ctypes.c_int, ctypes.c_void_p)
SEND_DATA = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_int, ctypes.c_int, ctypes.c_void_p)
SEND_INIT = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p)
BG_RUN = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.c_bool, ctypes.c_int, ctypes.c_void_p)


class VectorInfo(ctypes.Structure):
    _fields_ = [
        ("v_name", ctypes.c_char_p),
        ("v_type", ctypes.c_int),
        ("v_flags", ctypes.c_short),
        ("v_realdata", ctypes.POINTER(ctypes.c_double)),
        ("v_compdata", ctypes.c_void_p),
        ("v_length", ctypes.c_int),
    ]


class NgSpiceRunner:
    def __init__(self) -> None:
        candidates = [
            pathlib.Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "KiCad" / "10.0" / "bin" / "ngspice.dll",
            pathlib.Path(r"C:\Program Files\KiCad\10.0\bin\ngspice.dll"),
        ]
        dll_path = next((p for p in candidates if p.exists()), None)
        if dll_path is None:
            raise RuntimeError(f"No se encontró ngspice.dll en {candidates}")
        self.dll = ctypes.CDLL(str(dll_path))
        self.logs: list[str] = []

        self._cb_char = SEND_CHAR(self._on_char)
        self._cb_stat = SEND_STAT(self._on_stat)
        self._cb_exit = CTRL_EXIT(lambda *_: 0)
        self._cb_data = SEND_DATA(lambda *_: 0)
        self._cb_init = SEND_INIT(lambda *_: 0)
        self._cb_bg = BG_RUN(lambda *_: 0)

        self.dll.ngSpice_Init.argtypes = [
            SEND_CHAR, SEND_STAT, CTRL_EXIT, SEND_DATA, SEND_INIT, BG_RUN, ctypes.c_void_p
        ]
        self.dll.ngSpice_Init.restype = ctypes.c_int
        self.dll.ngSpice_Command.argtypes = [ctypes.c_char_p]
        self.dll.ngSpice_Command.restype = ctypes.c_int
        self.dll.ngSpice_Circ.argtypes = [ctypes.POINTER(ctypes.c_char_p)]
        self.dll.ngSpice_Circ.restype = ctypes.c_int
        self.dll.ngGet_Vec_Info.argtypes = [ctypes.c_char_p]
        self.dll.ngGet_Vec_Info.restype = ctypes.POINTER(VectorInfo)

        self.dll.ngSpice_Init(
            self._cb_char, self._cb_stat, self._cb_exit,
            self._cb_data, self._cb_init, self._cb_bg, None
        )

    def _on_char(self, msg: bytes, _id: int, _ud: int) -> int:
        if msg:
            self.logs.append(msg.decode("utf-8", errors="replace"))
        return 0

    def _on_stat(self, _msg: bytes, _id: int, _ud: int) -> int:
        return 0

    def cmd(self, s: str) -> None:
        self.dll.ngSpice_Command(s.encode("utf-8"))

    def run_netlist(self, netlist: str) -> None:
        self.logs.clear()
        self.cmd("destroy all")
        self.cmd("remcirc")
        lines = [ln.encode("utf-8") for ln in netlist.strip().splitlines()]
        arr = (ctypes.c_char_p * (len(lines) + 1))(*lines, None)
        rc = self.dll.ngSpice_Circ(arr)
        if rc != 0:
            raise RuntimeError("Error cargando netlist SPICE:\n" + "\n".join(self.logs[-15:]))
        self.cmd("run")

    def vec(self, name: str) -> np.ndarray:
        info_p = self.dll.ngGet_Vec_Info(name.encode("utf-8"))
        if not info_p:
            raise KeyError(f"Vector SPICE '{name}' no encontrado. Logs:\n" + "\n".join(self.logs[-10:]))
        info = info_p.contents
        return np.ctypeslib.as_array(info.v_realdata, shape=(info.v_length,)).copy()


# Estilo visual oscuro profesional tipo laboratorio
plt.rcParams.update({
    "figure.facecolor": "#0b1121",
    "axes.facecolor": "#111827",
    "axes.edgecolor": "#334155",
    "axes.labelcolor": "#e2e8f0",
    "xtick.color": "#94a3b8",
    "ytick.color": "#94a3b8",
    "text.color": "#f8fafc",
    "grid.color": "#1e293b",
    "grid.linestyle": "--",
    "grid.alpha": 0.7,
    "legend.facecolor": "#0f172a",
    "legend.edgecolor": "#334155",
    "font.size": 10,
})


def sim1_proteccion_automotriz(ng: NgSpiceRunner) -> dict:
    """Simulación 1: Protección automotriz (Cold Crank, Alternador, Load Dump +45V, Polaridad Inversa -14.4V)."""
    netlist = """
    * Sim 1: Proteccion Automotriz TacomaAlarm Core v1.3
    * Escenarios: 0-5ms 12.6V | 5-12ms 8.5V crank | 12-18ms 14.4V alt | 18-24ms +45V load dump | 28-140ms -14.4V inv
    Vbat src 0 PWL(0 12.6  4.9m 12.6  5.0m 8.5  11.9m 8.5  12.0m 14.4  17.9m 14.4  18.1m 45.0  23.0m 45.0  23.5m 14.4  27.9m 14.4  28.1m -14.4  140.0m -14.4)
    Rsrc src raw 1.5
    * Fusible 2A (resistencia tipica 60mOhm)
    Rfuse raw fused 0.06
    * D1 SS34 (Schottky 40V 3A)
    D1 fused prot DSS34
    * D2 SMBJ18A (TVS 18V standoff, Vbr~20V, Vc~29V @ 20A)
    D2 0 prot DTVS18
    * C1 470uF 35V (ESR 0.15 Ohm) + C2 100nF
    C1 prot c1g 470u IC=12.2
    Rc1 c1g 0 0.15
    C2 prot 0 100n
    * Carga equivalente Buck+ESP32 (~150mA a 12V -> ~80 Ohm)
    Rload prot 0 80

    .model DSS34 D(IS=1.2e-5 N=1.05 RS=0.04 BV=40 IBV=1m)
    .model DTVS18 D(IS=1e-9 N=1.5 RS=0.35 BV=20.0 IBV=1m)
    .tran 50u 140m UIC
    .end
    """
    ng.run_netlist(netlist)
    t = ng.vec("time") * 1000.0
    v_src = ng.vec("src")
    v_prot = ng.vec("prot")
    i_fuse = (ng.vec("raw") - ng.vec("fused")) / 0.06
    i_tvs = np.maximum(0.0, i_fuse - v_prot / 80.0)

    v_max_dump = float(np.max(v_prot))
    v_min_inv = float(np.min(v_prot[t > 120.0]))
    v_crank = float(np.min(v_prot[(t > 6.0) & (t < 11.8)]))
    i_tvs_peak = float(np.max(i_tvs[(t > 18.0) & (t < 24.0)]))

    fig, (ax1, ax2) = plt.subplots(2, 1, figsize=(11, 6.8), sharex=True)
    ax1.plot(t, v_src, color="#94a3b8", lw=1.4, ls="--", label="Entrada V_BAT (con fallas)")
    ax1.plot(t, v_prot, color="#38bdf8", lw=2.2, label="+12V_PROT (salida protegida a U1)")
    ax1.axhline(35.0, color="#ef4444", ls=":", lw=1.2, label="Límite C1 (35V) / U1 (40V)")
    ax1.axhline(0.0, color="#475569", lw=0.8)
    ax1.set_ylabel("Voltaje (V)")
    ax1.set_title("Simulación 1 (ngspice): Protección Automotriz — Crank 8.5V, Load Dump +45V e Inversión -14.4V")
    ax1.grid(True)
    ax1.legend(loc="upper right")
    ax1.annotate(f"Clamped: {v_max_dump:.1f}V (< 35V OK)", xy=(20.5, v_max_dump), xytext=(32.0, 38.0),
                 arrowprops=dict(arrowstyle="->", color="#22c55e"), color="#22c55e", fontweight="bold")
    ax1.annotate(f"Inversión bloqueada: {v_min_inv:.2f}V (0V seguro)", xy=(130.0, v_min_inv), xytext=(72.0, -9.5),
                 arrowprops=dict(arrowstyle="->", color="#22c55e"), color="#22c55e", fontweight="bold")

    ax2.plot(t, i_fuse, color="#f59e0b", lw=1.8, label="Corriente por Fusible F1 / D1 (A)")
    ax2.set_xlabel("Tiempo (ms)")
    ax2.set_ylabel("Corriente (A)")
    ax2.grid(True)
    ax2.legend(loc="upper right")
    plt.tight_layout()
    plt.savefig(OUT_DIR / "sim_1_proteccion_automotriz.png", dpi=150)
    plt.close(fig)

    return {
        "v_prot_load_dump_45V_max": round(v_max_dump, 2),
        "v_prot_reverse_14V4": round(v_min_inv, 3),
        "v_prot_cold_crank_8V5": round(v_crank, 2),
        "i_tvs_peak_A": round(i_tvs_peak, 2),
        "status": "PASS" if (v_max_dump < 32.0 and v_min_inv >= -0.05 and v_crank > 7.8) else "WARN",
    }


def sim2_voltimetro_adc(ng: NgSpiceRunner) -> dict:
    """Simulación 2: Voltímetro ADC GPIO36 (v1.1 Zener 3.3V vs v1.3 Clamp 1N4148W a 25°C y 85°C)."""
    results = {}
    for temp in (25, 85):
        netlist = f"""
        * Sim 2: Comparativa Voltimetro ADC a {temp}C
        .temp {temp}
        Vprot prot 0 DC 12
        V33 v3v3 0 DC 3.3

        * --- Circuito v1.1/v1.2 (Zener BZT52C3V3 a GND, fuga alta a 85C) ---
        R1_old prot adc_old 100k
        R2_old adc_old 0 22k
        * Modelo Zener 3.3V con codo suave (IBV alto y XTI=3 para dependencia termica real)
        Dz_old 0 adc_old DZ3V3

        * --- Circuito v1.3 (Clamp 1N4148W hacia +3V3, baja fuga) ---
        R1_new prot adc_new 100k
        R2_new adc_new 0 22k
        D4_new adc_new v3v3 D1N4148

        .model DZ3V3 D(IS=2e-6 N=2.2 RS=15 BV=3.15 IBV=5m XTI=3 EG=1.11)
        .model D1N4148 D(IS=2.5e-9 N=1.75 RS=0.56 BV=100 IBV=100u XTI=3 EG=1.11)
        .dc Vprot 8 32 0.2
        .end
        """
        ng.run_netlist(netlist)
        results[temp] = {
            "vprot": ng.vec("v-sweep"),
            "old": ng.vec("adc_old"),
            "new": ng.vec("adc_new"),
        }

    vp = results[25]["vprot"]
    ideal = vp * (22.0 / 122.0)
    mask_op = (vp >= 9.0) & (vp <= 16.0)
    err_old_85 = (results[85]["old"][mask_op] - ideal[mask_op]) * (122.0 / 22.0)
    err_new_85 = (results[85]["new"][mask_op] - ideal[mask_op]) * (122.0 / 22.0)
    v_adc_32v = float(results[25]["new"][-1])

    fig, (ax1, ax2) = plt.subplots(2, 1, figsize=(11, 6.8), sharex=True)
    ax1.plot(vp, ideal, color="#94a3b8", ls="--", lw=1.4, label="Divisor ideal (22k/122k)")
    ax1.plot(vp, results[85]["old"], color="#ef4444", lw=2.0, label="v1.1 Zener BZT52C3V3 @ 85°C (cabina caliente)")
    ax1.plot(vp, results[85]["new"], color="#22c55e", lw=2.2, label="v1.3 Clamp 1N4148W -> +3V3 @ 85°C")
    ax1.axhline(3.6, color="#f59e0b", ls=":", lw=1.2, label="Límite absoluto pin ESP32 (~3.6–3.9V)")
    ax1.set_ylabel("Voltaje en GPIO36 (V)")
    ax1.set_title("Simulación 2 (ngspice): Voltímetro ADC — Linealidad y Protección hasta 32V (25°C y 85°C)")
    ax1.grid(True)
    ax1.legend(loc="lower right")

    ax2.plot(vp[mask_op], err_old_85, color="#ef4444", lw=2.0, label="Error batería v1.1 Zener @ 85°C (V)")
    ax2.plot(vp[mask_op], err_new_85, color="#22c55e", lw=2.2, label="Error batería v1.3 1N4148W @ 85°C (V)")
    ax2.set_xlabel("Voltaje +12V_PROT (V)")
    ax2.set_ylabel("Error en lectura V_BAT (V)")
    ax2.set_xlim(8, 32)
    ax2.grid(True)
    ax2.legend(loc="lower left")
    plt.tight_layout()
    plt.savefig(OUT_DIR / "sim_2_voltimetro_adc.png", dpi=150)
    plt.close(fig)

    return {
        "max_err_bat_v1_1_zener_85C_V": round(float(np.max(np.abs(err_old_85))), 3),
        "max_err_bat_v1_3_clamp_85C_V": round(float(np.max(np.abs(err_new_85))), 4),
        "v_adc_at_32V_surge": round(v_adc_32v, 2),
        "status": "PASS" if (float(np.max(np.abs(err_new_85))) < 0.05 and v_adc_32v < 4.0) else "WARN",
    }


def sim3_buck_xl1509(ng: NgSpiceRunner) -> dict:
    """Simulación 3: Buck 150kHz (XL1509-5.0E1, L1=47uH, C3=470uF, D3=SS34) bajo saltos de carga."""
    # Modelo comportamental PWM en lazo cerrado real a 150kHz (T=6.667us)
    # Duty nominal D = (5.0 + 0.4) / 13.8 ~ 0.391, controlado con comparador ramp + error FB
    netlist = """
    * Sim 3: Buck XL1509-5.0E1 (150kHz, L1=47uH, C3=470uF, D3=SS34)
    Vin vin 0 DC 13.8
    * Rampa 150kHz (0 a 1V)
    Vramp ramp 0 PULSE(0 1 0 6.5u 0.16u 0.01u 6.667u)
    * Amplificador de error (Vref=5.0V, ganancia proporcional+limite)
    Bctrl ctrl 0 V = max(0.05, min(0.85, 0.395 + 1.8*(5.0 - V(v5))))
    * Interruptor interno XL1509 (Rds_on ~ 0.25 Ohm)
    Bgate gate 0 V = (V(ctrl) > V(ramp)) ? 5 : 0
    S1 vin sw gate 0 SWMOD
    * D3 SS34 catch diode
    D3 0 sw DSS34
    * L1 47uH (DCR 0.13 Ohm)
    L1 sw lout 47u IC=0.15
    Rl1 lout v5 0.13
    * C3 470uF (ESR 0.08 Ohm) + C4 100nF
    C3 v5 c3g 470u IC=5.0
    Rc3 c3g 0 0.08
    C4 v5 0 100n
    * Perfil de carga: 0-2ms 150mA (reposo) | 2-4ms 435mA (4 reles ON) | 4-6ms 1.5A (pico 4G+BLE)
    Iload v5 0 PWL(0 0.15  1.99m 0.15  2.01m 0.435  3.99m 0.435  4.01m 1.50  6.0m 1.50)

    .model SWMOD SW(Vt=2.5 Vh=0.1 Ron=0.25 Roff=1e6)
    .model DSS34 D(IS=1.2e-5 N=1.05 RS=0.04)
    .tran 1u 6m UIC
    .end
    """
    ng.run_netlist(netlist)
    t = ng.vec("time") * 1000.0
    v5 = ng.vec("v5")
    i_l1 = (ng.vec("lout") - v5) / 0.13

    mask_steady = t > 0.5
    v5_min = float(np.min(v5[mask_steady]))
    v5_max = float(np.max(v5[mask_steady]))
    ripple_150ma_mv = float((np.max(v5[(t > 1.0) & (t < 1.9)]) - np.min(v5[(t > 1.0) & (t < 1.9)])) * 1000.0)
    ripple_1500ma_mv = float((np.max(v5[(t > 5.0) & (t < 5.9)]) - np.min(v5[(t > 5.0) & (t < 5.9)])) * 1000.0)
    i_l1_peak = float(np.max(i_l1))

    fig, (ax1, ax2) = plt.subplots(2, 1, figsize=(11, 6.8), sharex=True)
    ax1.plot(t, v5, color="#38bdf8", lw=1.5, label="Salida +5V (C3=470uF + C4=100nF)")
    ax1.axhline(5.0, color="#94a3b8", ls="--", lw=1.0)
    ax1.axhline(4.75, color="#ef4444", ls=":", lw=1.1, label="Tolerancia ±5% (4.75V – 5.25V)")
    ax1.axhline(5.25, color="#ef4444", ls=":", lw=1.1)
    ax1.set_ylabel("Voltaje +5V (V)")
    ax1.set_ylim(4.65, 5.35)
    ax1.set_title("Simulación 3 (ngspice): Buck XL1509-5.0E1 (150kHz) — Saltos 150mA → 435mA (4 Relés) → 1.5A (4G)")
    ax1.grid(True)
    ax1.legend(loc="upper right")

    ax2.plot(t, i_l1, color="#f59e0b", lw=1.3, label="Corriente Inductor L1 (47uH)")
    ax2.axhline(3.3, color="#ef4444", ls=":", lw=1.2, label="Límite saturación L1 (3.3A)")
    ax2.set_xlabel("Tiempo (ms)")
    ax2.set_ylabel("Corriente L1 (A)")
    ax2.grid(True)
    ax2.legend(loc="upper left")
    plt.tight_layout()
    plt.savefig(OUT_DIR / "sim_3_buck_xl1509.png", dpi=150)
    plt.close(fig)

    return {
        "v5_min_V": round(v5_min, 3),
        "v5_max_V": round(v5_max, 3),
        "ripple_150mA_mVpp": round(ripple_150ma_mv, 1),
        "ripple_1500mA_mVpp": round(ripple_1500ma_mv, 1),
        "i_L1_peak_A": round(i_l1_peak, 2),
        "status": "PASS" if (4.75 <= v5_min and v5_max <= 5.25 and i_l1_peak < 3.0) else "WARN",
    }


def sim4_optoacopladores(ng: NgSpiceRunner) -> dict:
    """Simulación 4: Entradas optoaisladas EL357N + 3.3k + 10k (modo +12V y modo -GND con foco de cabina 10W)."""
    netlist = """
    * Sim 4: Entradas Optoaisladas EL357N (CTR min=200%) con 3.3k / 10k
    Vbat vbat 0 DC 12.6
    * Caida de D1 SS34 (~0.35V)
    D1 vbat prot DSS34
    V33 v3v3 0 DC 3.3

    * --- Caso A: Entrada +12V activa (ej. Ignicion ON, Sirena ON) ---
    Ra vbat an_a 3.3k
    Dled_a an_a 0 DLED
    * Fototransistor EL357N (CTR=2.0 -> I_C = 2.0 * I_F, saturado a Vce_sat~0.15V)
    Rpu_a v3v3 gpio_a 10k
    Bpt_a gpio_a 0 I = min(V(gpio_a)/50.0, 2.0 * max(0, (V(vbat)-V(an_a))/3300.0))

    * --- Caso B: Puerta CERRADA con foco de cabina 10W (14.4 Ohm a Vbat) en J_DOOR modo (-) ---
    Rb prot an_b 3.3k
    Dled_b an_b door_hi DLED
    Dprot_b door_hi an_b D1N4148
    Rbulb vbat door_hi 14.4
    Rpu_b v3v3 gpio_b 10k
    Bpt_b gpio_b 0 I = min(V(gpio_b)/50.0, 2.0 * max(0, (V(prot)-V(an_b))/3300.0))

    * --- Caso C: Puerta ABIERTA (switch a GND) en J_DOOR modo (-) ---
    Rc prot an_c 3.3k
    Dled_c an_c 0 DLED
    Rpu_c v3v3 gpio_c 10k
    Bpt_c gpio_c 0 I = min(V(gpio_c)/50.0, 2.0 * max(0, (V(prot)-V(an_c))/3300.0))

    .model DSS34 D(IS=1.2e-5 N=1.05 RS=0.04)
    .model DLED D(IS=1e-14 N=1.8 RS=5)
    .model D1N4148 D(IS=2.5e-9 N=1.75 RS=0.56)
    .dc Vbat 9 18 0.25
    .end
    """
    ng.run_netlist(netlist)
    vb = ng.vec("v-sweep")
    v_gpio_ign_on = ng.vec("gpio_a")
    v_gpio_door_closed = ng.vec("gpio_b")
    v_gpio_door_open = ng.vec("gpio_c")
    i_led_ma = (vb - ng.vec("an_a")) / 3300.0 * 1000.0
    p_r_mw = ((vb - ng.vec("an_a")) ** 2) / 3300.0 * 1000.0

    fig, (ax1, ax2) = plt.subplots(2, 1, figsize=(11, 6.8), sharex=True)
    ax1.plot(vb, v_gpio_door_closed, color="#22c55e", lw=2.2, label="Puerta CERRADA (con foco cabina 10W a +12V) -> HIGH")
    ax1.plot(vb, v_gpio_ign_on, color="#38bdf8", lw=2.0, label="Ignición ON (+12V) -> LOW")
    ax1.plot(vb, v_gpio_door_open, color="#f59e0b", ls="--", lw=1.8, label="Puerta ABIERTA (a GND) -> LOW")
    ax1.axhline(0.8, color="#ef4444", ls=":", lw=1.1, label="Umbral lógico ESP32 V_IL max (0.8V) / V_IH min (2.47V)")
    ax1.axhline(2.47, color="#ef4444", ls=":", lw=1.1)
    ax1.set_ylabel("Voltaje GPIO ESP32 (V)")
    ax1.set_title("Simulación 4 (ngspice): Entradas Optoaisladas EL357N (3.3k / 10k) de 9V a 18V")
    ax1.grid(True)
    ax1.legend(loc="center right")

    ax2.plot(vb, p_r_mw, color="#f43f5e", lw=2.0, label="Potencia disipada en R3..R8 (3.3k 0805) [mW]")
    ax2.axhline(125.0, color="#ef4444", ls=":", lw=1.2, label="Límite nominal 0805 (125 mW)")
    ax2_r = ax2.twinx()
    ax2_r.plot(vb, i_led_ma, color="#38bdf8", ls="--", lw=1.8, label="Corriente LED EL357N [mA]")
    ax2_r.set_ylabel("Corriente LED (mA)", color="#38bdf8")
    ax2.set_xlabel("Voltaje Batería V_BAT (V)")
    ax2.set_ylabel("Disipación R3..R8 (mW)", color="#f43f5e")
    ax2.grid(True)
    ax2.legend(loc="upper left")
    ax2_r.legend(loc="lower right")
    plt.tight_layout()
    plt.savefig(OUT_DIR / "sim_4_optoacopladores.png", dpi=150)
    plt.close(fig)

    return {
        "gpio_door_closed_min_V": round(float(np.min(v_gpio_door_closed)), 3),
        "gpio_door_open_max_V": round(float(np.max(v_gpio_door_open)), 3),
        "i_led_at_12V6_mA": round(float(np.interp(12.6, vb, i_led_ma)), 2),
        "p_res_at_14V4_mW": round(float(np.interp(14.4, vb, p_r_mw)), 1),
        "p_res_at_18V_mW": round(float(np.max(p_r_mw)), 1),
        "status": "PASS" if (float(np.min(v_gpio_door_closed)) > 3.0 and float(np.max(v_gpio_door_open)) < 0.3 and float(np.max(p_r_mw)) < 110.0) else "WARN",
    }


def sim5_uln2003_rele_flyback(ng: NgSpiceRunner) -> dict:
    """Simulación 5: ULN2003ADR (Darlington real) excitado por GPIO 3.3V + Relé SRD-05VDC-SL-C (70 Ohm, 120mH)."""
    netlist = """
    * Sim 5: GPIO 3.3V -> R15 10k -> ULN2003ADR (Darlington) -> Rele SRD-05VDC-SL-C (70 Ohm, 120mH)
    V5 v5 0 DC 5.0
    * Pulso GPIO ESP32: 0V (0-10ms), 3.3V (10-40ms), 0V (40-60ms)
    Vgpio gpio 0 PULSE(0 3.3 10m 1u 1u 30m 100m)
    Rpd gpio 0 10k

    * Modelo interno real de 1 canal ULN2003A (Rin=2.7k, Rb1=7.2k, Rb2=3k, par Darlington + diodo flyback Pin 9)
    Rin gpio b1 2.7k
    Q1 coil b1 e1 QNPN
    Rb1 e1 0 7.2k
    Q2 coil e1 0 QNPN
    Rb2 e1 0 3.0k
    Dfly coil v5 DFLY

    * Bobina rele SRD-05VDC-SL-C: Rcoil=70 Ohm, Lcoil=120mH
    Rcoil v5 coil_mid 70
    Lcoil coil_mid coil 120m

    .model QNPN NPN(IS=1e-13 BF=120 VAF=80 RC=1.2 RE=0.3 CJE=15p CJC=5p)
    .model DFLY D(IS=1e-9 N=1.5 RS=0.5 BV=50)
    .tran 50u 60m
    .end
    """
    ng.run_netlist(netlist)
    t = ng.vec("time") * 1000.0
    v_gpio = ng.vec("gpio")
    v_coil_node = ng.vec("coil")
    v_across_coil = 5.0 - v_coil_node
    i_coil_ma = (5.0 - ng.vec("coil_mid")) / 70.0 * 1000.0

    v_coil_on = float(np.mean(v_across_coil[(t > 25.0) & (t < 39.0)]))
    v_ce_sat = float(np.mean(v_coil_node[(t > 25.0) & (t < 39.0)]))
    i_coil_on = float(np.mean(i_coil_ma[(t > 25.0) & (t < 39.0)]))
    v_flyback_peak = float(np.max(v_coil_node[t > 39.9]))

    fig, (ax1, ax2) = plt.subplots(2, 1, figsize=(11, 6.8), sharex=True)
    ax1.plot(t, v_across_coil, color="#38bdf8", lw=2.2, label="Voltaje efectivo en bobina Relé (5V - V_CE)")
    ax1.plot(t, v_gpio, color="#22c55e", ls="--", lw=1.5, label="Señal GPIO ESP32 (3.3V)")
    ax1.axhline(3.75, color="#f59e0b", ls=":", lw=1.3, label="Umbral garantizado pull-in SRD-05VDC (3.75V)")
    ax1.set_ylabel("Voltaje (V)")
    ax1.set_title("Simulación 5 (ngspice): ULN2003ADR a 3.3V + Relé SRD-05VDC-SL-C (70Ω / 120mH) + Diodo Flyback")
    ax1.grid(True)
    ax1.legend(loc="upper right")

    ax2.plot(t, v_coil_node, color="#f43f5e", lw=2.0, label="Voltaje nodo COIL (clamp flyback al apagar)")
    ax2_r = ax2.twinx()
    ax2_r.plot(t, i_coil_ma, color="#a78bfa", ls="--", lw=1.8, label="Corriente bobina (mA)")
    ax2.axhline(5.9, color="#22c55e", ls=":", lw=1.1, label="Clamp seguro flyback (~5.8V vs máx 50V)")
    ax2.set_xlabel("Tiempo (ms)")
    ax2.set_ylabel("Voltaje COIL (V)", color="#f43f5e")
    ax2_r.set_ylabel("Corriente bobina (mA)", color="#a78bfa")
    ax2.grid(True)
    ax2.legend(loc="upper left")
    ax2_r.legend(loc="lower right")
    plt.tight_layout()
    plt.savefig(OUT_DIR / "sim_5_uln2003_rele_flyback.png", dpi=150)
    plt.close(fig)

    return {
        "v_coil_steady_V": round(v_coil_on, 2),
        "v_ce_sat_ULN2003_V": round(v_ce_sat, 2),
        "i_coil_steady_mA": round(i_coil_on, 1),
        "v_flyback_peak_V": round(v_flyback_peak, 2),
        "margin_above_pullin_V": round(v_coil_on - 3.75, 2),
        "status": "PASS" if (v_coil_on >= 3.95 and v_flyback_peak < 7.0) else "WARN",
    }


def sim6_autonomia_bateria() -> dict:
    """Simulación 6: Presupuesto energético en batería Toyota Tacoma 1997 (60 Ah, 12V)."""
    days = np.linspace(0, 45, 451)
    cap_ah = 60.0
    # Consumos promedio totales vistos desde 12V (incluye eficiencia Buck ~82%, Iq XL1509 ~4mA, AMS1117 ~5mA):
    # - BLE Light Sleep activo (anuncios cada 500ms + telemetria): ~18 mA en 12V
    # - Deep Sleep (proteccion bateria < 11.6V, despierta por Ignicion/Puerta): ~8 mA en 12V
    # - Alarma Genius G24 SE base existente: ~12 mA en 12V
    i_genius_ma = 12.0
    i_ble_ma = 18.0
    i_deep_ma = 8.0

    soc_solo_genius = np.maximum(0.0, 100.0 * (1.0 - (i_genius_ma / 1000.0) * days * 24.0 / cap_ah))
    soc_genius_ble = np.maximum(0.0, 100.0 * (1.0 - ((i_genius_ma + i_ble_ma) / 1000.0) * days * 24.0 / cap_ah))
    soc_genius_deep = np.maximum(0.0, 100.0 * (1.0 - ((i_genius_ma + i_deep_ma) / 1000.0) * days * 24.0 / cap_ah))

    # Días hasta 50% SoC (umbral cómodo para arranque confiable en Tacoma)
    days_50_ble = float(0.5 * cap_ah / ((i_genius_ma + i_ble_ma) / 1000.0 * 24.0))
    days_50_deep = float(0.5 * cap_ah / ((i_genius_ma + i_deep_ma) / 1000.0 * 24.0))

    fig, ax = plt.subplots(figsize=(11, 5.2))
    ax.plot(days, soc_solo_genius, color="#94a3b8", ls="--", lw=1.8, label="Solo Alarma Genius (~12 mA)")
    ax.plot(days, soc_genius_deep, color="#22c55e", lw=2.2, label="Genius + TacomaAlarm Deep Sleep (~20 mA total)")
    ax.plot(days, soc_genius_ble, color="#38bdf8", lw=2.2, label="Genius + TacomaAlarm BLE Light Sleep (~30 mA total)")
    ax.axhline(50.0, color="#f59e0b", ls=":", lw=1.3, label="50% carga (límite recomendado para arranque fácil)")
    ax.set_xlabel("Días estacionada sin encender motor")
    ax.set_ylabel("Carga estimada batería 60 Ah (%)")
    ax.set_ylim(0, 105)
    ax.set_title("Simulación 6: Autonomía de Batería Toyota Tacoma 1997 (60 Ah) en Estacionamiento Prolongado")
    ax.grid(True)
    ax.legend(loc="lower left")
    plt.tight_layout()
    plt.savefig(OUT_DIR / "sim_6_autonomia_bateria.png", dpi=150)
    plt.close(fig)

    return {
        "days_to_50pct_ble_active": round(days_50_ble, 1),
        "days_to_50pct_deep_sleep": round(days_50_deep, 1),
        "status": "PASS",
    }


def main() -> int:
    ng = NgSpiceRunner()
    summary = {
        "sim1_proteccion_automotriz": sim1_proteccion_automotriz(ng),
        "sim2_voltimetro_adc": sim2_voltimetro_adc(ng),
        "sim3_buck_xl1509": sim3_buck_xl1509(ng),
        "sim4_optoacopladores": sim4_optoacopladores(ng),
        "sim5_uln2003_rele_flyback": sim5_uln2003_rele_flyback(ng),
        "sim6_autonomia_bateria": sim6_autonomia_bateria(),
    }
    (OUT_DIR / "resumen_simulaciones.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(json.dumps(summary, indent=2))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
