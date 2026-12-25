#include "OtaManager.h"
#include <WiFi.h>
#include <WebServer.h>
#include <Update.h>
#include <esp_task_wdt.h>

namespace TacomaOta {

static WebServer g_server(80);
static bool      g_serverInit = false;

static const char* OTA_HTML =
    "<!DOCTYPE html><html><head><meta charset='utf-8'>"
    "<meta name='viewport' content='width=device-width,initial-scale=1'>"
    "<title>TacomaAlarm OTA</title>"
    "<style>body{background:#050b18;color:#e2e8f0;font-family:sans-serif;text-align:center;padding:24px}"
    ".card{max-width:420px;margin:auto;background:#0f172a;padding:24px;border-radius:14px;border:1px solid #1e293b}"
    "button{background:#38bdf8;color:#050b18;border:0;padding:12px 24px;border-radius:8px;font-weight:700;cursor:pointer}</style>"
    "</head><body><div class='card'><h2>TacomaAlarm ESP32 OTA</h2>"
    "<p>Selecciona <code>firmware.bin</code> para actualizar sin cable USB (con rollback automatico).</p>"
    "<form method='POST' action='/update' enctype='multipart/form-data'>"
    "<input type='file' name='update' accept='.bin' required><br><br>"
    "<button type='submit'>Subir Firmware</button></form></div></body></html>";

static void setupRoutes() {
    if (g_serverInit) return;
    g_serverInit = true;

    g_server.on("/", HTTP_GET, []() {
        g_server.send(200, "text/html", OTA_HTML);
    });

    g_server.on(
        "/update", HTTP_POST,
        []() {
            bool ok = !Update.hasError();
            g_server.send(200, "text/plain", ok ? "OTA OK! Reiniciando..." : "OTA ERROR!");
            delay(600);
            if (ok) ESP.restart();
        },
        []() {
            HTTPUpload& upload = g_server.upload();
            esp_task_wdt_reset();
            if (upload.status == UPLOAD_FILE_START) {
                Serial.printf("[OTA] Recibiendo: %s\n", upload.filename.c_str());
                if (!Update.begin(UPDATE_SIZE_UNKNOWN)) {
                    Update.printError(Serial);
                }
            } else if (upload.status == UPLOAD_FILE_WRITE) {
                if (Update.write(upload.buf, upload.currentSize) != upload.currentSize) {
                    Update.printError(Serial);
                }
            } else if (upload.status == UPLOAD_FILE_END) {
                if (Update.end(true)) {
                    Serial.printf("[OTA] Exito: %u bytes. Reiniciando...\n", upload.totalSize);
                } else {
                    Update.printError(Serial);
                }
            }
        }
    );
}

bool Manager::start(uint8_t windowMinutes, const char* keyFingerprint8) {
    if (windowMinutes < 1 || windowMinutes > 10) windowMinutes = 3;

    char pass[20];
    char fp4[5] = "0000";
    if (keyFingerprint8 != nullptr && strlen(keyFingerprint8) >= 4) {
        memcpy(fp4, keyFingerprint8, 4);
        fp4[4] = '\0';
    }
    snprintf(pass, sizeof(pass), "Tacoma97-%s", fp4);

    WiFi.mode(WIFI_AP);
    bool apOk = WiFi.softAP("TacomaAlarm-OTA", pass);
    if (!apOk) {
        Serial.println("[OTA] Error al iniciar SoftAP.");
        WiFi.mode(WIFI_OFF);
        return false;
    }

    setupRoutes();
    g_server.begin();

    m_active = true;
    m_endMs  = millis() + (static_cast<uint32_t>(windowMinutes) * 60000UL);

    Serial.printf("[OTA] Modo mantenimiento ACTIVO por %u min\n", windowMinutes);
    Serial.printf("[OTA] SSID: TacomaAlarm-OTA | Pass: %s | URL: http://%s/\n",
                  pass, WiFi.softAPIP().toString().c_str());
    return true;
}

void Manager::stop() {
    if (!m_active) return;
    g_server.stop();
    WiFi.softAPdisconnect(true);
    WiFi.mode(WIFI_OFF);
    m_active = false;
    Serial.println("[OTA] Modo mantenimiento detenido -> Wi-Fi OFF.");
}

void Manager::update() {
    if (!m_active) return;
    g_server.handleClient();
    if (static_cast<int32_t>(millis() - m_endMs) >= 0) {
        Serial.println("[OTA] Ventana expirada automaticamente.");
        stop();
    }
}

uint32_t Manager::remainingSeconds() const {
    if (!m_active) return 0;
    int32_t rem = static_cast<int32_t>(m_endMs - millis());
    return (rem > 0) ? static_cast<uint32_t>(rem / 1000) : 0;
}

} // namespace TacomaOta
