#include "GlanceCredential.h"

#include <process.h>
#include <propkey.h>
#include "Dll.h"
#include "GlanceProvider.h"
#include "PipeClient.h"
#include "guid.h"
#include "resource.h"

namespace
{
    constexpr UINT WM_GLANCE_STATUS = WM_APP + 1; // lParam: std::wstring*
    constexpr UINT WM_GLANCE_RESULT = WM_APP + 2; // lParam: ResultMessage*
    constexpr int kMaxAutoAttempts = 3;
    constexpr ULONGLONG kAutoWindowMs = 60000;
    constexpr UINT_PTR kRetryTimer = 1;
    constexpr UINT_PTR kWipeTimer = 2;
    constexpr UINT kRetryDelayMs = 600;
    constexpr UINT kWipeDelayMs = 15000;
    constexpr wchar_t kWindowClass[] = L"GlanceCredentialProviderMessages";
    constexpr NTSTATUS kStatusLogonFailure = static_cast<NTSTATUS>(0xC000006DL);

    struct ResultMessage
    {
        bool success = false;
        std::wstring reason;
        std::wstring password;
        ~ResultMessage() { if (!password.empty()) SecureZeroMemory(&password[0], password.size() * sizeof(wchar_t)); }
    };

    template <typename T>
    void PostOrDelete(HWND hwnd, UINT msg, T* payload)
    {
        if (!hwnd || !PostMessageW(hwnd, msg, 0, reinterpret_cast<LPARAM>(payload))) delete payload;
    }

    // Runs one attempt. Never touches the credential directly: it only posts messages to the credential's
    // window, so a cancelled or orphaned attempt is harmless. All locals are destroyed when this returns.
    void RunAttempt(const std::shared_ptr<glance::Attempt>& attempt)
    {
        auto result = std::make_unique<ResultMessage>();
        glance::PipeClient client(attempt->cancelEvent);
        // Generous connect timeout: at first sign-in after boot the service may still be starting.
        glance::ConnectResult c = client.Connect(3000);
        if (c != glance::ConnectResult::Ok)
        {
            result->reason = c == glance::ConnectResult::NotRunning ? L"NotRunning" : L"Error";
        }
        else if (!client.Send(attempt->requireAbsence
                     ? "{\"type\":\"Authenticate\",\"body\":{\"requireAbsence\":true}}"
                     : "{\"type\":\"Authenticate\"}", 2000))
        {
            result->reason = L"Error";
        }
        else
        {
            for (;;)
            {
                glance::JsonObject msg;
                if (!client.Receive(msg, 20000)) { result->reason = L"Error"; break; }
                std::string kind = msg.GetString("kind");
                if (kind == "status")
                {
                    PostOrDelete(attempt->target, WM_GLANCE_STATUS, new std::wstring(glance::Utf8ToWide(msg.GetString("message"))));
                    continue;
                }
                if (kind == "result")
                {
                    result->success = msg.GetBool("success");
                    result->reason = glance::Utf8ToWide(msg.GetString("reason"));
                    if (result->success) result->password = glance::Utf8ToWide(msg.GetString("password"));
                    msg.SecureClear();
                    break;
                }
            }
        }
        if (WaitForSingleObject(attempt->cancelEvent, 0) != WAIT_OBJECT_0)
            PostOrDelete(attempt->target, WM_GLANCE_RESULT, result.release());
    }

    unsigned __stdcall AttemptThread(void* arg)
    {
        {
            std::unique_ptr<std::shared_ptr<glance::Attempt>> holder(static_cast<std::shared_ptr<glance::Attempt>*>(arg));
            RunAttempt(*holder);
        }
        // Drop the module reference taken in StartAttempt without returning into code that may be unloaded.
        FreeLibraryAndExitThread(HINST_THISDLL, 0);
        return 0;
    }
}

GlanceCredential::GlanceCredential()
{
    DllAddRef();
}

GlanceCredential::~GlanceCredential()
{
    CancelAttempt();
    if (_window)
    {
        SetWindowLongPtrW(_window, GWLP_USERDATA, 0);
        // Free (and wipe) anything an attempt thread posted that was never handled.
        MSG msg;
        while (PeekMessageW(&msg, _window, WM_GLANCE_STATUS, WM_GLANCE_RESULT, PM_REMOVE))
        {
            if (msg.message == WM_GLANCE_STATUS) delete reinterpret_cast<std::wstring*>(msg.lParam);
            else delete reinterpret_cast<ResultMessage*>(msg.lParam);
        }
        DestroyWindow(_window);
    }
    WipePassword();
    for (auto& s : _fieldStrings) CoTaskMemFree(s);
    CoTaskMemFree(_userSid);
    CoTaskMemFree(_qualifiedUserName);
    if (_events) _events->Release();
    DllRelease();
}

