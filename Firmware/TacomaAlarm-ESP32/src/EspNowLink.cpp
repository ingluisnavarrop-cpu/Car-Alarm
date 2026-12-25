#include "EspNowLink.h"
#include <WiFi.h>
#include <esp_now.h>
#include <esp_wifi.h>
#include <string.h>

namespace TacomaEspNow {

static volatile bool g_txDone = false;
static volatile bool g_txOk   = false;

static void onEspNowSent(const wifi_tx_info_t* /*txInfo*/, esp_now_send_status_t status) {
    g_txOk   = (status == ESP_NOW_SEND_SUCCESS);
    g_txDone = true;
}

void Link::begin(Preferences& prefs, const TacomaSecurity::Manager& sec) {
    m_prefs = &prefs;
    m_sec   = &sec;

    if (m_prefs->getBytesLength("nova_mac") == 6) {
        m_prefs->getBytes("nova_mac", m_peerMac, 6);
    } else {
        memset(m_peerMac, 0, sizeof(m_peerMac));
    }

    m_channel = m_prefs->getUChar("nova_ch", 6);
    if (m_channel < 1 || m_channel > 13) m_channel = 6;

    m_seq = m_prefs->getUInt("nova_seq", 0);

    // Mantener Wi-Fi apagado por defecto para ahorro maximo de bateria
    WiFi.mode(WIFI_OFF);
}

bool Link::isConfigured() const {
    for (int i = 0; i < 6; ++i) {
        if (m_peerMac[i] != 0) return true;
    }
    return false;
}

bool Link::setPeerMac(const uint8_t mac[6]) {
    if (mac == nullptr) return false;
    memcpy(m_peerMac, mac, 6);
    if (m_prefs != nullptr) {
        m_prefs->putBytes("nova_mac", m_peerMac, 6);
    }
    printConfig();
    return true;
}

bool Link::setPeerMacFromString(const char* macStr) {
    if (macStr == nullptr) return false;
    unsigned int b[6] = {0};
    if (sscanf(macStr, "%x:%x:%x:%x:%x:%x", &b[0], &b[1], &b[2], &b[3], &b[4], &b[5]) != 6) {
        return false;
    }
    uint8_t parsed[6];
    for (int i = 0; i < 6; ++i) {
        parsed[i] = static_cast<uint8_t>(b[i] & 0xFF);
    }
    return setPeerMac(parsed);
}

void Link::setChannel(uint8_t ch) {
    if (ch < 1 || ch > 13) return;
    m_channel = ch;
    if (m_prefs != nullptr) {
        m_prefs->putUChar("nova_ch", m_channel);
    }
    printConfig();
}

void Link::clearPeer() {
    memset(m_peerMac, 0, sizeof(m_peerMac));
    if (m_prefs != nullptr) {
        m_prefs->putBytes("nova_mac", m_peerMac, 6);
    }
    Serial.println("[ESPNOW] Peer NovaDomos borrado (deshabilitado).");
}

bool Link::sendBurst(MsgType type, uint16_t batteryMv, uint8_t inputMask, uint8_t relayMask, uint8_t eventCode) {
    if (!isConfigured()) {
        Serial.println("[ESPNOW] Omitido: MAC de NovaDomos aun no configurada.");
        return false;
    }

    NovaPacket pkt{};
    memcpy(pkt.magic, "TC97", 4);
    pkt.version   = 1;
    pkt.msgType   = static_cast<uint8_t>(type);
    pkt.batteryMv = batteryMv;
    pkt.inputMask = inputMask;
    pkt.relayMask = relayMask;
    pkt.eventCode = eventCode;
    pkt.reserved  = 0;
    pkt.seq       = ++m_seq;

    if (m_prefs != nullptr) {
        m_prefs->putUInt("nova_seq", m_seq);
    }

    if (m_sec != nullptr) {
        uint8_t fullHmac[32];
        if (m_sec->computeHmac(reinterpret_cast<const uint8_t*>(&pkt), 16, fullHmac)) {
            memcpy(pkt.hmac8, fullHmac, 8);
        }
    }

    // Encender radio Wi-Fi STA solo el instante del envio (coexiste con NimBLE)
    WiFi.mode(WIFI_STA);
    WiFi.disconnect(false, true);
    esp_wifi_set_channel(m_channel, WIFI_SECOND_CHAN_NONE);
    delay(20); // Estabilizar sintetizador RF antes del primer paquete ESP-NOW

    bool ok = false;
    uint8_t attemptsUsed = 0;
    if (esp_now_init() == ESP_OK) {
        esp_now_register_send_cb(onEspNowSent);

        esp_now_peer_info_t peer{};
        memcpy(peer.peer_addr, m_peerMac, 6);
        peer.channel = m_channel;
        peer.encrypt = false; // Autenticacion e integridad cubiertas por HMAC-SHA256 + seq

        if (esp_now_add_peer(&peer) == ESP_OK) {
            constexpr uint8_t MAX_ATTEMPTS = 3;
            for (uint8_t attempt = 1; attempt <= MAX_ATTEMPTS; ++attempt) {
                attemptsUsed = attempt;
                g_txDone = false;
                g_txOk   = false;
                if (esp_now_send(m_peerMac, reinterpret_cast<const uint8_t*>(&pkt), sizeof(pkt)) == ESP_OK) {
                    uint32_t t0 = millis();
                    while (!g_txDone && (millis() - t0 < 100)) {
                        delay(2);
                    }
                    if (g_txDone && g_txOk) {
                        ok = true;
                        break;
                    }
                }
                if (attempt < MAX_ATTEMPTS) {
                    delay(30);
                }
            }
        }
        esp_now_deinit();
    }

    // Apagar Wi-Fi inmediatamente (0 mA extra en reposo)
    WiFi.mode(WIFI_OFF);

    Serial.printf("[ESPNOW] Burst type=0x%02X seq=%lu ch=%u (try=%u/3) -> %s\n",
                  pkt.msgType,
                  static_cast<unsigned long>(pkt.seq),
                  m_channel,
                  attemptsUsed,
                  ok ? "ACK_OK" : "NO_ACK (NovaDomos fuera de rango o sin receptor aun)");
    return ok;
}

void Link::printConfig() const {
    if (!isConfigured()) {
        Serial.printf("[ESPNOW] Listo (sin MAC de NovaDomos aun) | Canal=%u | Usa: m AA:BB:CC:DD:EE:FF\n",
                      m_channel);
    } else {
        Serial.printf("[ESPNOW] Peer NovaDomos: %02X:%02X:%02X:%02X:%02X:%02X | Canal=%u | Seq=%lu\n",
                      m_peerMac[0], m_peerMac[1], m_peerMac[2],
                      m_peerMac[3], m_peerMac[4], m_peerMac[5],
                      m_channel,
                      static_cast<unsigned long>(m_seq));
    }
}

} // namespace TacomaEspNow
