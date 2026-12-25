#pragma once
#include <Arduino.h>

// ============================================================================
// Modo Mantenimiento OTA Inalambrico bajo demanda (SoftAP temporal)
// - Apagado por defecto (0 mA extra)
// - Al activarse levanta AP "TacomaAlarm-OTA" + portal HTTP http://192.168.4.1/
// - Se apaga automaticamente al vencer la ventana (default 3 min)
// ============================================================================

namespace TacomaOta {

class Manager {
public:
    bool start(uint8_t windowMinutes, const char* keyFingerprint8);
    void stop();
    void update();

    bool isActive() const { return m_active; }
    uint32_t remainingSeconds() const;

private:
    bool     m_active = false;
    uint32_t m_endMs  = 0;
};

} // namespace TacomaOta
