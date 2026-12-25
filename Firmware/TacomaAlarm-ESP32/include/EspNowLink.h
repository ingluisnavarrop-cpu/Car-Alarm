#pragma once
#include <Arduino.h>
#include <Preferences.h>
#include "Security.h"

// ============================================================================
// Enlace ESP-NOW preparado para vincular TacomaAlarm Core <-> NovaDomos
// - MAC y canal Wi-Fi de NovaDomos guardados en NVS (sin recompilar)
// - Transmision bajo demanda: enciende radio Wi-Fi ~150 ms y apaga a WIFI_OFF
//   para consumo ~0 mA extra en estacionamiento.
// ============================================================================

namespace TacomaEspNow {

enum MsgType : uint8_t {
    MSG_HEARTBEAT     = 0x01,
    MSG_ALERT_SIREN   = 0x02,
    MSG_DOOR_CHANGE   = 0x03,
    MSG_BATTERY_LOW   = 0x04,
    MSG_ARRIVING_HOME = 0x05,
    MSG_TEST_PING     = 0x7F,
};

struct __attribute__((packed)) NovaPacket {
    char     magic[4];    // "TC97"
    uint8_t  version;     // 1
    uint8_t  msgType;     // MsgType
    uint16_t batteryMv;   // mV bateria Tacoma
    uint8_t  inputMask;   // BIT_IN_*
    uint8_t  relayMask;   // BIT_OUT_*
    uint8_t  eventCode;   // Ultimo EventCode
    uint8_t  reserved;    // 0
    uint32_t seq;         // Contador monotono anti-replay
    uint8_t  hmac8[8];    // Primeros 8 bytes de HMAC-SHA256 sobre bytes [0..15]
};

static_assert(sizeof(NovaPacket) == 24, "NovaPacket debe medir 24 bytes");

class Link {
public:
    void begin(Preferences& prefs, const TacomaSecurity::Manager& sec);

    bool isConfigured() const;
    bool setPeerMac(const uint8_t mac[6]);
    bool setPeerMacFromString(const char* macStr);
    void setChannel(uint8_t ch);
    void clearPeer();

    // Envia un paquete firmado a NovaDomos en modo burst (enciende Wi-Fi y apaga al terminar)
    bool sendBurst(MsgType type, uint16_t batteryMv, uint8_t inputMask, uint8_t relayMask, uint8_t eventCode);

    void printConfig() const;

private:
    Preferences* m_prefs = nullptr;
    const TacomaSecurity::Manager* m_sec = nullptr;
    uint8_t  m_peerMac[6] = {0};
    uint8_t  m_channel    = 6;
    uint32_t m_seq        = 0;
};

} // namespace TacomaEspNow
