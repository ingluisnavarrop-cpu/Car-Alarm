#include "Security.h"
#include <mbedtls/md.h>
#include <string.h>

namespace TacomaSecurity {

void Manager::begin(Preferences& prefs) {
    m_prefs = &prefs;

    size_t keyLen = m_prefs->getBytesLength("hmac_key");
    if (keyLen == KEY_LEN) {
        m_prefs->getBytes("hmac_key", m_key, KEY_LEN);
    } else {
        regenerateKey();
    }

    m_lastCounter = m_prefs->getUInt("replay_cnt", 0);
    m_strictMode  = m_prefs->getBool("strict_auth", false);

    uint8_t dummy[NONCE_LEN];
    rotateNonce(dummy);
}

void Manager::rotateNonce(uint8_t outNonce[NONCE_LEN]) {
    for (size_t i = 0; i < NONCE_LEN; i += 4) {
        uint32_t r = esp_random();
        memcpy(&m_nonce[i], &r, 4);
    }
    if (outNonce != nullptr) {
        memcpy(outNonce, m_nonce, NONCE_LEN);
    }
}

bool Manager::computeHmacWithKey(const uint8_t* key, size_t keyLen,
                                 const uint8_t* data, size_t len,
                                 uint8_t out32[32]) {
    const mbedtls_md_info_t* mdInfo = mbedtls_md_info_from_type(MBEDTLS_MD_SHA256);
    if (mdInfo == nullptr || key == nullptr || out32 == nullptr) return false;

    constexpr size_t BLOCK_SIZE = 64;
    uint8_t keyBlock[BLOCK_SIZE];
    memset(keyBlock, 0, BLOCK_SIZE);

    mbedtls_md_context_t ctx;
    mbedtls_md_init(&ctx);
    if (mbedtls_md_setup(&ctx, mdInfo, 0) != 0) {
        mbedtls_md_free(&ctx);
        return false;
    }

    if (keyLen > BLOCK_SIZE) {
        if (mbedtls_md_starts(&ctx) != 0 ||
            mbedtls_md_update(&ctx, key, keyLen) != 0 ||
            mbedtls_md_finish(&ctx, keyBlock) != 0) {
            mbedtls_md_free(&ctx);
            return false;
        }
    } else {
        memcpy(keyBlock, key, keyLen);
    }

    uint8_t kIpad[BLOCK_SIZE];
    uint8_t kOpad[BLOCK_SIZE];
    for (size_t i = 0; i < BLOCK_SIZE; ++i) {
        kIpad[i] = keyBlock[i] ^ 0x36;
        kOpad[i] = keyBlock[i] ^ 0x5C;
    }

    uint8_t innerHash[32];
    bool ok = (mbedtls_md_starts(&ctx) == 0) &&
              (mbedtls_md_update(&ctx, kIpad, BLOCK_SIZE) == 0) &&
              (len == 0 || mbedtls_md_update(&ctx, data, len) == 0) &&
              (mbedtls_md_finish(&ctx, innerHash) == 0);

    if (ok) {
        ok = (mbedtls_md_starts(&ctx) == 0) &&
             (mbedtls_md_update(&ctx, kOpad, BLOCK_SIZE) == 0) &&
             (mbedtls_md_update(&ctx, innerHash, sizeof(innerHash)) == 0) &&
             (mbedtls_md_finish(&ctx, out32) == 0);
    }

    mbedtls_md_free(&ctx);
    memset(keyBlock, 0, sizeof(keyBlock));
    memset(kIpad, 0, sizeof(kIpad));
    memset(kOpad, 0, sizeof(kOpad));
    memset(innerHash, 0, sizeof(innerHash));
    return ok;
}

bool Manager::computeHmac(const uint8_t* data, size_t len, uint8_t out32[32]) const {
    return computeHmacWithKey(m_key, KEY_LEN, data, len, out32);
}

static uint32_t readLe32(const uint8_t* p) {
    return static_cast<uint32_t>(p[0]) |
           (static_cast<uint32_t>(p[1]) << 8) |
           (static_cast<uint32_t>(p[2]) << 16) |
           (static_cast<uint32_t>(p[3]) << 24);
}

static bool ctCompare16(const uint8_t* a, const uint8_t* b) {
    uint8_t diff = 0;
    for (size_t i = 0; i < 16; ++i) diff |= (a[i] ^ b[i]);
    return diff == 0;
}

bool Manager::verifyCommandPacket(const uint8_t* pkt, size_t len, uint8_t& outCmd, uint8_t& outParam) {
    if (pkt == nullptr || len != AUTH_PKT_LEN) return false;

    uint8_t cmd = pkt[0];
    uint32_t counter = readLe32(&pkt[1]);
    uint8_t param = pkt[5];

    if (counter <= m_lastCounter) {
        Serial.printf("[SEC] Replay bloqueado: cnt=%lu <= ultimo=%lu\n",
                      static_cast<unsigned long>(counter),
                      static_cast<unsigned long>(m_lastCounter));
        return false;
    }

    uint8_t msg[22];
    msg[0] = cmd;
    memcpy(&msg[1], &pkt[1], 4);
    memcpy(&msg[5], m_nonce, NONCE_LEN);
    msg[21] = param;

    uint8_t digest[32];
    if (!computeHmac(msg, sizeof(msg), digest)) return false;

    if (!ctCompare16(digest, &pkt[6])) {
        Serial.println("[SEC] Firma HMAC-SHA256 invalida!");
        return false;
    }

    m_lastCounter = counter;
    if (m_prefs != nullptr) {
        m_prefs->putUInt("replay_cnt", m_lastCounter);
    }

    outCmd   = cmd;
    outParam = param;
    return true;
}

bool Manager::verifyMacConfigPacket(const uint8_t* pkt, size_t len, uint8_t outMac[6]) {
    if (pkt == nullptr || len != AUTH_MAC_PKT_LEN || outMac == nullptr) return false;

    uint8_t cmd = pkt[0];
    uint32_t counter = readLe32(&pkt[1]);

    if (counter <= m_lastCounter) {
        Serial.println("[SEC] Replay bloqueado en config MAC.");
        return false;
    }

    // Mensaje firmado: [cmd(1) | counter(4 LE) | nonce(16) | mac(6)] = 27 bytes
    uint8_t msg[27];
    msg[0] = cmd;
    memcpy(&msg[1], &pkt[1], 4);
    memcpy(&msg[5], m_nonce, NONCE_LEN);
    memcpy(&msg[21], &pkt[5], 6);

    uint8_t digest[32];
    if (!computeHmac(msg, sizeof(msg), digest)) return false;

    if (!ctCompare16(digest, &pkt[11])) {
        Serial.println("[SEC] Firma HMAC invalida en config MAC.");
        return false;
    }

    m_lastCounter = counter;
    if (m_prefs != nullptr) {
        m_prefs->putUInt("replay_cnt", m_lastCounter);
    }
    memcpy(outMac, &pkt[5], 6);
    return true;
}

bool Manager::runSelfTest() const {
    // 1. Vector oficial RFC 4231 Test Case 2:
    //    Key = "Jefe", Data = "what do ya want for nothing?"
    //    Expected = 5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843
    const uint8_t rfcKey[4]  = {'J', 'e', 'f', 'e'};
    const char*   rfcData    = "what do ya want for nothing?";
    const uint8_t rfcExp[32] = {
        0x5b, 0xdc, 0xc1, 0x46, 0xbf, 0x60, 0x75, 0x4e,
        0x6a, 0x04, 0x24, 0x26, 0x08, 0x95, 0x75, 0xc7,
        0x5a, 0x00, 0x3f, 0x08, 0x9d, 0x27, 0x39, 0x83,
        0x9d, 0xec, 0x58, 0xb9, 0x64, 0xec, 0x38, 0x43
    };

    uint8_t out[32];
    if (!computeHmacWithKey(rfcKey, sizeof(rfcKey),
                            reinterpret_cast<const uint8_t*>(rfcData), strlen(rfcData), out)) {
        return false;
    }
    if (memcmp(out, rfcExp, 32) != 0) return false;

    // 2. Simular paquete Tacoma valido + replay + firma alterada en instancia temporal RAM
    Manager tmp;
    memcpy(tmp.m_key, m_key, KEY_LEN);
    for (size_t i = 0; i < NONCE_LEN; ++i) tmp.m_nonce[i] = static_cast<uint8_t>(0xA0 + i);
    tmp.m_lastCounter = 10;

    uint8_t msg[22];
    msg[0] = 0x10; // CMD_LOCK_DOORS_ONLY
    msg[1] = 11; msg[2] = 0; msg[3] = 0; msg[4] = 0; // counter = 11
    memcpy(&msg[5], tmp.m_nonce, NONCE_LEN);
    msg[21] = 0x06; // param

    uint8_t digest[32];
    if (!tmp.computeHmac(msg, sizeof(msg), digest)) return false;

    uint8_t pkt[AUTH_PKT_LEN];
    pkt[0] = msg[0];
    memcpy(&pkt[1], &msg[1], 4);
    pkt[5] = msg[21];
    memcpy(&pkt[6], digest, 16);

    uint8_t cmd = 0, param = 0;
    // Debe aceptar paquete valido
    if (!tmp.verifyCommandPacket(pkt, sizeof(pkt), cmd, param) || cmd != 0x10 || param != 0x06) {
        return false;
    }
    // Debe rechazar replay (mismo counter 11)
    if (tmp.verifyCommandPacket(pkt, sizeof(pkt), cmd, param)) {
        return false;
    }
    // Debe rechazar firma alterada con counter 12
    pkt[1] = 12;
    pkt[6] ^= 0x01;
    if (tmp.verifyCommandPacket(pkt, sizeof(pkt), cmd, param)) {
        return false;
    }

    return true;
}

void Manager::setStrictMode(bool enabled) {
    m_strictMode = enabled;
    if (m_prefs != nullptr) {
        m_prefs->putBool("strict_auth", m_strictMode);
    }
    Serial.printf("[SEC] Modo estricto HMAC: %s\n", m_strictMode ? "ON" : "OFF (banco)");
}

void Manager::regenerateKey() {
    for (size_t i = 0; i < KEY_LEN; i += 4) {
        uint32_t r = esp_random();
        memcpy(&m_key[i], &r, 4);
    }
    m_lastCounter = 0;
    if (m_prefs != nullptr) {
        m_prefs->putBytes("hmac_key", m_key, KEY_LEN);
        m_prefs->putUInt("replay_cnt", 0);
    }
    Serial.println("[SEC] Nueva llave maestra 256-bit generada en NVS.");
}

void Manager::getFingerprintHex(char out9[9]) const {
    uint8_t fp[32];
    const uint8_t tag[4] = {'F', 'P', '9', '7'};
    if (computeHmac(tag, sizeof(tag), fp)) {
        snprintf(out9, 9, "%02X%02X%02X%02X", fp[0], fp[1], fp[2], fp[3]);
    } else {
        strncpy(out9, "00000000", 9);
    }
}

void Manager::printKeyFingerprint() const {
    char fp[9];
    getFingerprintHex(fp);
    Serial.printf("[SEC] HMAC-256 listo | Huella: %s | Strict=%s | Cnt=%lu\n",
                  fp,
                  m_strictMode ? "ON" : "OFF",
                  static_cast<unsigned long>(m_lastCounter));
}

void Manager::printKeyHex() const {
    Serial.print("[SEC] KEY_HEX=");
    for (size_t i = 0; i < KEY_LEN; ++i) {
        Serial.printf("%02X", m_key[i]);
    }
    Serial.println();
}

} // namespace TacomaSecurity
