#include <Arduino.h>
#include <LittleFS.h>
#include <Preferences.h>
#include <NimBLEDevice.h>
#include <esp_ota_ops.h>
#include <esp_task_wdt.h>
#include "PinMap.h"
#include "BleProtocol.h"
#include "Security.h"
#include "EventLog.h"
#include "EspNowLink.h"
#include "Sensors.h"
#include "OtaManager.h"

#ifndef TACOMA_FW_VERSION
#define TACOMA_FW_VERSION "0.3.0"
#endif

// ============================================================================
// Estado global del nodo
// ============================================================================
struct RelayPulse {
    uint8_t pin;
    uint8_t maskBit;
    const char* name;
    bool active;
    uint32_t endMs;
};

static RelayPulse g_relays[4] = {
    { TacomaPins::OUT_LOCK,   TacomaBle::BIT_OUT_LOCK,   "K1_LOCK",   false, 0 },
    { TacomaPins::OUT_UNLOCK, TacomaBle::BIT_OUT_UNLOCK, "K2_UNLOCK", false, 0 },
    { TacomaPins::OUT_LIGHTS, TacomaBle::BIT_OUT_LIGHTS, "K3_LIGHTS", false, 0 },
    { TacomaPins::OUT_AUX,    TacomaBle::BIT_OUT_AUX,    "K4_AUX",    false, 0 },
};

static NimBLEServer*         g_server        = nullptr;
static NimBLECharacteristic* g_charNonce     = nullptr;
static NimBLECharacteristic* g_charCmd       = nullptr;
static NimBLECharacteristic* g_charTelemetry = nullptr;
static NimBLECharacteristic* g_charEventLog  = nullptr;

static Preferences             g_prefs;
static TacomaSecurity::Manager g_security;
static TacomaLog::EventLogger  g_eventLog;
static TacomaEspNow::Link      g_espNow;
static TacomaSensors::Manager  g_sensors;
static TacomaOta::Manager      g_ota;

static bool     g_bleConnected = false;
static uint16_t g_connHandle   = 0;
static uint8_t  g_lastEvent    = TacomaBle::EVT_BOOT;
static uint32_t g_bootCount    = 0;
static bool     g_fsReady      = false;

// Parametros configurables persistidos en NVS
static uint16_t g_lockPulseMs  = 600;   // 300..2000 ms
static uint8_t  g_lightsSec    = 10;    // 1..30 s
static bool     g_autoArrive   = false; // Por defecto SOLO manual (usuario elige)

// Control de auto-aviso "Llegando a casa" (solo si g_autoArrive == true)
static uint32_t g_lastArrivePingMs = 0;
static uint32_t g_arriveCooldownUntilMs = 0;

// Heartbeat ultra-ligero de presencia hacia NovaDomos (cada 15 min, ~150 ms de radio)
static constexpr uint32_t NOVA_HEARTBEAT_INTERVAL_MS = 900000UL;
static uint32_t g_lastNovaHeartbeatMs = 0;
static bool     g_initialHeartbeatSent = false;

// Debounce de entradas (60 ms)
static uint8_t  g_rawInputMask    = 0;
static uint8_t  g_stableInputMask = 0;
static uint32_t g_inputChangeMs   = 0;
static bool     g_inputsSeeded    = false;

// Guardia de bateria baja (solo cuando hay 12V reales > 6.0V, no en USB-C banco)
static constexpr uint16_t VBAT_VEHICLE_MIN_MV = 6000;
static constexpr uint16_t VBAT_LOW_THRESH_MV  = 11600;
static uint32_t g_lowBatStartMs = 0;
static bool     g_lowBatLatched = false;

static uint32_t g_lastTelemetryMs = 0;
static uint32_t g_lastLogMs       = 0;
static uint32_t g_lastBlinkMs     = 0;
static bool     g_ledState        = false;
static String   g_serialBuf;

// ============================================================================
// Utilidades de hardware y telemetria
// ============================================================================
static void rotateAuthNonce() {
    uint8_t nonce[TacomaSecurity::NONCE_LEN];
    g_security.rotateNonce(nonce);
    if (g_charNonce != nullptr) {
        g_charNonce->setValue(nonce, sizeof(nonce));
        if (g_bleConnected) {
            g_charNonce->notify();
        }
    }
}

static void triggerRelayPulse(uint8_t index, uint32_t durationMs) {
    if (index >= 4) return;
    RelayPulse& r = g_relays[index];
    digitalWrite(r.pin, HIGH);
    r.active = true;
    r.endMs  = millis() + durationMs;
    Serial.printf("[RELAY] %s (GPIO%u) -> ON por %lu ms\n",
                  r.name, r.pin, static_cast<unsigned long>(durationMs));
}

