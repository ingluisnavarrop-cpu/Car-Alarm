"""Verificador Python de vectores HMAC-SHA256 para TacomaAlarm Fase 2 (ESP32 <-> Android)."""
import hashlib
import hmac
import struct


def verify_rfc4231_case2() -> None:
    key = b"Jefe"
    data = b"what do ya want for nothing?"
    expected = "5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843"
    actual = hmac.new(key, data, hashlib.sha256).hexdigest()
    assert actual == expected, f"RFC4231 mismatch: {actual} != {expected}"
    print("[PASS] RFC 4231 Test Case 2 (HMAC-SHA256)")


def build_command_packet(key32: bytes, nonce16: bytes, cmd: int, counter: int, param: int = 0) -> bytes:
    assert len(key32) == 32 and len(nonce16) == 16
    cnt_le = struct.pack("<I", counter)
    msg = bytes([cmd]) + cnt_le + nonce16 + bytes([param])
    sig16 = hmac.new(key32, msg, hashlib.sha256).digest()[:16]
    pkt = bytes([cmd]) + cnt_le + bytes([param]) + sig16
    assert len(pkt) == 22
    return pkt


def build_mac_config_packet(key32: bytes, nonce16: bytes, counter: int, mac6: bytes) -> bytes:
    assert len(key32) == 32 and len(nonce16) == 16 and len(mac6) == 6
    cnt_le = struct.pack("<I", counter)
    msg = bytes([0x34]) + cnt_le + nonce16 + mac6
    sig16 = hmac.new(key32, msg, hashlib.sha256).digest()[:16]
    pkt = bytes([0x34]) + cnt_le + mac6 + sig16
    assert len(pkt) == 27
    return pkt


if __name__ == "__main__":
    verify_rfc4231_case2()
    demo_key = bytes(range(32))
    demo_nonce = bytes(0xA0 + i for i in range(16))
    p_cmd = build_command_packet(demo_key, demo_nonce, cmd=0x10, counter=11, param=6)
    p_mac = build_mac_config_packet(demo_key, demo_nonce, counter=12, mac6=bytes([0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF]))
    print(f"[PASS] Paquete CMD 22B: {p_cmd.hex().upper()}")
    print(f"[PASS] Paquete MAC 27B: {p_mac.hex().upper()}")
