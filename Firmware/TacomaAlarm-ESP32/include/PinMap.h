#pragma once
#include <Arduino.h>

// ============================================================================
// Mapa de pines oficial - PCB TacomaAlarm Core v1.3
// Placa: NodeMCU ESP-32S V1.1 (38 pines, ancho 22.86 mm)
// Referencia: Hardware/TacomaAlarm-PCB-v1/DISENO_ELECTRICO_V1.md
// ============================================================================

namespace TacomaPins {

// --- Lectura analogica de bateria (ADC1 - compatible con BLE activo) ---
// Divisor: R1 = 100 kOhm, R2 = 22 kOhm -> Vbat = Vadc * (122 / 22)
constexpr uint8_t ADC_VBAT = 36; // SVP (GPIO36)
constexpr float VBAT_DIVIDER_RATIO = (100.0f + 22.0f) / 22.0f;

// --- 6 Entradas 12V optoaisladas (EL357N, pull-up externo 10k -> activo LOW) ---
constexpr uint8_t IN_IGN   = 39; // SVN (solo entrada) - Amarillo (+12V Ignicion)
constexpr uint8_t IN_DOOR  = 34; // (solo entrada)     - Verde/Negro (Puertas + J_DOOR)
constexpr uint8_t IN_HOOD  = 35; // (solo entrada)     - Azul/Negro (Cofre/Baul)
constexpr uint8_t IN_ARM   = 32; // Naranja (-250 mA Corte armado)
constexpr uint8_t IN_SIREN = 33; // Marron (+12V Sirena)
constexpr uint8_t IN_AUX   = 25; // Entrada auxiliar libre (J_IN.6)

// --- 4 Salidas de potencia via ULN2003ADR + Reles SRD-05VDC-SL-C (activo HIGH) ---
constexpr uint8_t OUT_LOCK   = 26; // K1 -> J_RLY_A.1..3 (Verde - Cerrar seguros)
constexpr uint8_t OUT_UNLOCK = 27; // K2 -> J_RLY_A.4..6 (Azul  - Abrir seguros)
constexpr uint8_t OUT_LIGHTS = 18; // K3 -> J_RLY_B.1..3 (Blanco - Luces bienvenida)
constexpr uint8_t OUT_AUX    = 19; // K4 -> J_RLY_B.4..6 (Auxiliar / Canal 2)

// --- Puertos de expansion reservados (Nivel 2 y Nivel 3) ---
constexpr uint8_t I2C_SDA   = 21; // J_I2C (MPU6050 / BME280)
constexpr uint8_t I2C_SCL   = 22;
constexpr uint8_t OBD_RX    = 16; // J_OBD UART2 (K-Line L9637D Tacoma '97)
constexpr uint8_t OBD_TX    = 17;
constexpr uint8_t LTE_TX    = 4;  // J_4G  UART1 (Modem 4G + GPS)
constexpr uint8_t LTE_RX    = 13;
constexpr uint8_t AUX_1W    = 23; // J_AUX (DS18B20 / boton oculto)
constexpr uint8_t AUX_SPARE = 14; // J_AUX (Reserva)

// --- Indicadores LED ---
constexpr uint8_t LED_PCB   = 5;  // LED1 en PCB TacomaAlarm Core
constexpr uint8_t LED_BOARD = 2;  // LED azul integrado en NodeMCU ESP-32S V1.1

} // namespace TacomaPins