static void updateRelayPulses() {
    uint32_t now = millis();
    for (auto& r : g_relays) {
        if (r.active && static_cast<int32_t>(now - r.endMs) >= 0) {
            digitalWrite(r.pin, LOW);
            r.active = false;
            Serial.printf("[RELAY] %s (GPIO%u) -> OFF\n", r.name, r.pin);
        }
    }
}

static uint16_t readBatteryMv() {
    uint32_t sumMv = 0;
    for (int i = 0; i < 8; ++i) {
        sumMv += analogReadMilliVolts(TacomaPins::ADC_VBAT);
    }
    float pinMv = static_cast<float>(sumMv) / 8.0f;
    float batMv = pinMv * TacomaPins::VBAT_DIVIDER_RATIO;
    if (batMv < 0.0f) batMv = 0.0f;
    if (batMv > 65535.0f) batMv = 65535.0f;
    return static_cast<uint16_t>(batMv + 0.5f);
}

static uint8_t readRawInputMask() {
    uint8_t mask = 0;
    if (digitalRead(TacomaPins::IN_IGN)   == LOW) mask |= TacomaBle::BIT_IN_IGN;
    if (digitalRead(TacomaPins::IN_DOOR)  == LOW) mask |= TacomaBle::BIT_IN_DOOR;
    if (digitalRead(TacomaPins::IN_HOOD)  == LOW) mask |= TacomaBle::BIT_IN_HOOD;
    if (digitalRead(TacomaPins::IN_ARM)   == LOW) mask |= TacomaBle::BIT_IN_ARM;
    if (digitalRead(TacomaPins::IN_SIREN) == LOW) mask |= TacomaBle::BIT_IN_SIREN;
    if (digitalRead(TacomaPins::IN_AUX)   == LOW) mask |= TacomaBle::BIT_IN_AUX;
    return mask;
}

static uint8_t getRelayMask() {
    uint8_t mask = 0;
    for (const auto& r : g_relays) {
        if (r.active) mask |= r.maskBit;
    }
    return mask;
}

static void notifyEventLine(const char* line) {
    if (g_charEventLog != nullptr && line != nullptr) {
        g_charEventLog->setValue(reinterpret_cast<const uint8_t*>(line), strlen(line));
        if (g_bleConnected) {
            g_charEventLog->notify();
            delay(20);
        }
    }
}

static void recordEvent(uint8_t evtCode, const char* text) {
    g_lastEvent = evtCode;
    char line[96] = {0};
    g_eventLog.append(evtCode, text, line, sizeof(line));
    notifyEventLine(line);
}

static void sendEspNowIfIdle(TacomaEspNow::MsgType type, uint8_t evtCode) {
    if (g_ota.isActive()) return; // No interrumpir AP OTA si esta activo
    g_espNow.sendBurst(type, readBatteryMv(), g_stableInputMask, getRelayMask(), evtCode);
}

static TacomaBle::TelemetryPacket buildTelemetry() {
    TacomaBle::TelemetryPacket pkt{};
    pkt.version   = 1;
    pkt.batteryMv = readBatteryMv();
    pkt.inputMask = g_stableInputMask;
    pkt.relayMask = getRelayMask();
    pkt.tempC_x10 = g_sensors.getTempC_x10();
    pkt.rssi      = 0;
    if (g_bleConnected && g_server != nullptr) {
        int8_t rssiVal = 0;
        if (ble_gap_conn_rssi(g_connHandle, &rssiVal) == 0) {
            pkt.rssi = rssiVal;
        }
    }
    pkt.uptimeSec = millis() / 1000UL;
    pkt.lastEvent = g_lastEvent;
    pkt.flags =
        (g_ota.isActive()        ? (1 << 0) : 0) |
        (g_sensors.hasBme280()   ? (1 << 1) : 0) |
        (g_sensors.hasMpu6050()  ? (1 << 2) : 0) |
        (g_espNow.isConfigured() ? (1 << 3) : 0) |
        (g_autoArrive            ? (1 << 4) : 0);
    return pkt;
}

static void printStatusReport() {
    auto t = buildTelemetry();
    Serial.printf(
        "[STATUS] up=%lus | BLE=%s (RSSI=%d dBm) | Vbat_est=%.2fV | IN=0x%02X | RLY=0x%02X | FLG=0x%02X | Heap=%lu B\n",
        static_cast<unsigned long>(t.uptimeSec),
        g_bleConnected ? "CONECTADO" : "ANUNCIANDO",
        t.rssi,
        t.batteryMv / 1000.0f,
        t.inputMask,
        t.relayMask,
        t.flags,
        static_cast<unsigned long>(ESP.getFreeHeap())
    );
}

