#include "Sensors.h"
#include "PinMap.h"
#include <Wire.h>
#include <Adafruit_BME280.h>
#include <Adafruit_MPU6050.h>
#include <math.h>

namespace TacomaSensors {

static Adafruit_BME280  g_bme;
static Adafruit_MPU6050 g_mpu;

static bool probeI2c(uint8_t addr) {
    Wire.beginTransmission(addr);
    return (Wire.endTransmission() == 0);
}

void Manager::begin() {
    Wire.begin(TacomaPins::I2C_SDA, TacomaPins::I2C_SCL);
    Wire.setTimeOut(50);

    // 1. Auto-detectar BME280 (0x76 o 0x77)
    if (probeI2c(0x76) && g_bme.begin(0x76, &Wire)) {
        m_bmeOk = true;
    } else if (probeI2c(0x77) && g_bme.begin(0x77, &Wire)) {
        m_bmeOk = true;
    }

    // 2. Auto-detectar MPU6050 (0x68 o 0x69)
    if (probeI2c(0x68) && g_mpu.begin(0x68, &Wire)) {
        m_mpuOk = true;
    } else if (probeI2c(0x69) && g_mpu.begin(0x69, &Wire)) {
        m_mpuOk = true;
    }

    if (m_mpuOk) {
        g_mpu.setAccelerometerRange(MPU6050_RANGE_8_G);
        g_mpu.setGyroRange(MPU6050_RANGE_500_DEG);
        g_mpu.setFilterBandwidth(MPU6050_BAND_21_HZ);
    }

    Serial.printf("[SENS] I2C (GPIO%u/%u): BME280=%s | MPU6050=%s (Plug & Play listo)\n",
                  TacomaPins::I2C_SDA,
                  TacomaPins::I2C_SCL,
                  m_bmeOk ? "OK" : "NO",
                  m_mpuOk ? "OK" : "NO");
}

bool Manager::update() {
    uint32_t now = millis();
    bool shockDetected = false;

    if (m_bmeOk && (now - m_lastBmeMs >= 2000)) {
        m_lastBmeMs = now;
        float t = g_bme.readTemperature();
        if (!isnan(t) && t > -40.0f && t < 125.0f) {
            m_tempC_x10 = static_cast<int16_t>(lroundf(t * 10.0f));
        }
    }

    if (m_mpuOk && (now - m_lastMpuMs >= 100)) {
        m_lastMpuMs = now;
        sensors_event_t a, g, temp;
        if (g_mpu.getEvent(&a, &g, &temp)) {
            float mag = sqrtf(
                a.acceleration.x * a.acceleration.x +
                a.acceleration.y * a.acceleration.y +
                a.acceleration.z * a.acceleration.z
            );
            if (!m_accelSeeded) {
                m_prevAccelMag = mag;
                m_accelSeeded  = true;
            } else {
                float delta = fabsf(mag - m_prevAccelMag);
                m_prevAccelMag = (m_prevAccelMag * 0.8f) + (mag * 0.2f);
                // Umbral inicial ~1.6g de cambio brusco, con cooldown de 5 s
                if (delta > 15.5f && (now - m_lastShockMs >= 5000)) {
                    m_lastShockMs = now;
                    shockDetected = true;
                    Serial.printf("[SENS] Impacto detectado MPU6050 (delta=%.1f m/s2)\n", delta);
                }
            }
        }
    }

    return shockDetected;
}

} // namespace TacomaSensors
