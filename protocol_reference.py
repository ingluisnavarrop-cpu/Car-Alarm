#!/usr/bin/env python3
"""Referencia ejecutable y verificador del protocolo BLE de CarAlarm.apk (XN297 sobre BLE ch37)."""

from __future__ import annotations

import argparse
import sys

BLE_CHANNEL_INDEX = 37   # 0x25
XN297_WHITEN_SEED = 63   # 0x3F
PDU_EXHEADER_LENGTH = 15
PREAMBLE_LENGTH = 3
CRC_LENGTH = 2
XN297_PREAMBLE = bytes((0x71, 0x0F, 0x55))
MANUFACTURER_ID = 0xFFF0

ADDR_CMD = bytes((0xC0, 0xC1, 0xC2, 0xC3, 0xC4))
ADDR_RESET = bytes((0xC3, 0xC2, 0xC0, 0xC4, 0xC1))

DEFAULT_COMMANDS: dict[str, int] = {
    "LOCK": 0x80,
    "UNLOCK": 0x40,
    "MUTE": 0x20,
    "FIND_CAR": 0x10,
    "TAILBOX": 0x30,
    "FREQ": 0x14,
    "STUDY": 0x17,
    "AUTO_UNLOCK": 0xE0,
    "SHAKE": 0xD0,
    "STOP_RESET": 0x00,
}


def invert_8(value: int) -> int:
    """Invierte el orden de bits de un valor de 8 bits (MSB <-> LSB)."""
    value &= 0xFFFF
    res = 0
    for i in range(8):
        if value & (1 << i):
            res |= 1 << (7 - i)
    return res & 0xFF


def invert_16(value: int) -> int:
    """Invierte el orden de bits de un valor de 16 bits (MSB <-> LSB)."""
    value &= 0xFFFF
    res = 0
    for i in range(16):
        if value & (1 << i):
            res |= 1 << (15 - i)
    return res & 0xFFFF


def whitening_init(seed: int) -> list[int]:
    """Inicializa el registro LFSR de 7 bits para blanqueo BLE/XN297."""
    ctx = [0] * 7
    ctx[0] = 1
    for i in range(1, 7):
        ctx[i] = (seed >> (6 - i)) & 1
    return ctx


def whitening_output(ctx: list[int]) -> int:
    """Avanza un ciclo el LFSR (x^7 + x^4 + 1) y retorna el bit de salida."""
    feedback = ctx[3] ^ ctx[6]
    ctx[3] = ctx[2]
    ctx[2] = ctx[1]
    ctx[1] = ctx[0]
    ctx[0] = ctx[6]
    ctx[6] = ctx[5]
    ctx[5] = ctx[4]
    ctx[4] = feedback
    return ctx[0]


def whitening_encode(buf: list[int], length: int, ctx: list[int]) -> None:
    """Aplica XOR bit a bit (orden LSB-first) in-place sobre buf[0:length]."""
    for i in range(length):
        current = buf[i]
        encoded = 0
        for bit_idx in range(8):
            bit = ((current >> bit_idx) & 1) ^ whitening_output(ctx)
            encoded += bit << bit_idx
        buf[i] = encoded & 0xFFFF


def check_crc16(addr: bytes, data: bytes) -> int:
    """Calcula el CRC16 exacto de BLEUtil.check_crc16 (CCITT 0x1021 con bit-reversal)."""
    crc = 0xFFFF
    for i in range(len(addr)):
        b = addr[len(addr) - 1 - i] & 0xFF
        crc ^= b << 8
        crc &= 0xFFFF
        for _ in range(8):
            crc = ((crc << 1) ^ 0x1021) if (crc & 0x8000) else (crc << 1)
            crc &= 0xFFFF

    for i in range(len(data)):
        b = invert_8(data[i])
        crc ^= b << 8
        crc &= 0xFFFF
        for _ in range(8):
            crc = ((crc << 1) ^ 0x1021) if (crc & 0x8000) else (crc << 1)
            crc &= 0xFFFF

    return (invert_16(crc) ^ 0xFFFF) & 0xFFFF