HRESULT GlanceCredential::Initialize(CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus, ICredentialProviderUser* user,
    GlanceProvider* provider, bool serviceReachable, bool autoAttempt)
{
    _cpus = cpus;
    _provider = provider;
    _serviceReachable = serviceReachable;
    _autoAttempt = autoAttempt || !serviceReachable; // unknown while the service is down: try anyway
    _requireAbsence = cpus == CPUS_UNLOCK_WORKSTATION;
    for (DWORD i = 0; i < GFI_NUM_FIELDS; i++) _fieldStates[i] = s_rgFieldStatePairs[i];

    HRESULT hr = SHStrDupW(L"Glance", &_fieldStrings[GFI_LABEL]);
    if (SUCCEEDED(hr)) hr = SHStrDupW(L"Glance", &_fieldStrings[GFI_LARGE_TEXT]);
    if (SUCCEEDED(hr)) hr = SHStrDupW(serviceReachable ? glance_text::kReady : glance_text::kNotRunning, &_fieldStrings[GFI_STATUS]);
    if (SUCCEEDED(hr)) hr = SHStrDupW(L"Try Again", &_fieldStrings[GFI_TRY_AGAIN]);
    if (SUCCEEDED(hr)) hr = SHStrDupW(L"", &_fieldStrings[GFI_TILEIMAGE]);
    if (SUCCEEDED(hr)) hr = user->GetSid(&_userSid);
    if (SUCCEEDED(hr)) hr = user->GetStringValue(PKEY_Identity_QualifiedUserName, &_qualifiedUserName);
    return hr;
}

// ---------- events / message window ----------

HRESULT GlanceCredential::Advise(_In_ ICredentialProviderCredentialEvents* pcpce)
{
    if (_events) _events->Release();
    _events = pcpce;
    _events->AddRef();

    if (!_window)
    {
        WNDCLASSEXW wc = { sizeof(wc) };
        wc.lpfnWndProc = WndProc;
        wc.hInstance = HINST_THISDLL;
        wc.lpszClassName = kWindowClass;
        RegisterClassExW(&wc); // fails harmlessly if already registered
        _window = CreateWindowExW(0, kWindowClass, L"", 0, 0, 0, 0, 0, HWND_MESSAGE, nullptr, HINST_THISDLL, nullptr);
        if (_window) SetWindowLongPtrW(_window, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(this));
    }
    return S_OK;
}

HRESULT GlanceCredential::UnAdvise()
{
    // The message window lives as long as the credential, so a recognized password survives LogonUI
    // re-advising while it re-enumerates tiles (it is wiped on submit, failure, a timer or destruction).
    if (!_submitPending) CancelAttempt();
    if (_events) _events->Release();
    _events = nullptr;
    return S_OK;
}

LRESULT CALLBACK GlanceCredential::WndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam)
{
    auto* self = reinterpret_cast<GlanceCredential*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    if (msg == WM_GLANCE_STATUS)
    {
        std::unique_ptr<std::wstring> text(reinterpret_cast<std::wstring*>(lParam));
        if (self) self->OnStatusMessage(*text);
        return 0;
    }
    if (msg == WM_GLANCE_RESULT)
    {
        std::unique_ptr<ResultMessage> r(reinterpret_cast<ResultMessage*>(lParam));
        if (self) self->OnResult(r->success, r->reason, r->password);
        return 0;
    }
    if (msg == WM_TIMER && self)
    {
        KillTimer(hwnd, wParam);
        if (wParam == kRetryTimer) self->StartAttempt(false);
        else if (wParam == kWipeTimer) { self->_submitPending = false; self->WipePassword(); }
        return 0;
    }
    return DefWindowProcW(hwnd, msg, wParam, lParam);
}

// ---------- attempts ----------

void GlanceCredential::StartAttempt(bool userInitiated)
{
    if (_attempt || !_window || _submitPending) return;
    if (!userInitiated)
    {
        if (!_selected || !_autoAttempt || _autoAttempts >= kMaxAutoAttempts) return;
        if (GetTickCount64() >= _autoWindowEnd) return;
    }

    auto attempt = std::make_shared<glance::Attempt>();
    attempt->cancelEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    attempt->target = _window;
    attempt->requireAbsence = _requireAbsence && !userInitiated;
    if (!attempt->cancelEvent) return;

    // Keep the DLL loaded for as long as the thread runs (it ends with FreeLibraryAndExitThread).
    HMODULE self = nullptr;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS, reinterpret_cast<LPCWSTR>(&AttemptThread), &self)) return;
    auto* arg = new std::shared_ptr<glance::Attempt>(attempt);
    HANDLE thread = reinterpret_cast<HANDLE>(_beginthreadex(nullptr, 0, AttemptThread, arg, 0, nullptr));
    if (!thread)
    {
        delete arg;
        FreeLibrary(self);
        return;
    }
    CloseHandle(thread); // the thread owns its share of the attempt; we never block LogonUI waiting for it
    _attempt = attempt;
    ShowTryAgain(false);
    SetStatus(glance_text::kStarting);
}

