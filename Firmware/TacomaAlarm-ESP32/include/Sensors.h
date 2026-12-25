#pragma once
#include <Arduino.h>

// ============================================================================
// Sensores I2C Plug & Play (Nivel 2 - Puerto J_I2C: GPIO21 SDA / GPIO22 SCL)
// - Auto-detecta BME280 (0x76/0x77) para temperatura de cabina
// - Auto-detecta MPU6050 (0x68/0x69) para deteccion de impacto / golpe
// Si no hay sensores conectados, opera sin errores ni bloqueos.
// ============================================================================

namespace TacomaSensors {

class Manager {
public:
    void begin();
    // Retorna true si se detecto un impacto nuevo en MPU6050
    bool update();

    bool hasBme280() const { return m_bmeOk; }
    bool hasMpu6050() const { return m_mpuOk; }

    // Decimas de grado C (ej. 245 = 24.5 C) o -32768 si no hay BME280
    int16_t getTempC_x10() const { return m_tempC_x10; }

private:
    bool     m_bmeOk        = false;
    bool     m_mpuOk        = false;
    int16_t  m_tempC_x10    = -32768;
    uint32_t m_lastBmeMs    = 0;
    uint32_t m_lastMpuMs    = 0;
    uint32_t m_lastShockMs  = 0;
    float    m_prevAccelMag = 9.81f;
    bool     m_accelSeeded  = false;
};

} // namespace TacomaSensors