static void updateDebouncedInputs() {
    uint8_t raw = readRawInputMask();
    uint32_t now = millis();

    if (!g_inputsSeeded) {
        g_rawInputMask    = raw;
        g_stableInputMask = raw;
        g_inputChangeMs   = now;
        g_inputsSeeded    = true;
        return;
    }

    if (raw != g_rawInputMask) {
        g_rawInputMask  = raw;
        g_inputChangeMs = now;
        return;
    }

    if ((now - g_inputChangeMs) >= 60 && raw != g_stableInputMask) {
        uint8_t changed = raw ^ g_stableInputMask;
        uint8_t rising  = raw & static_cast<uint8_t>(~g_stableInputMask);
        g_stableInputMask = raw;

        if (g_bleConnected && g_charTelemetry != nullptr) {
            auto t = buildTelemetry();
            g_charTelemetry->setValue(reinterpret_cast<const uint8_t*>(&t), sizeof(t));
            g_charTelemetry->notify();
        }

        bool espNowSent = false;
        if (rising & TacomaBle::BIT_IN_SIREN) {
            Serial.println("[ALERTA] Disparo de sirena detectado!");
            recordEvent(TacomaBle::EVT_SIREN_TRIGGER, "SIREN_TRIGGER");
            sendEspNowIfIdle(TacomaEspNow::MSG_ALERT_SIREN, TacomaBle::EVT_SIREN_TRIGGER);
            espNowSent = true;
        }
        if (rising & TacomaBle::BIT_IN_DOOR) {
            recordEvent(TacomaBle::EVT_DOOR_OPEN, "DOOR_OPEN");
            if (!espNowSent) {
                sendEspNowIfIdle(TacomaEspNow::MSG_DOOR_CHANGE, TacomaBle::EVT_DOOR_OPEN);
                espNowSent = true;
            }
        }
        constexpr uint8_t SYNC_MASK = TacomaBle::BIT_IN_IGN |
                                      TacomaBle::BIT_IN_DOOR |
                                      TacomaBle::BIT_IN_HOOD |
                                      TacomaBle::BIT_IN_ARM |
                                      TacomaBle::BIT_IN_SIREN;
        if (!espNowSent && (changed & SYNC_MASK)) {
            Serial.printf("[ESTADO] Entradas actualizadas -> IN=0x%02X (Ign=%u Pta=%u Cof=%u Arm=%u Sir=%u)\n",
                          raw,
                          (raw & TacomaBle::BIT_IN_IGN)   ? 1 : 0,
                          (raw & TacomaBle::BIT_IN_DOOR)  ? 1 : 0,
                          (raw & TacomaBle::BIT_IN_HOOD)  ? 1 : 0,
                          (raw & TacomaBle::BIT_IN_ARM)   ? 1 : 0,
                          (raw & TacomaBle::BIT_IN_SIREN) ? 1 : 0);
            sendEspNowIfIdle(TacomaEspNow::MSG_HEARTBEAT, g_lastEvent);
        }
    }
}

static void updateBatteryGuard() {
    uint16_t vbat = readBatteryMv();
    if (vbat < VBAT_VEHICLE_MIN_MV) {
        g_lowBatStartMs = 0;
        g_lowBatLatched = false;
        return;
    }

    if (vbat < VBAT_LOW_THRESH_MV) {
        if (g_lowBatStartMs == 0) {
            g_lowBatStartMs = millis();
        } else if (!g_lowBatLatched && (millis() - g_lowBatStartMs >= 15000UL)) {
            g_lowBatLatched = true;
            Serial.printf("[ALERTA] Bateria baja sostenida: %.2fV\n", vbat / 1000.0f);
            recordEvent(TacomaBle::EVT_BATTERY_LOW, "BATTERY_LOW");
            sendEspNowIfIdle(TacomaEspNow::MSG_BATTERY_LOW, TacomaBle::EVT_BATTERY_LOW);
        }
    } else if (vbat > (VBAT_LOW_THRESH_MV + 300)) {
        g_lowBatStartMs = 0;
        g_lowBatLatched = false;
    }
}

