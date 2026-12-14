// Client for the SYSTEM-only \\.\pipe\GlanceAuth pipe hosted by GlanceService.
#pragma once

#include <windows.h>
#include <string>
#include "json_lite.h"

namespace glance
{
    enum class ConnectResult { Ok, NotRunning, NotTrusted, Failed };

    class PipeClient
    {
    public:
        explicit PipeClient(HANDLE cancelEvent = nullptr) : _cancel(cancelEvent) {}
        ~PipeClient();
        PipeClient(const PipeClient&) = delete;
        PipeClient& operator=(const PipeClient&) = delete;

        // Connects within timeoutMs and checks that the server process runs as LocalSystem.
        ConnectResult Connect(DWORD timeoutMs);
        bool Send(const std::string& json, DWORD timeoutMs);
        // Reads one framed JSON object. False on timeout, cancel, disconnect or bad data.
        bool Receive(JsonObject& out, DWORD timeoutMs);

    private:
        bool Io(bool write, void* buffer, DWORD bytes, DWORD timeoutMs);
        HANDLE _pipe = INVALID_HANDLE_VALUE;
        HANDLE _cancel;
    };

    struct ServiceStatus
    {
        bool reachable = false;
        bool ready = false;
        bool autoAttempt = false;
        std::wstring user;
    };

    // Quick status check used while LogonUI enumerates tiles (small time budget).
    ServiceStatus QueryServiceStatus(DWORD timeoutMs);

    std::wstring Utf8ToWide(const std::string& s);
}