void GlanceCredential::ScheduleAutoRetry()
{
    if (_window && _selected) SetTimer(_window, kRetryTimer, kRetryDelayMs, nullptr);
}

void GlanceCredential::CancelAttempt()
{
    if (_window) KillTimer(_window, kRetryTimer);
    if (_attempt)
    {
        SetEvent(_attempt->cancelEvent); // aborts pipe I/O; the service then cancels the scan
        _attempt.reset();
    }
}

void GlanceCredential::OnStatusMessage(const std::wstring& text)
{
    if (_attempt && !text.empty()) SetStatus(text.c_str());
}

void GlanceCredential::OnResult(bool success, const std::wstring& reason, const std::wstring& password)
{
    _attempt.reset();
    if (success && !password.empty() && _provider)
    {
        WipePassword();
        if (SUCCEEDED(SHStrDupW(password.c_str(), &_password)))
        {
            _submitPending = true;
            if (_window) SetTimer(_window, kWipeTimer, kWipeDelayMs, nullptr); // never keep it around for long
            SetStatus(glance_text::kUnlocking);
            _provider->OnCredentialReady(); // LogonUI re-enumerates and auto-submits this tile
            return;
        }
    }

    if (reason == L"Present")
    {
        // Still sitting in front of the PC right after locking: wait for them to leave and come back,
        // or for them to ask (Enter / Try Again).
        SetStatus(glance_text::kPressEnter);
        ShowTryAgain(true);
        ScheduleAutoRetry();
        return;
    }

    _requireAbsence = false; // the camera has seen the user leave (or the attempt went past that point)
    if (reason != L"NoFace" && reason != L"NotRunning") _autoAttempts++;
    SetStatus(reason == L"NotRunning" ? glance_text::kNotRunning : glance_text::ForReason(reason));
    ShowTryAgain(true);
    ScheduleAutoRetry();
}

void GlanceCredential::WipePassword()
{
    if (_password)
    {
        SecureZeroMemory(_password, wcslen(_password) * sizeof(wchar_t));
        CoTaskMemFree(_password);
        _password = nullptr;
    }
}

void GlanceCredential::SetStatus(PCWSTR text)
{
    PWSTR copy = nullptr;
    if (FAILED(SHStrDupW(text, &copy))) return;
    CoTaskMemFree(_fieldStrings[GFI_STATUS]);
    _fieldStrings[GFI_STATUS] = copy;
    if (_events) _events->SetFieldString(this, GFI_STATUS, text);
}

void GlanceCredential::ShowTryAgain(bool show)
{
    _fieldStates[GFI_TRY_AGAIN].cpfs = show ? CPFS_DISPLAY_IN_SELECTED_TILE : CPFS_HIDDEN;
    if (_events) _events->SetFieldState(this, GFI_TRY_AGAIN, _fieldStates[GFI_TRY_AGAIN].cpfs);
}

// ---------- ICredentialProviderCredential ----------

HRESULT GlanceCredential::SetSelected(_Out_ BOOL* pbAutoLogon)
{
    _selected = true;
    *pbAutoLogon = HasCredential() ? TRUE : FALSE;
    if (!HasCredential())
    {
        _autoWindowEnd = GetTickCount64() + kAutoWindowMs;
        _autoAttempts = 0;
        StartAttempt(false); // also when the service looked down: it may just be starting after boot
    }
    return S_OK;
}

HRESULT GlanceCredential::SetDeselected()
{
    _selected = false;
    if (_submitPending) return S_OK; // LogonUI may deselect while it re-enumerates to auto-submit us
    CancelAttempt();
    WipePassword();
    SetStatus(_serviceReachable ? glance_text::kReady : glance_text::kNotRunning);
    ShowTryAgain(false);
    return S_OK;
}

HRESULT GlanceCredential::GetFieldState(DWORD dwFieldID, _Out_ CREDENTIAL_PROVIDER_FIELD_STATE* pcpfs,
    _Out_ CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE* pcpfis)
{
    if (dwFieldID >= GFI_NUM_FIELDS) return E_INVALIDARG;
    *pcpfs = _fieldStates[dwFieldID].cpfs;
    *pcpfis = _fieldStates[dwFieldID].cpfis;
    return S_OK;
}