static void executeCommand(uint8_t cmd, uint8_t param) {
    switch (cmd) {
        case TacomaBle::CMD_PING:
            Serial.println("[BLE CMD] PING OK");
            break;
        case TacomaBle::CMD_LOCK_DOORS_ONLY:
            triggerRelayPulse(0, g_lockPulseMs);
            recordEvent(TacomaBle::EVT_CMD_LOCK, "LOCK_DOORS_ONLY");
            break;
        case TacomaBle::CMD_UNLOCK_DOORS_ONLY:
            triggerRelayPulse(1, g_lockPulseMs);
            recordEvent(TacomaBle::EVT_CMD_UNLOCK, "UNLOCK_DOORS_ONLY");
            break;
        case TacomaBle::CMD_FLASH_LIGHTS: {
            uint32_t durMs = (param >= 1 && param <= 30)
                ? (static_cast<uint32_t>(param) * 1000UL)
                : (static_cast<uint32_t>(g_lightsSec) * 1000UL);
            triggerRelayPulse(2, durMs);
            recordEvent(TacomaBle::EVT_CMD_LIGHTS, "FLASH_LIGHTS");
            break;
        }
        case TacomaBle::CMD_AUX_PULSE:
            triggerRelayPulse(3, g_lockPulseMs);
            recordEvent(TacomaBle::EVT_CMD_AUX, "AUX_PULSE");
            break;
        case TacomaBle::CMD_ARRIVING_HOME:
            recordEvent(TacomaBle::EVT_ARRIVING_HOME, "ARRIVING_HOME_MANUAL");
            sendEspNowIfIdle(TacomaEspNow::MSG_ARRIVING_HOME, TacomaBle::EVT_ARRIVING_HOME);
            break;
        case TacomaBle::CMD_GET_LOG:
            g_eventLog.forEachRecent(20, notifyEventLine);
            break;
        case TacomaBle::CMD_CLEAR_LOG:
            g_eventLog.clear();
            break;
        case TacomaBle::CMD_SET_LOCK_PULSE:
            if (param >= 3 && param <= 20) {
                g_lockPulseMs = static_cast<uint16_t>(param) * 100U;
                g_prefs.putUShort("lock_ms", g_lockPulseMs);
                Serial.printf("[CFG] Pulso seguros = %u ms\n", g_lockPulseMs);
                recordEvent(TacomaBle::EVT_CONFIG_SAVED, "CFG_LOCK_PULSE");
            }
            break;
        case TacomaBle::CMD_SET_LIGHTS_SEC:
            if (param >= 1 && param <= 30) {
                g_lightsSec = param;
                g_prefs.putUChar("lights_s", g_lightsSec);
                Serial.printf("[CFG] Luces bienvenida = %u s\n", g_lightsSec);
                recordEvent(TacomaBle::EVT_CONFIG_SAVED, "CFG_LIGHTS_SEC");
            }
            break;
        case TacomaBle::CMD_SET_NOVA_CH:
            if (param >= 1 && param <= 13) {
                g_espNow.setChannel(param);
                recordEvent(TacomaBle::EVT_CONFIG_SAVED, "CFG_NOVA_CH");
            }
            break;
        case TacomaBle::CMD_SET_STRICT_AUTH:
            g_security.setStrictMode(param != 0);
            recordEvent(TacomaBle::EVT_CONFIG_SAVED, "CFG_STRICT_AUTH");
            break;
        case TacomaBle::CMD_SET_AUTO_ARRIVE:
            g_autoArrive = (param != 0);
            g_prefs.putBool("auto_arrive", g_autoArrive);
            Serial.printf("[CFG] Aviso 'Llegando a casa' automatico: %s\n",
                          g_autoArrive ? "ON" : "OFF (solo manual)");
            recordEvent(TacomaBle::EVT_CONFIG_SAVED, "CFG_AUTO_ARRIVE");
            break;
        case TacomaBle::CMD_START_OTA: {
            char fp[9];
            g_security.getFingerprintHex(fp);
            if (g_ota.start(param == 0 ? 3 : param, fp)) {
                recordEvent(TacomaBle::EVT_OTA_STARTED, "OTA_AP_STARTED");
            }
            break;
        }
        case TacomaBle::CMD_STOP_OTA:
            g_ota.stop();
            break;
        default:
            Serial.printf("[BLE CMD] Comando desconocido: 0x%02X\n", cmd);
            break;
    }
}

// ============================================================================
// Callbacks BLE GATT (NimBLE 2.x)
// ============================================================================
class ServerCallbacks : public NimBLEServerCallbacks {
    void onConnect(NimBLEServer* pServer, NimBLEConnInfo& connInfo) override {
        g_bleConnected = true;
        g_connHandle   = connInfo.getConnHandle();
        rotateAuthNonce();
        Serial.printf("[BLE] Cliente conectado: %s (handle=%u)\n",
                      connInfo.getAddress().toString().c_str(),
                      g_connHandle);
        recordEvent(TacomaBle::EVT_BLE_CONNECTED, "BLE_CONNECTED");
    }