def get_rf_payload(addr: bytes, data: bytes) -> bytes:
    """Genera el payload de 16 bytes para Manufacturer Data 0xFFF0 (BLEUtil.getRfPayload)."""
    ble_ctx = whitening_init(BLE_CHANNEL_INDEX)
    rf_ctx = whitening_init(XN297_WHITEN_SEED)

    addr_len = len(addr)
    data_len = len(data)
    buf_len = PDU_EXHEADER_LENGTH + PREAMBLE_LENGTH + addr_len + data_len + CRC_LENGTH
    buf = [0] * buf_len

    # Preámbulo XN297 en offset 15..17
    buf[15] = XN297_PREAMBLE[0]
    buf[16] = XN297_PREAMBLE[1]
    buf[17] = XN297_PREAMBLE[2]

    # Dirección en orden inverso en offset 18..18+addr_len-1
    for i in range(addr_len):
        buf[18 + i] = addr[addr_len - 1 - i] & 0xFF

    # Payload lógico en orden directo
    for i in range(data_len):
        buf[18 + addr_len + i] = data[i] & 0xFF

    # invert_8 sobre preámbulo + dirección
    for i in range(addr_len + PREAMBLE_LENGTH):
        buf[15 + i] = invert_8(buf[15 + i])

    # CRC16 en little-endian al final de la trama
    crc = check_crc16(addr, data)
    crc_offset = 18 + addr_len + data_len
    buf[crc_offset] = crc & 0xFF
    buf[crc_offset + 1] = (crc >> 8) & 0xFF

    # Blanqueo XN297 (semilla 0x3F) sobre dirección + datos + CRC
    xn_len = addr_len + data_len + CRC_LENGTH
    xn_slice = buf[18:]
    whitening_encode(xn_slice, xn_len, rf_ctx)
    buf[18:] = xn_slice

    # Pre-blanqueo BLE Canal 37 (semilla 0x25) desde el byte 0 de la PDU simulada
    whitening_encode(buf, buf_len, ble_ctx)

    out_len = PREAMBLE_LENGTH + addr_len + data_len + CRC_LENGTH
    return bytes(b & 0xFF for b in buf[PDU_EXHEADER_LENGTH : PDU_EXHEADER_LENGTH + out_len])


def build_command_payload(identity: bytes, cmd_code: int, is_reset: bool = False) -> bytes:
    """Construye los 16 bytes de Manufacturer Data 0xFFF0 para una identidad de 5B y un comando."""
    if len(identity) != 5:
        raise ValueError(f"La identidad debe tener exactamente 5 bytes, recibidos: {len(identity)}")
    addr = ADDR_RESET if is_reset else ADDR_CMD
    logical_data = identity + bytes((cmd_code & 0xFF,))
    return get_rf_payload(addr, logical_data)


def decode_air_frame_ch37(rf_payload: bytes, data_len: int = 6, addr_len: int = 5) -> dict[str, object]:
    """Simula la transmisión BLE en canal 37 y decodifica la trama XN297 resultante al aire."""
    expected_len = PREAMBLE_LENGTH + addr_len + data_len + CRC_LENGTH
    if len(rf_payload) != expected_len:
        raise ValueError(f"Se esperaban {expected_len} bytes, recibidos {len(rf_payload)}")

    # Prefijo PDU ADV_IND típico (2B header + 6B AdvA + 3B Flags 02 01 06 + 4B MfgHdr 13 FF F0 FF)
    pdu_prefix = [
        0x00, 0x1D,
        0x11, 0x22, 0x33, 0x44, 0x55, 0x66,
        0x02, 0x01, 0x06,
        0x13, 0xFF, 0xF0, 0xFF,
    ]
    full_pdu = pdu_prefix + list(rf_payload)
    whitening_encode(full_pdu, len(full_pdu), whitening_init(BLE_CHANNEL_INDEX))

    on_air_xn297 = full_pdu[PDU_EXHEADER_LENGTH:]
    preamble_msb = bytes(invert_8(b) for b in on_air_xn297[:PREAMBLE_LENGTH])

    body = list(on_air_xn297[PREAMBLE_LENGTH:])
    whitening_encode(body, len(body), whitening_init(XN297_WHITEN_SEED))

    addr_on_air_msb = bytes(invert_8(b) for b in body[:addr_len])
    addr = bytes(reversed(addr_on_air_msb))
    payload = bytes(body[addr_len : addr_len + data_len])
    crc_rx = body[addr_len + data_len] | (body[addr_len + data_len + 1] << 8)
    crc_expected = check_crc16(addr, payload)

    return {
        "on_air_xn297": bytes(on_air_xn297),
        "preamble_msb": preamble_msb,
        "addr_on_air_msb": addr_on_air_msb,
        "addr": addr,
        "payload": payload,
        "identity": payload[:5],
        "cmd_code": payload[5] if len(payload) > 5 else None,
        "crc_rx": crc_rx,
        "crc_expected": crc_expected,
        "valid": (preamble_msb == XN297_PREAMBLE) and (crc_rx == crc_expected),
    }


def _signed_byte(val: int) -> int:
    val &= 0xFF
    return val - 256 if val >= 128 else val


def get_identify_id(android_id: str) -> bytes:
    """Replica exactamente PhoneUtil.getIdentifyId() sobre el string android_id."""
    raw = android_id.encode("utf-8")
    v8 = 0
    v6 = 1
    v3 = 0
    v4 = 0
    v9 = 0
    for byte_val in raw:
        b = _signed_byte(byte_val)
        v8 = _signed_byte(v8 + b)
        prod = b * v6
        # Java '%' conserva el signo del dividendo (truncamiento hacia cero)
        v6 = _signed_byte(prod - int(prod / 127) * 127)
        v3 = _signed_byte((~b) + v3)
        v4 = _signed_byte(b | v4)
        v9 = _signed_byte(b ^ v9)
    return bytes(x & 0xFF for x in (v8, v6, v3, v4, v9))


