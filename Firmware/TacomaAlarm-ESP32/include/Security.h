#pragma once
#include <Arduino.h>
#include <Preferences.h>

// ============================================================================
// Modulo de Seguridad: Challenge-Response HMAC-SHA256 + Contador Anti-Replay
// Paquete estandar (22 bytes):
//   [0]     cmd     (uint8_t)
//   [1..4]  counter (uint32_t little-endian, estrictamente creciente)
//   [5]     param   (uint8_t)
//   [6..21] hmac16  (primeros 16 bytes de HMAC-SHA256(key, cmd|counter|nonce16|param))
//
// Paquete extendido MAC NovaDomos (27 bytes):
//   [0]     0x34    (CMD_SET_NOVA_MAC)
//   [1..4]  counter (uint32_t little-endian)
//   [5..10] mac     (6 bytes)
//   [11..26] hmac16 (primeros 16 bytes de HMAC-SHA256(key, cmd|counter|nonce16|mac6))
// ============================================================================

namespace TacomaSecurity {

constexpr size_t KEY_LEN         = 32;
constexpr size_t NONCE_LEN       = 16;
constexpr size_t AUTH_PKT_LEN    = 22;
constexpr size_t AUTH_MAC_PKT_LEN = 27;

class Manager {
public:
    void begin(Preferences& prefs);

    void rotateNonce(uint8_t outNonce[NONCE_LEN]);
    const uint8_t* getNonce() const { return m_nonce; }

    // Calcula HMAC-SHA256 RFC 2104 con llave arbitraria o con la llave maestra
    static bool computeHmacWithKey(const uint8_t* key, size_t keyLen,
                                   const uint8_t* data, size_t len,
                                   uint8_t out32[32]);
    bool computeHmac(const uint8_t* data, size_t len, uint8_t out32[32]) const;

    // Verifica paquete autenticado BLE de 22 bytes
    bool verifyCommandPacket(const uint8_t* pkt, size_t len, uint8_t& outCmd, uint8_t& outParam);

    // Verifica paquete extendido BLE de 27 bytes (MAC 6 bytes)
    bool verifyMacConfigPacket(const uint8_t* pkt, size_t len, uint8_t outMac[6]);

    // Auto-test en RAM (RFC 2104 + valido + replay + firma alterada)
    bool runSelfTest() const;

    bool isStrictMode() const { return m_strictMode; }
    void setStrictMode(bool enabled);
    uint32_t getLastCounter() const { return m_lastCounter; }

    void regenerateKey();
    void getFingerprintHex(char out9[9]) const;
    void printKeyFingerprint() const;
    void printKeyHex() const;

private:
    Preferences* m_prefs = nullptr;
    uint8_t  m_key[KEY_LEN] = {0};
    uint8_t  m_nonce[NONCE_LEN] = {0};
    uint32_t m_lastCounter = 0;
    bool     m_strictMode = false;
};

} // namespace TacomaSecurity