    void onDisconnect(NimBLEServer* pServer, NimBLEConnInfo& connInfo, int reason) override {
        g_bleConnected = false;
        g_connHandle   = 0;
        Serial.printf("[BLE] Cliente desconectado (reason=%d) -> reiniciando anuncio\n", reason);
        recordEvent(TacomaBle::EVT_BLE_DISCONN, "BLE_DISCONNECTED");
        NimBLEDevice::startAdvertising();
    }
};

class CommandCallbacks : public NimBLECharacteristicCallbacks {
    void onWrite(NimBLECharacteristic* pChar, NimBLEConnInfo& connInfo) override {
        std::string val = pChar->getValue();
        if (val.empty()) return;

        const uint8_t* data = reinterpret_cast<const uint8_t*>(val.data());
        size_t len = val.size();

        // 1. Paquete extendido autenticado de 27 bytes (CMD_SET_NOVA_MAC)
        if (len == TacomaSecurity::AUTH_MAC_PKT_LEN && data[0] == TacomaBle::CMD_SET_NOVA_MAC) {
            uint8_t newMac[6];
            if (!g_security.verifyMacConfigPacket(data, len, newMac)) {
                recordEvent(TacomaBle::EVT_AUTH_FAIL, "AUTH_MAC_FAIL");
                return;
            }
            g_espNow.setPeerMac(newMac);
            recordEvent(TacomaBle::EVT_CONFIG_SAVED, "CFG_NOVA_MAC");
            rotateAuthNonce();
            return;
        }

        // 2. Paquete estandar autenticado de 22 bytes
        if (len == TacomaSecurity::AUTH_PKT_LEN) {
            uint8_t cmd = 0, param = 0;
            if (!g_security.verifyCommandPacket(data, len, cmd, param)) {
                recordEvent(TacomaBle::EVT_AUTH_FAIL, "AUTH_HMAC_FAIL");
                return;
            }
            Serial.printf("[BLE CMD] HMAC-256 OK -> cmd=0x%02X param=0x%02X\n", cmd, param);
            executeCommand(cmd, param);
            rotateAuthNonce();
            return;
        }

        // 3. Modo banco (1 o 2 bytes sin HMAC cuando strict=OFF)
        if (!g_security.isStrictMode() && (len == 1 || len == 2)) {
            uint8_t cmd   = data[0];
            uint8_t param = (len == 2) ? data[1] : 0;
            Serial.printf("[BLE CMD] Modo banco -> cmd=0x%02X param=0x%02X\n", cmd, param);
            executeCommand(cmd, param);
            return;
        }

        Serial.printf("[BLE CMD] Rechazado (%u bytes, strict=%s)\n",
                      static_cast<unsigned>(len),
                      g_security.isStrictMode() ? "ON" : "OFF");
        recordEvent(TacomaBle::EVT_AUTH_FAIL, "AUTH_REJECTED");
    }
};

// ============================================================================
// Inicializacion
// ============================================================================
static void initHardwarePins() {
    for (const auto& r : g_relays) {
        pinMode(r.pin, OUTPUT);
        digitalWrite(r.pin, LOW);
    }

    pinMode(TacomaPins::LED_PCB, OUTPUT);
    digitalWrite(TacomaPins::LED_PCB, LOW);
    pinMode(TacomaPins::LED_BOARD, OUTPUT);
    digitalWrite(TacomaPins::LED_BOARD, LOW);

    pinMode(TacomaPins::IN_IGN,   INPUT);
    pinMode(TacomaPins::IN_DOOR,  INPUT);
    pinMode(TacomaPins::IN_HOOD,  INPUT);
    pinMode(TacomaPins::IN_ARM,   INPUT_PULLUP);
    pinMode(TacomaPins::IN_SIREN, INPUT_PULLUP);
    pinMode(TacomaPins::IN_AUX,   INPUT_PULLUP);

    analogReadResolution(12);
    analogSetPinAttenuation(TacomaPins::ADC_VBAT, ADC_11db);
}

