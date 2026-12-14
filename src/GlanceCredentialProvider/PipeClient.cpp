#include "PipeClient.h"

#include <vector>

namespace glance
{
    namespace
    {
        const wchar_t kPipeName[] = L"\\\\.\\pipe\\GlanceAuth";

        // Refuse to talk to a pipe squatter: the server must be a LocalSystem process.
        bool ServerIsLocalSystem(HANDLE pipe)
        {
            ULONG pid = 0;
            if (!GetNamedPipeServerProcessId(pipe, &pid)) return false;
            HANDLE proc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
            if (!proc) return false;
            bool ok = false;
            HANDLE token = nullptr;
            if (OpenProcessToken(proc, TOKEN_QUERY, &token))
            {
                BYTE buf[SECURITY_MAX_SID_SIZE + sizeof(TOKEN_USER)];
                DWORD len = 0;
                if (GetTokenInformation(token, TokenUser, buf, sizeof(buf), &len))
                    ok = IsWellKnownSid(reinterpret_cast<TOKEN_USER*>(buf)->User.Sid, WinLocalSystemSid) != FALSE;
                CloseHandle(token);
            }
            CloseHandle(proc);
            return ok;
        }
    }

    std::wstring Utf8ToWide(const std::string& s)
    {
        if (s.empty()) return std::wstring();
        int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), nullptr, 0);
        if (n <= 0) return std::wstring();
        std::wstring w(static_cast<size_t>(n), L'\0');
        MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), &w[0], n);
        return w;
    }

    PipeClient::~PipeClient()
    {
        if (_pipe != INVALID_HANDLE_VALUE) CloseHandle(_pipe);
    }

    ConnectResult PipeClient::Connect(DWORD timeoutMs)
    {
        ULONGLONG deadline = GetTickCount64() + timeoutMs;
        for (;;)
        {
            _pipe = CreateFileW(kPipeName, GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING,
                FILE_FLAG_OVERLAPPED | SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, nullptr);
            if (_pipe != INVALID_HANDLE_VALUE) break;

            DWORD err = GetLastError();
            ULONGLONG now = GetTickCount64();
            if (now >= deadline) return err == ERROR_FILE_NOT_FOUND ? ConnectResult::NotRunning : ConnectResult::Failed;
            DWORD remaining = static_cast<DWORD>(deadline - now);
            if (err == ERROR_PIPE_BUSY)
            {
                WaitNamedPipeW(kPipeName, remaining);
            }
            else if (err == ERROR_FILE_NOT_FOUND)
            {
                // Service may be starting (first logon after boot): poll briefly.
                DWORD pause = remaining < 100 ? remaining : 100;
                if (_cancel && WaitForSingleObject(_cancel, pause) == WAIT_OBJECT_0) return ConnectResult::Failed;
                if (!_cancel) Sleep(pause);
            }
            else
            {
                return ConnectResult::Failed;
            }
        }

        DWORD mode = PIPE_READMODE_BYTE;
        SetNamedPipeHandleState(_pipe, &mode, nullptr, nullptr);
        if (!ServerIsLocalSystem(_pipe))
        {
            CloseHandle(_pipe);
            _pipe = INVALID_HANDLE_VALUE;
            return ConnectResult::NotTrusted;
        }
        return ConnectResult::Ok;
    }

    bool PipeClient::Io(bool write, void* buffer, DWORD bytes, DWORD timeoutMs)
    {
        BYTE* p = static_cast<BYTE*>(buffer);
        ULONGLONG deadline = GetTickCount64() + timeoutMs;
        while (bytes > 0)
        {
            OVERLAPPED ov = {};
            ov.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
            if (!ov.hEvent) return false;
            BOOL started = write ? WriteFile(_pipe, p, bytes, nullptr, &ov) : ReadFile(_pipe, p, bytes, nullptr, &ov);
            if (!started && GetLastError() != ERROR_IO_PENDING)
            {
                CloseHandle(ov.hEvent);
                return false;
            }
            ULONGLONG now = GetTickCount64();
            DWORD wait = now >= deadline ? 0 : static_cast<DWORD>(deadline - now);
            HANDLE handles[2] = { ov.hEvent, _cancel };
            DWORD w = WaitForMultipleObjects(_cancel ? 2 : 1, handles, FALSE, wait);
            DWORD done = 0;
            if (w != WAIT_OBJECT_0)
            {
                CancelIoEx(_pipe, &ov);
                GetOverlappedResult(_pipe, &ov, &done, TRUE);
                CloseHandle(ov.hEvent);
                return false;
            }
            BOOL ok = GetOverlappedResult(_pipe, &ov, &done, FALSE);
            CloseHandle(ov.hEvent);
            if (!ok || done == 0) return false;
            p += done;
            bytes -= done;
        }
        return true;
    }

    bool PipeClient::Send(const std::string& json, DWORD timeoutMs)
    {
        std::string frame = EncodeFrame(json);
        return Io(true, &frame[0], static_cast<DWORD>(frame.size()), timeoutMs);
    }

    bool PipeClient::Receive(JsonObject& out, DWORD timeoutMs)
    {
        char header[4];
        uint32_t len = 0;
        if (!Io(false, header, 4, timeoutMs) || !DecodeFrameLength(header, &len) || len == 0) return false;
        std::string payload(len, '\0');
        bool ok = Io(false, &payload[0], len, timeoutMs) && ParseFlatJson(payload, out);
        SecureZeroMemory(&payload[0], payload.size()); // may contain the password
        return ok;
    }

    ServiceStatus QueryServiceStatus(DWORD timeoutMs)
    {
        ServiceStatus s;
        PipeClient client;
        if (client.Connect(timeoutMs) != ConnectResult::Ok) return s;
        JsonObject o;
        if (!client.Send("{\"type\":\"GetStatus\"}", timeoutMs) || !client.Receive(o, timeoutMs)) return s;
        if (o.GetString("kind") != "info") return s;
        s.reachable = true;
        s.ready = o.GetBool("ready");
        s.autoAttempt = o.GetBool("autoAttempt");
        s.user = Utf8ToWide(o.GetString("user"));
        return s;
    }
}
