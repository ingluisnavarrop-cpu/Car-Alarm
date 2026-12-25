#include "EventLog.h"
#include <LittleFS.h>
#include <vector>

namespace TacomaLog {

static constexpr const char* LOG_PATH = "/events.log";

bool EventLogger::begin(bool fsReady, uint32_t bootCount) {
    m_ready     = fsReady;
    m_bootCount = bootCount;
    m_lineCount = 0;

    if (!m_ready) return false;

    if (LittleFS.exists(LOG_PATH)) {
        File f = LittleFS.open(LOG_PATH, "r");
        if (f) {
            while (f.available()) {
                if (f.read() == '\n') m_lineCount++;
            }
            f.close();
        }
    }
    return true;
}

void EventLogger::append(uint8_t evtCode, const char* text, char* outLine, size_t outLen) {
    char line[96];
    snprintf(line, sizeof(line), "B%lu T%lus E%02X %s",
             static_cast<unsigned long>(m_bootCount),
             static_cast<unsigned long>(millis() / 1000UL),
             evtCode,
             text ? text : "");

    if (outLine != nullptr && outLen > 0) {
        strncpy(outLine, line, outLen - 1);
        outLine[outLen - 1] = '\0';
    }

    if (!m_ready) return;

    File f = LittleFS.open(LOG_PATH, "a");
    if (f) {
        f.println(line);
        f.close();
        m_lineCount++;
        trimIfNeeded();
    }
}

void EventLogger::trimIfNeeded() {
    if (m_lineCount <= MAX_ENTRIES + 10) return;

    File f = LittleFS.open(LOG_PATH, "r");
    if (!f) return;

    std::vector<String> lines;
    lines.reserve(m_lineCount);
    while (f.available()) {
        String s = f.readStringUntil('\n');
        s.trim();
        if (s.length() > 0) lines.push_back(s);
    }
    f.close();

    size_t start = (lines.size() > MAX_ENTRIES) ? (lines.size() - MAX_ENTRIES) : 0;
    File w = LittleFS.open(LOG_PATH, "w");
    if (w) {
        for (size_t i = start; i < lines.size(); ++i) {
            w.println(lines[i]);
        }
        w.close();
        m_lineCount = lines.size() - start;
    }
}

void EventLogger::dumpToSerial() const {
    if (!m_ready || !LittleFS.exists(LOG_PATH)) {
        Serial.println("[LOG] Sin eventos guardados en LittleFS.");
        return;
    }
    File f = LittleFS.open(LOG_PATH, "r");
    if (!f) return;
    Serial.println("--- EVENT LOG (LittleFS) ---");
    while (f.available()) {
        Serial.write(f.read());
    }
    Serial.println("----------------------------");
    f.close();
}

void EventLogger::clear() {
    if (!m_ready) return;
    LittleFS.remove(LOG_PATH);
    m_lineCount = 0;
    Serial.println("[LOG] Historial LittleFS borrado.");
}

void EventLogger::forEachRecent(size_t maxLines, void (*cb)(const char* line)) const {
    if (!m_ready || cb == nullptr || !LittleFS.exists(LOG_PATH)) return;
    File f = LittleFS.open(LOG_PATH, "r");
    if (!f) return;

    std::vector<String> lines;
    while (f.available()) {
        String s = f.readStringUntil('\n');
        s.trim();
        if (s.length() > 0) lines.push_back(s);
    }
    f.close();

    size_t start = (lines.size() > maxLines) ? (lines.size() - maxLines) : 0;
    for (size_t i = start; i < lines.size(); ++i) {
        cb(lines[i].c_str());
    }
}

} // namespace TacomaLog