static void initStorageAndSubsystems() {
    esp_ota_mark_app_valid_cancel_rollback();

    if (g_prefs.begin("tacoma", false)) {
        g_bootCount   = g_prefs.getUInt("boot_cnt", 0) + 1;
        g_prefs.putUInt("boot_cnt", g_bootCount);
        g_lockPulseMs = g_prefs.getUShort("lock_ms", 600);
        g_lightsSec   = g_prefs.getUChar("lights_s", 10);
        g_autoArrive  = g_prefs.getBool("auto_arrive", false);
        if (g_lockPulseMs < 300 || g_lockPulseMs > 2000) g_lockPulseMs = 600;
        if (g_lightsSec < 1 || g_lightsSec > 30) g_lightsSec = 10;
    }

    g_fsReady = LittleFS.begin(true, "/littlefs", 5, "littlefs");
    g_eventLog.begin(g_fsReady, g_bootCount);
    g_security.begin(g_prefs);
    g_espNow.begin(g_prefs, g_security);
    g_sensors.begin();

    const esp_partition_t* running = esp_ota_get_running_partition();
    if (running != nullptr) {
        Serial.printf("[SYS] OTA slot activo: %s | Offset: 0x%06lX | Tamano: %lu KB\n",
                      running->label,
                      static_cast<unsigned long>(running->address),
                      static_cast<unsigned long>(running->size / 1024UL));
    }
    Serial.printf("[SYS] NVS boot_cnt=%lu | LittleFS=%s (%lu / %lu KB) | Lock=%ums | Lights=%us\n",
                  static_cast<unsigned long>(g_bootCount),
                  g_fsReady ? "OK" : "ERROR",
                  g_fsReady ? static_cast<unsigned long>(LittleFS.usedBytes() / 1024UL) : 0UL,
                  g_fsReady ? static_cast<unsigned long>(LittleFS.totalBytes() / 1024UL) : 0UL,
                  g_lockPulseMs,
                  g_lightsSec);

    bool secOk = g_security.runSelfTest();
    Serial.printf("[SEC] Self-Test HMAC-256 (RFC4231 + Anti-Replay): %s\n", secOk ? "PASS" : "FAIL");
    g_security.printKeyFingerprint();
    g_espNow.printConfig();

    esp_err_t wdtErr = esp_task_wdt_add(nullptr);
    if (wdtErr == ESP_ERR_INVALID_STATE) {
        esp_task_wdt_config_t wdtCfg = {
            .timeout_ms = 8000,
            .idle_core_mask = 0,
            .trigger_panic = true,
        };
        esp_task_wdt_init(&wdtCfg);
        wdtErr = esp_task_wdt_add(nullptr);
    }
    Serial.printf("[SYS] Hardware Watchdog (TWDT): %s\n", (wdtErr == ESP_OK) ? "ACTIVO" : "OMITIDO");
}

static void initBleGatt() {
    NimBLEDevice::init(TacomaBle::DEVICE_NAME);
    NimBLEDevice::setPower(9);

    g_server = NimBLEDevice::createServer();
    g_server->setCallbacks(new ServerCallbacks());

    NimBLEService* svc = g_server->createService(TacomaBle::SERVICE_UUID);

    g_charNonce = svc->createCharacteristic(
        TacomaBle::CHAR_AUTH_NONCE_UUID,
        NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::NOTIFY
    );
    rotateAuthNonce();

    g_charCmd = svc->createCharacteristic(
        TacomaBle::CHAR_TX_CMD_UUID,
        NIMBLE_PROPERTY::WRITE | NIMBLE_PROPERTY::WRITE_NR
    );
    g_charCmd->setCallbacks(new CommandCallbacks());

    g_charTelemetry = svc->createCharacteristic(
        TacomaBle::CHAR_RX_TELEMETRY_UUID,
        NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::NOTIFY
    );
    auto initTel = buildTelemetry();
    g_charTelemetry->setValue(reinterpret_cast<uint8_t*>(&initTel), sizeof(initTel));

    g_charEventLog = svc->createCharacteristic(
        TacomaBle::CHAR_EVENT_LOG_UUID,
        NIMBLE_PROPERTY::READ | NIMBLE_PROPERTY::NOTIFY
    );
    recordEvent(TacomaBle::EVT_BOOT, "BOOT_OK");

    g_server->start();

    NimBLEAdvertisementData advData;
    advData.setFlags(BLE_HS_ADV_F_DISC_GEN | BLE_HS_ADV_F_BREDR_UNSUP);
    advData.setName(TacomaBle::DEVICE_NAME);
    advData.setAppearance(0x0080);

    NimBLEAdvertisementData scanData;
    scanData.addServiceUUID(TacomaBle::SERVICE_UUID);

    NimBLEAdvertising* adv = NimBLEDevice::getAdvertising();
    adv->setAdvertisementData(advData);
    adv->setScanResponseData(scanData);
    adv->setMinInterval(160);
    adv->setMaxInterval(240);
    bool started = adv->start();

    Serial.printf("[BLE] Servidor GATT activo | Nombre: %s | MAC: %s | Adv=%s (adv=%uB, scan=%uB)\n",
                  TacomaBle::DEVICE_NAME,
                  NimBLEDevice::getAddress().toString().c_str(),
                  started ? "OK" : "ERROR",
                  static_cast<unsigned>(advData.getPayload().size()),
                  static_cast<unsigned>(scanData.getPayload().size()));
}

