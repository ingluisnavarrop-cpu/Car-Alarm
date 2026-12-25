#pragma once
#include <Arduino.h>

// ============================================================================
// Bitacora persistente de eventos en LittleFS (/events.log)
// Mantiene los ultimos MAX_ENTRIES eventos sin llenar la flash.
// ============================================================================

namespace TacomaLog {

constexpr size_t MAX_ENTRIES = 50;

class EventLogger {
public:
    bool begin(bool fsReady, uint32_t bootCount);
    void append(uint8_t evtCode, const char* text, char* outLine = nullptr, size_t outLen = 0);
    void dumpToSerial() const;
    void clear();
    void forEachRecent(size_t maxLines, void (*cb)(const char* line)) const;

private:
    bool     m_ready     = false;
    uint32_t m_bootCount = 0;
    size_t   m_lineCount = 0;
    void trimIfNeeded();
};

} // namespace TacomaLog