def run_self_tests() -> None:
    """Verifica todos los vectores conocidos de CarAlarm.apk y el round-trip en canal 37."""
    sample_id = bytes.fromhex("107EE97F68")
    expected_vectors = {
        "FIND_CAR": ("6DB6434F9E0F8791F56317C739EA02F3", ADDR_CMD),
        "LOCK": ("6DB6434F9E0F8791F56317C7397A8B67", ADDR_CMD),
        "UNLOCK": ("6DB6434F9E0F8791F56317C739BA87A1", ADDR_CMD),
        "MUTE": ("6DB6434F9E0F8791F56317C739DA81C2", ADDR_CMD),
        "TAILBOX": ("6DB6434F9E0F8791F56317C739CA00D2", ADDR_CMD),
        "FREQ": ("6DB6434F9E0F8791F56317C739EE26B5", ADDR_CMD),
        "STUDY": ("6DB6434F9E0F8791F56317C739EDBD87", ADDR_CMD),
        "AUTO_UNLOCK": ("6DB6434F9E0F8791F56317C7391A8D04", ADDR_CMD),
        "SHAKE": ("6DB6434F9E0F8791F56317C7392A0E35", ADDR_CMD),
        "STOP_RESET": ("6DB643EF7E4F4751F56317C739FA41C5", ADDR_RESET),
    }

    for name, (expected_hex, expected_addr) in expected_vectors.items():
        cmd = DEFAULT_COMMANDS[name]
        rf_payload = build_command_payload(sample_id, cmd, is_reset=(name == "STOP_RESET"))
        assert rf_payload.hex().upper() == expected_hex, (
            f"Vector {name} incorrecto: {rf_payload.hex().upper()} != {expected_hex}"
        )

        decoded = decode_air_frame_ch37(rf_payload)
        assert decoded["valid"] is True, f"CRC/preámbulo inválido al decodificar {name}"
        assert decoded["preamble_msb"] == XN297_PREAMBLE
        assert decoded["addr"] == expected_addr
        assert decoded["identity"] == sample_id
        assert decoded["cmd_code"] == cmd

    assert get_identify_id("9774d56d682e549c") == bytes.fromhex("182FD87F0C")


def _parse_cmd(cmd_arg: str) -> tuple[str, int, bool]:
    upper = cmd_arg.strip().upper()
    if upper in DEFAULT_COMMANDS:
        return upper, DEFAULT_COMMANDS[upper], (upper == "STOP_RESET")
    if upper.startswith("0X"):
        code = int(upper, 16)
    else:
        code = int(upper, 16) if any(c in upper for c in "ABCDEF") else int(upper, 10)
    if not (0 <= code <= 0xFF):
        raise ValueError(f"Código fuera de rango 0x00..0xFF: {cmd_arg}")
    return f"0x{code:02X}", code, False


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Generador y verificador de tramas BLE para alarma Steelmate/ZuoDun (CarAlarm.apk)."
    )
    parser.add_argument(
        "--test",
        action="store_true",
        help="Ejecuta la batería de auto-pruebas (acción por defecto si no se pasa --identity).",
    )
    parser.add_argument(
        "--identity",
        type=str,
        help="Identidad del teléfono en 10 caracteres hex (ej. 107EE97F68).",
    )
    parser.add_argument(
        "--cmd",
        type=str,
        help="Nombre de comando (LOCK, UNLOCK, MUTE, FIND_CAR, TAILBOX, STUDY, etc.) o byte hex (ej. 0x80).",
    )
    args = parser.parse_args(argv)

    if args.test or not args.identity:
        run_self_tests()
        print("OK: Todos los vectores de prueba (10 comandos + Canal 37 round-trip + getIdentifyId) pasaron.")
        if not args.identity:
            return 0

    clean_id = args.identity.replace(" ", "").replace(":", "").strip()
    identity_bytes = bytes.fromhex(clean_id)
    if len(identity_bytes) != 5:
        raise SystemExit(f"Error: --identity debe representar 5 bytes (10 hex), recibido: {args.identity!r}")

    print(f"Identidad: {identity_bytes.hex().upper()} | Manufacturer ID: 0x{MANUFACTURER_ID:04X}")
    if args.cmd:
        label, code, is_reset = _parse_cmd(args.cmd)
        payload = build_command_payload(identity_bytes, code, is_reset=is_reset)
        print(f"  {label:12s} (0x{code:02X}): {payload.hex().upper()}")
        if not is_reset:
            reset_payload = build_command_payload(identity_bytes, 0x00, is_reset=True)
            print(f"  {'STOP_RESET':12s} (0x00): {reset_payload.hex().upper()}")
    else:
        for name, code in DEFAULT_COMMANDS.items():
            payload = build_command_payload(identity_bytes, code, is_reset=(name == "STOP_RESET"))
            print(f"  {name:12s} (0x{code:02X}): {payload.hex().upper()}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