static void processSerialLine(String line) {
    line.trim();
    if (line.length() == 0) return;

    if (line == "s" || line == "status") {
        printStatusReport();
        g_security.printKeyFingerprint();
        g_espNow.printConfig();
    } else if (line == "1") {
        triggerRelayPulse(0, g_lockPulseMs);
    } else if (line == "2") {
        triggerRelayPulse(1, g_lockPulseMs);
    } else if (line == "3") {
        triggerRelayPulse(2, static_cast<uint32_t>(g_lightsSec) * 1000UL);
    } else if (line == "4") {
        triggerRelayPulse(3, g_lockPulseMs);
    } else if (line == "n") {
        rotateAuthNonce();
        Serial.println("[AUTH] Nonce rotado.");
    } else if (line == "log" || line == "e") {
        g_eventLog.dumpToSerial();
    } else if (line == "log clear") {
        g_eventLog.clear();
    } else if (line == "key") {
        g_security.printKeyHex();
    } else if (line == "newkey") {
        g_security.regenerateKey();
        g_security.printKeyFingerprint();
    } else if (line == "selftest") {
        Serial.printf("[SEC] Self-Test HMAC-256: %s\n", g_security.runSelfTest() ? "PASS" : "FAIL");
    } else if (line == "strict on") {
        g_security.setStrictMode(true);
    } else if (line == "strict off") {
        g_security.setStrictMode(false);
    } else if (line.startsWith("m ")) {
        String mac = line.substring(2);
        mac.trim();
        if (!g_espNow.setPeerMacFromString(mac.c_str())) {
            Serial.println("[ESPNOW] Formato invalido. Usa: m AA:BB:CC:DD:EE:FF");
        }
    } else if (line == "m clear") {
        g_espNow.clearPeer();
    } else if (line.startsWith("c ")) {
        g_espNow.setChannel(static_cast<uint8_t>(line.substring(2).toInt()));
    } else if (line == "t") {
        sendEspNowIfIdle(TacomaEspNow::MSG_TEST_PING, g_lastEvent);
    } else if (line == "arrive") {
        recordEvent(TacomaBle::EVT_ARRIVING_HOME, "ARRIVING_HOME_MANUAL");
        sendEspNowIfIdle(TacomaEspNow::MSG_ARRIVING_HOME, TacomaBle::EVT_ARRIVING_HOME);
    } else if (line == "arrive auto on") {
        g_autoArrive = true;
        g_prefs.putBool("auto_arrive", true);
        Serial.println("[CFG] Aviso 'Llegando a casa' automatico: ON");
    } else if (line == "arrive auto off") {
        g_autoArrive = false;
        g_prefs.putBool("auto_arrive", false);
        Serial.println("[CFG] Aviso 'Llegando a casa' automatico: OFF (solo manual)");
    } else if (line == "ota") {
        char fp[9];
        g_security.getFingerprintHex(fp);
        g_ota.start(3, fp);
    } else if (line == "ota off") {
        g_ota.stop();
    } else {
        Serial.println("Comandos Serial:");
        Serial.println("  s / status          -> Estado general, HMAC y ESP-NOW");
        Serial.println("  1..4                -> Pulso de prueba K1..K4");
        Serial.println("  log / log clear     -> Ver o borrar historial LittleFS");
        Serial.println("  key / newkey        -> Ver o regenerar llave HMAC-256");
        Serial.println("  selftest            -> Ejecutar prueba RFC4231 + Anti-Replay");
        Serial.println("  strict on|off       -> Exigir firma HMAC en comandos BLE");
        Serial.println("  m AA:BB:CC:DD:EE:FF -> Guardar MAC de NovaDomos (ESP-NOW)");
        Serial.println("  c <1..13>           -> Guardar canal Wi-Fi de NovaDomos");
        Serial.println("  t                   -> Enviar paquete de prueba ESP-NOW");
        Serial.println("  ota / ota off       -> Abrir/cerrar portal OTA (3 min)");
    }
}

