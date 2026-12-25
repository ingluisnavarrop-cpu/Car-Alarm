#pragma once
#include <stdint.h>

// ============================================================================
// Perfil BLE GATT - TacomaAlarm Fase 2 (Bidireccional) v0.3.0
// Referencia: DISENO_ESP32_FASE2.md
// ============================================================================

namespace TacomaBle {

constexpr const char* DEVICE_NAME = "TacomaAlarm-ESP32";

// UUIDs personalizados (sufijo ASCII hex "tacoma" = 7461636f6d61)
constexpr const char* SERVICE_UUID           = "7a630001-9719-4c61-b2a0-7461636f6d61";
constexpr const char* CHAR_AUTH_NONCE_UUID   = "7a630002-9719-4c61-b2a0-7461636f6d61";
constexpr const char* CHAR_TX_CMD_UUID       = "7a630003-9719-4c61-b2a0-7461636f6d61";
constexpr const char* CHAR_RX_TELEMETRY_UUID = "7a630004-9719-4c61-b2a0-7461636f6d61";
constexpr const char* CHAR_EVENT_LOG_UUID    = "7a630005-9719-4c61-b2a0-7461636f6d61";

// Bits de mascara para entradas optoaisladas
constexpr uint8_t BIT_IN_IGN   = (1 << 0);
constexpr uint8_t BIT_IN_DOOR  = (1 << 1);
constexpr uint8_t BIT_IN_HOOD  = (1 << 2);
constexpr uint8_t BIT_IN_ARM   = (1 << 3);
constexpr uint8_t BIT_IN_SIREN = (1 << 4);
constexpr uint8_t BIT_IN_AUX   = (1 << 5);

// Bits de mascara para salidas de rele
constexpr uint8_t BIT_OUT_LOCK   = (1 << 0);
constexpr uint8_t BIT_OUT_UNLOCK = (1 << 1);
constexpr uint8_t BIT_OUT_LIGHTS = (1 << 2);
constexpr uint8_t BIT_OUT_AUX    = (1 << 3);

// Comandos BLE GATT (paquete estandar 22B con HMAC-SHA256 + anti-replay)
enum CommandId : uint8_t {
    CMD_PING              = 0x01,
    CMD_LOCK_DOORS_ONLY   = 0x10,
    CMD_UNLOCK_DOORS_ONLY = 0x11,
    CMD_FLASH_LIGHTS      = 0x12,
    CMD_AUX_PULSE         = 0x13,
    CMD_ARRIVING_HOME     = 0x14, // Envia aviso manual "Llegando a casa" a NovaDomos

    // Bitacora LittleFS
    CMD_GET_LOG           = 0x20, // Envia ultimos eventos por CHAR_EVENT_LOG
    CMD_CLEAR_LOG         = 0x21, // Borra /events.log

    // Configuracion remota persistente en NVS
    CMD_SET_LOCK_PULSE    = 0x30, // param: decimas de segundo (3..20 -> 300..2000 ms)
    CMD_SET_LIGHTS_SEC    = 0x31, // param: segundos luces bienvenida (1..30 s)
    CMD_SET_NOVA_CH       = 0x32, // param: canal Wi-Fi NovaDomos (1..13)
    CMD_SET_STRICT_AUTH   = 0x33, // param: 0=OFF (banco), 1=ON (produccion)
    CMD_SET_NOVA_MAC      = 0x34, // Paquete extendido 27B: [0x34|cnt(4)|mac(6)|hmac16(16)]
    CMD_SET_AUTO_ARRIVE   = 0x35, // param: 0=solo manual (default), 1=automatico con Ignicion ON

    // Mantenimiento inalambrico OTA (SoftAP temporal sin sacar placa del tablero)
    CMD_START_OTA         = 0x40, // param: minutos ventana OTA (1..10, default 3)
    CMD_STOP_OTA          = 0x41, // Apaga AP OTA inmediatamente
};

// Eventos de bitacora
enum EventCode : uint8_t {
    EVT_BOOT          = 0x01,
    EVT_BLE_CONNECTED = 0x02,
    EVT_BLE_DISCONN   = 0x03,
    EVT_AUTH_FAIL     = 0x04,
    EVT_CONFIG_SAVED  = 0x05,
    EVT_OTA_STARTED   = 0x06,
    EVT_CMD_LOCK      = 0x10,
    EVT_CMD_UNLOCK    = 0x11,
    EVT_CMD_LIGHTS    = 0x12,
    EVT_CMD_AUX       = 0x13,
    EVT_ARRIVING_HOME = 0x14,
    EVT_SIREN_TRIGGER = 0x20,
    EVT_DOOR_OPEN     = 0x21,
    EVT_BATTERY_LOW   = 0x22,
    EVT_SHOCK_DETECT  = 0x23,
};

// Paquete compacto de telemetria (16 bytes, little-endian)
struct __attribute__((packed)) TelemetryPacket {
    uint8_t  version;      // 1
    uint16_t batteryMv;    // mV estimados de bateria (ej. 12650 = 12.65V)
    uint8_t  inputMask;    // Bits BIT_IN_*
    uint8_t  relayMask;    // Bits BIT_OUT_*
    int16_t  tempC_x10;    // Decimas de grado C (-32768 = sin sensor)
    int8_t   rssi;         // Ultimo RSSI BLE en dBm (0 si no hay cliente)
    uint32_t uptimeSec;    // Segundos desde encendido
    uint8_t  lastEvent;    // Ultimo EventCode
    uint8_t  flags;        // bit0=otaActive, bit1=bme280Ok, bit2=mpu6050Ok, bit3=novaConfigured, bit4=autoArriveOn
    uint8_t  reserved[2];  // Reservado para expansion futura
};

static_assert(sizeof(TelemetryPacket) == 16, "TelemetryPacket debe medir 16 bytes");

} // namespace TacomaBle
