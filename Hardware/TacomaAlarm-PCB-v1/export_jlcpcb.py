#!/usr/bin/env python3
"""
Exportador oficial de producción y cotización JLCPCB (PCB + PCBA SMD y THT)
para TacomaAlarm Core v1.3 usando kicad-cli 10 + pcbnew (centros geométricos
exactos para THT y offsets de rotación calibrados para JLCPCB).
"""

from __future__ import annotations

import csv
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import zipfile

ROOT_DIR = pathlib.Path(__file__).resolve().parent
OUT_DIR = ROOT_DIR / "JLCPCB_Produccion"
PCB_PATH = ROOT_DIR / "TacomaAlarm-Core-v1.kicad_pcb"
_KICAD_ROOTS = [
    pathlib.Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "KiCad" / "10.0",
    pathlib.Path(r"C:\Program Files\KiCad\10.0"),
]
KICAD_ROOT = next((p for p in _KICAD_ROOTS if (p / "bin" / "kicad-cli.exe").exists()), _KICAD_ROOTS[0])
KICAD_CLI = KICAD_ROOT / "bin" / "kicad-cli.exe"
KICAD_PYTHON = KICAD_ROOT / "bin" / "python.exe"

FAB_EXTENSIONS = {
    ".gtl", ".gbl", ".gts", ".gbs", ".gto", ".gbo", ".gtp", ".gbp", ".gm1", ".gbr", ".drl",
}

# Offsets de rotación verificados en el visor 2D/3D de JLCPCB (grados CCW a sumar a la rotación KiCad)
JLCPCB_ROT_OFFSETS = {
    "U1": 270,       # XL1509-5.0E1 SOIC-8 (C61063): Pin 1 arriba-izquierda
    "U2": 180,       # TLP185 SOP-4 (C7240): Pin 1 arriba-izquierda (ánodo hacia R3)
    "U3": 180,       # TLP185 SOP-4 (C7240): Pin 1 arriba-izquierda (ánodo hacia R4)
    "U4": 180,       # TLP185 SOP-4 (C7240): Pin 1 arriba-izquierda (ánodo hacia R5)
    "U5": 180,       # TLP185 SOP-4 (C7240): Pin 1 arriba-izquierda (ánodo hacia R6)
    "U6": 180,       # TLP185 SOP-4 (C7240): Pin 1 arriba-izquierda (ánodo hacia R7)
    "U7": 180,       # TLP185 SOP-4 (C7240): Pin 1 arriba-izquierda (ánodo hacia R8)
    "U8": 270,       # ULN2003ADR SOIC-16 (C7512): vertical, Pin 1 arriba-izquierda
    "J_PWR": 0,      # DB128V-5.08-2P (C2915639): 180° igual que J_IN (boca hacia arriba)
    "J_ESP_L": 90,   # PinSocket 1x19 (C22373905): vertical sobre los 19 pads
    "J_ESP_R": 90,   # PinSocket 1x19 (C22373905): vertical sobre los 19 pads
    "J_5V": 90,      # PinHeader 1x2 (C492401): vertical sobre los 2 pads
}

# Componentes THT cuyo origen KiCad está en Pin 1 (no en el centro del cuerpo):
# se calcula su centro geométrico real (Mid X, Mid Y) desde el bounding box de sus pads/cuerpo en pcbnew.
USE_BODY_CENTER_REFS = {
    "F1", "K1", "K2", "K3", "K4",
    "J_PWR", "J_IN", "J_RLY_A", "J_RLY_B",
    "J_ESP_L", "J_ESP_R", "J_I2C", "J_OBD", "J_4G", "J_AUX",
    "J_DOOR", "J_5V", "C1", "C3",
}


def run_cli(args: list[str]) -> None:
    cmd = [str(KICAD_CLI), *args]
    res = subprocess.run(cmd, capture_output=True, text=True, check=False)
    if res.returncode != 0:
        raise RuntimeError(f"kicad-cli falló ({res.returncode}): {' '.join(cmd)}\n{res.stdout}\n{res.stderr}")


def export_gerbers_zip(zip_path: pathlib.Path) -> list[str]:
    with tempfile.TemporaryDirectory(prefix="jlc_gerbers_") as tmp:
        tmp_dir = pathlib.Path(tmp)
        run_cli([
            "pcb", "export", "gerbers",
            "--output", str(tmp_dir),
            "--layers", "F.Cu,B.Cu,F.Paste,B.Paste,F.Silkscreen,B.Silkscreen,F.Mask,B.Mask,Edge.Cuts",
            "--subtract-soldermask",
            "--no-x2",
            "--check-zones",
            str(PCB_PATH),
        ])
        run_cli([
            "pcb", "export", "drill",
            "--output", str(tmp_dir),
            "--format", "excellon",
            "--drill-origin", "absolute",
            "--excellon-units", "mm",
            "--excellon-separate-th",
            "--generate-map",
            str(PCB_PATH),
        ])

        archived: list[str] = []
        with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
            for item in sorted(tmp_dir.iterdir()):
                if not item.is_file():
                    continue
                suf = item.suffix.lower()
                if suf in FAB_EXTENSIONS and not item.name.endswith("-drl_map.gbr"):
                    zf.write(item, arcname=item.name)
                    archived.append(item.name)
        return archived