static void handleSerialCommands() {
    while (Serial.available() > 0) {
        char c = static_cast<char>(Serial.read());
        if (c == '\r') continue;
        if (c == '\n') {
            processSerialLine(g_serialBuf);
            g_serialBuf = "";
        } else if (g_serialBuf.length() < 64) {
            g_serialBuf += c;
        }
    }
}

// ============================================================================
// Arduino setup() y loop()
// ============================================================================
void setup() {
    initHardwarePins();

    Serial.begin(115200);
    delay(400);

    Serial.println();
    Serial.println("====================================================");
    Serial.printf(" TacomaAlarm ESP32 Firmware v%s\n", TACOMA_FW_VERSION);
    Serial.printf(" Chip: %s Rev %d | CPU: %lu MHz | Flash: %lu MB\n",
                  ESP.getChipModel(),
                  ESP.getChipRevision(),
                  static_cast<unsigned long>(ESP.getCpuFreqMHz()),
                  static_cast<unsigned long>(ESP.getFlashChipSize() / (1024UL * 1024UL)));
    Serial.println("====================================================");

    initStorageAndSubsystems();
    initBleGatt();
    printStatusReport();
    Serial.println("Tip: escribe 'h' + Enter por Serial para ver todos los comandos.");
}

void loop() {
    esp_task_wdt_reset();
    uint32_t now = millis();

    updateRelayPulses();
    updateDebouncedInputs();
    updateBatteryGuard();
    g_ota.update();

    if (g_sensors.update()) {
        recordEvent(TacomaBle::EVT_SHOCK_DETECT, "MPU6050_SHOCK");
        sendEspNowIfIdle(TacomaEspNow::MSG_ALERT_SIREN, TacomaBle::EVT_SHOCK_DETECT);
    }

    // Auto-aviso "Llegando a casa" (solo si usuario lo activo y hay Ignicion ON)
    if (g_autoArrive && !g_ota.isActive() && g_espNow.isConfigured() &&
        (g_stableInputMask & TacomaBle::BIT_IN_IGN)) {
        bool inCooldown = (g_arriveCooldownUntilMs != 0) &&
                          (static_cast<int32_t>(now - g_arriveCooldownUntilMs) < 0);
        if (!inCooldown && (now - g_lastArrivePingMs >= 5000UL)) {
            g_lastArrivePingMs = now;
            if (g_espNow.sendBurst(TacomaEspNow::MSG_ARRIVING_HOME, readBatteryMv(),
                                   g_stableInputMask, getRelayMask(), TacomaBle::EVT_ARRIVING_HOME)) {
                recordEvent(TacomaBle::EVT_ARRIVING_HOME, "ARRIVING_HOME_AUTO");
                g_arriveCooldownUntilMs = now + 600000UL; // 10 min cooldown tras llegar
            }
        }
    }

    // Heartbeat de presencia hacia NovaDomos (1 al arrancar + cada 15 min, <0.02 mA promedio)
    if (!g_ota.isActive() && g_espNow.isConfigured()) {
        if ((!g_initialHeartbeatSent && now >= 4000UL) ||
            (g_initialHeartbeatSent && (now - g_lastNovaHeartbeatMs >= NOVA_HEARTBEAT_INTERVAL_MS))) {
            g_initialHeartbeatSent = true;
            g_lastNovaHeartbeatMs  = now;
            sendEspNowIfIdle(TacomaEspNow::MSG_HEARTBEAT, g_lastEvent);
        }
    }

    handleSerialCommands();

    // Parpadeo LED azul (GPIO2): 100 ms en OTA, 200 ms conectado BLE, 800 ms anunciando
    uint32_t blinkInterval = g_ota.isActive() ? 100 : (g_bleConnected ? 200 : 800);
    if (now - g_lastBlinkMs >= blinkInterval) {
        g_lastBlinkMs = now;
        g_ledState = !g_ledState;
        digitalWrite(TacomaPins::LED_BOARD, g_ledState ? HIGH : LOW);
        digitalWrite(TacomaPins::LED_PCB,   g_ledState ? HIGH : LOW);
    }

    // Telemetria BLE cada 1 s
    if (now - g_lastTelemetryMs >= 1000) {
        g_lastTelemetryMs = now;
        auto pkt = buildTelemetry();
        if (g_charTelemetry != nullptr) {
            g_charTelemetry->setValue(reinterpret_cast<uint8_t*>(&pkt), sizeof(pkt));
            if (g_bleConnected) {
                g_charTelemetry->notify();
            }
        }
    }

    // Reporte por Serial cada 5 s
    if (now - g_lastLogMs >= 5000) {
        g_lastLogMs = now;
        printStatusReport();
    }

    delay(10);
}