HRESULT GlanceCredential::GetStringValue(DWORD dwFieldID, _Outptr_result_nullonfailure_ PWSTR* ppwsz)
{
    *ppwsz = nullptr;
    if (dwFieldID >= GFI_NUM_FIELDS || !_fieldStrings[dwFieldID]) return E_INVALIDARG;
    return SHStrDupW(_fieldStrings[dwFieldID], ppwsz);
}

HRESULT GlanceCredential::GetBitmapValue(DWORD dwFieldID, _Outptr_result_nullonfailure_ HBITMAP* phbmp)
{
    *phbmp = nullptr;
    if (dwFieldID != GFI_TILEIMAGE) return E_INVALIDARG;
    HBITMAP bmp = LoadBitmapW(HINST_THISDLL, MAKEINTRESOURCEW(IDB_TILE_IMAGE));
    if (!bmp) return HRESULT_FROM_WIN32(GetLastError());
    *phbmp = bmp;
    return S_OK;
}

HRESULT GlanceCredential::CommandLinkClicked(DWORD dwFieldID)
{
    if (dwFieldID != GFI_TRY_AGAIN) return E_INVALIDARG;
    StartAttempt(true);
    return S_OK;
}

HRESULT GlanceCredential::GetSerialization(_Out_ CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* pcpgsr,
    _Out_ CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* pcpcs,
    _Outptr_result_maybenull_ PWSTR* ppwszOptionalStatusText,
    _Out_ CREDENTIAL_PROVIDER_STATUS_ICON* pcpsiOptionalStatusIcon)
{
    *pcpgsr = CPGSR_NO_CREDENTIAL_NOT_FINISHED;
    *ppwszOptionalStatusText = nullptr;
    *pcpsiOptionalStatusIcon = CPSI_NONE;
    ZeroMemory(pcpcs, sizeof(*pcpcs));

    if (!HasCredential())
    {
        // Enter pressed before a face was recognized: just (re)start scanning.
        StartAttempt(true);
        return S_OK;
    }

    // Local accounts: DOMAIN\user comes from the tile's own user, only the password from the service.
    PWSTR protectedPassword = nullptr;
    HRESULT hr = ProtectIfNecessaryAndCopyPassword(_password, _cpus, &protectedPassword);
    _submitPending = false;
    if (_window) KillTimer(_window, kWipeTimer);
    WipePassword();
    if (SUCCEEDED(hr))
    {
        PWSTR domain = nullptr, username = nullptr;
        hr = SplitDomainAndUsername(_qualifiedUserName, &domain, &username);
        if (SUCCEEDED(hr))
        {
            KERB_INTERACTIVE_UNLOCK_LOGON kiul;
            hr = KerbInteractiveUnlockLogonInit(domain, username, protectedPassword, _cpus, &kiul);
            if (SUCCEEDED(hr)) hr = KerbInteractiveUnlockLogonPack(kiul, &pcpcs->rgbSerialization, &pcpcs->cbSerialization);
            if (SUCCEEDED(hr))
            {
                ULONG authPackage = 0;
                hr = RetrieveNegotiateAuthPackage(&authPackage);
                if (SUCCEEDED(hr))
                {
                    pcpcs->ulAuthenticationPackage = authPackage;
                    pcpcs->clsidCredentialProvider = CLSID_Glance;
                    *pcpgsr = CPGSR_RETURN_CREDENTIAL_FINISHED;
                }
            }
            CoTaskMemFree(domain);
            CoTaskMemFree(username);
        }
        SecureZeroMemory(protectedPassword, wcslen(protectedPassword) * sizeof(wchar_t));
        CoTaskMemFree(protectedPassword);
    }
    if (FAILED(hr))
    {
        SetStatus(glance_text::kLogonFailed);
        ShowTryAgain(true);
    }
    return hr;
}

HRESULT GlanceCredential::ReportResult(NTSTATUS ntsStatus, NTSTATUS,
    _Outptr_result_maybenull_ PWSTR* ppwszOptionalStatusText,
    _Out_ CREDENTIAL_PROVIDER_STATUS_ICON* pcpsiOptionalStatusIcon)
{
    *ppwszOptionalStatusText = nullptr;
    *pcpsiOptionalStatusIcon = CPSI_NONE;
    _submitPending = false;
    WipePassword();
    if (FAILED(HRESULT_FROM_NT(ntsStatus)))
    {
        SetStatus(ntsStatus == kStatusLogonFailure ? glance_text::kPasswordChanged : glance_text::kLogonFailed);
        ShowTryAgain(true);
    }
    return S_OK;
}

HRESULT GlanceCredential::GetUserSid(_Outptr_result_nullonfailure_ PWSTR* ppszSid)
{
    *ppszSid = nullptr;
    return _userSid ? SHStrDupW(_userSid, ppszSid) : E_UNEXPECTED;
}