def export_full_cpl(cpl_prod_path: pathlib.Path, cpl_root_path: pathlib.Path) -> list[str]:
    """Exporta CPL con centros geométricos exactos para THT y rotaciones calibradas para JLCPCB."""
    helper_code = f"""
import json, re, pcbnew
b = pcbnew.LoadBoard(r"{PCB_PATH}")
use_center = {sorted(USE_BODY_CENTER_REFS)!r}
rot_off = {JLCPCB_ROT_OFFSETS!r}
out = []
for fp in b.GetFootprints():
    ref = fp.GetReference().strip()
    if not ref or re.fullmatch(r"H\\d+", ref):
        continue
    if ref in use_center:
        bb = fp.GetBoundingBox(False, False)
        cx = pcbnew.ToMM(bb.GetLeft() + bb.GetRight()) / 2.0
        cy = pcbnew.ToMM(bb.GetTop() + bb.GetBottom()) / 2.0
    else:
        cx = pcbnew.ToMM(fp.GetPosition().x)
        cy = pcbnew.ToMM(fp.GetPosition().y)
    rot = (fp.GetOrientationDegrees() + rot_off.get(ref, 0)) % 360.0
    if abs(rot - round(rot)) < 1e-4:
        rot_str = str(int(round(rot)) % 360)
    else:
        rot_str = f"{{rot:.2f}}".rstrip("0").rstrip(".")
    layer = "Top" if fp.GetLayer() == pcbnew.F_Cu else "Bottom"
    # Convención JLCPCB para KiCad (Y invertida respecto a Y abajo de KiCad)
    out.append([ref, f"{{cx:.3f}}mm", f"{{-cy:.3f}}mm", layer, rot_str])
out.sort(key=lambda r: r[0])
print(json.dumps(out))
"""
    res = subprocess.run([str(KICAD_PYTHON), "-c", helper_code], capture_output=True, text=True, check=False)
    if res.returncode != 0:
        raise RuntimeError(f"Error calculando CPL con pcbnew:\n{res.stderr}\n{res.stdout}")

    import json
    rows_out = json.loads(res.stdout)
    refs = [r[0] for r in rows_out]

    for target in (cpl_prod_path, cpl_root_path):
        with target.open("w", newline="", encoding="utf-8") as f:
            w = csv.writer(f)
            w.writerow(["Designator", "Mid X", "Mid Y", "Layer", "Rotation"])
            w.writerows(rows_out)
    return refs


def export_and_validate_bom(bom_root_path: pathlib.Path, bom_prod_path: pathlib.Path) -> list[str]:
    if not bom_root_path.exists():
        raise FileNotFoundError(f"No existe {bom_root_path}")
    shutil.copyfile(bom_root_path, bom_prod_path)

    refs: list[str] = []
    with bom_prod_path.open("r", newline="", encoding="utf-8") as f:
        reader = csv.DictReader(f)
        for row in reader:
            lcsc = (row.get("LCSC Part #") or "").strip()
            if not re.fullmatch(r"C\d+", lcsc):
                raise RuntimeError(f"Código LCSC inválido en BOM: {row}")
            for d in (row.get("Designator") or "").split(","):
                ds = d.strip()
                if ds:
                    refs.append(ds)
    return refs


def main() -> int:
    if not KICAD_CLI.exists():
        print(f"ERROR: No se encontró kicad-cli en {KICAD_CLI}", file=sys.stderr)
        return 1
    if not PCB_PATH.exists():
        print(f"ERROR: No se encontró PCB en {PCB_PATH}", file=sys.stderr)
        return 1

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    zip_path = OUT_DIR / "TacomaAlarm-Core-v1.3-Gerbers.zip"
    bom_root = ROOT_DIR / "BOM_JLCPCB.csv"
    bom_prod = OUT_DIR / "BOM_JLCPCB_COMPLETO.csv"
    cpl_root = ROOT_DIR / "CPL_JLCPCB.csv"
    cpl_prod = OUT_DIR / "CPL_JLCPCB_COMPLETO.csv"

    archived = export_gerbers_zip(zip_path)
    bom_refs = export_and_validate_bom(bom_root, bom_prod)
    cpl_refs = export_full_cpl(cpl_prod, cpl_root)

    if set(bom_refs) != set(cpl_refs) or len(bom_refs) != len(cpl_refs):
        missing_in_cpl = sorted(set(bom_refs) - set(cpl_refs))
        extra_in_cpl = sorted(set(cpl_refs) - set(bom_refs))
        raise RuntimeError(
            f"Desajuste BOM ({len(bom_refs)}) vs CPL ({len(cpl_refs)}): "
            f"faltan={missing_in_cpl}, sobran={extra_in_cpl}"
        )

    print(f"ZIP generado: {zip_path.name} ({zip_path.stat().st_size} bytes, {len(archived)} archivos)")
    print(f"BOM completo: {bom_prod.name} ({len(bom_refs)} componentes SMD+THT)")
    print(f"CPL completo: {cpl_prod.name} ({len(cpl_refs)} componentes con centros geométricos exactos)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
