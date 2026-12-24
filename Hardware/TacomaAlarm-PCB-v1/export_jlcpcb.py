#!/usr/bin/env python3
"""
Exportador oficial de producción y cotización JLCPCB (PCB + PCBA SMD y THT)
para TacomaAlarm Core v1.3 usando kicad-cli 10.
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
_KICAD_CANDIDATES = [
    pathlib.Path(os.environ.get("LOCALAPPDATA", "")) / "Programs" / "KiCad" / "10.0" / "bin" / "kicad-cli.exe",
    pathlib.Path(r"C:\Program Files\KiCad\10.0\bin\kicad-cli.exe"),
]
KICAD_CLI = next((p for p in _KICAD_CANDIDATES if p.exists()), _KICAD_CANDIDATES[0])

FAB_EXTENSIONS = {
    ".gtl", ".gbl", ".gts", ".gbs", ".gto", ".gbo", ".gtp", ".gbp", ".gm1", ".gbr", ".drl",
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
                # Excluir mapas PDF y archivos .gbrjob; incluir todos los Gerbers (.gtl/.gbl/.../.gm1) y barrenos (.drl)
                if suf in FAB_EXTENSIONS and not item.name.endswith("-drl_map.gbr"):
                    zf.write(item, arcname=item.name)
                    archived.append(item.name)
        return archived


def export_full_cpl(cpl_prod_path: pathlib.Path, cpl_root_path: pathlib.Path) -> list[str]:
    with tempfile.TemporaryDirectory(prefix="jlc_pos_") as tmp:
        raw_pos = pathlib.Path(tmp) / "pos_raw.csv"
        run_cli([
            "pcb", "export", "pos",
            "--output", str(raw_pos),
            "--side", "front",
            "--format", "csv",
            "--units", "mm",
            str(PCB_PATH),
        ])

        rows_out: list[list[str]] = []
        refs: list[str] = []
        with raw_pos.open("r", newline="", encoding="utf-8") as f:
            reader = csv.DictReader(f)
            for row in reader:
                ref = (row.get("Ref") or "").strip()
                if not ref or re.fullmatch(r"H\d+", ref):
                    continue
                px = float(row["PosX"])
                py = float(row["PosY"])
                rot = float(row["Rot"]) % 360.0
                if abs(rot - round(rot)) < 1e-4:
                    rot_str = str(int(round(rot)) % 360)
                else:
                    rot_str = f"{rot:.2f}".rstrip("0").rstrip(".")
                side_raw = (row.get("Side") or "top").strip().lower()
                layer = "Top" if side_raw == "top" else "Bottom"
                rows_out.append([ref, f"{px:.3f}mm", f"{py:.3f}mm", layer, rot_str])
                refs.append(ref)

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
    for name in archived:
        print(f"  - {name}")
    print(f"BOM completo: {bom_prod.name} ({len(bom_refs)} componentes SMD+THT)")
    print(f"CPL completo: {cpl_prod.name} ({len(cpl_refs)} componentes SMD+THT)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
