// The "Glance" sign-in option shown under the user's tile on the lock/logon screen.
#pragma once

#include <windows.h>
#include <memory>
#include <string>
#include "common.h"

class GlanceProvider;

namespace glance
{
    // Shared between the credential (UI thread) and one background attempt thread.
    struct Attempt
    {
        HANDLE cancelEvent = nullptr;
        HWND target = nullptr;
        bool requireAbsence = false;
        ~Attempt() { if (cancelEvent) CloseHandle(cancelEvent); }
    };
}

class GlanceCredential : public ICredentialProviderCredential2
{
public:
    // IUnknown
    IFACEMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&_cRef); }
    IFACEMETHODIMP_(ULONG) Release()
    {
        LONG cRef = InterlockedDecrement(&_cRef);
        if (!cRef) delete this;
        return cRef;
    }
    IFACEMETHODIMP QueryInterface(_In_ REFIID riid, _COM_Outptr_ void** ppv)
    {
        static const QITAB qit[] =
        {
            QITABENT(GlanceCredential, ICredentialProviderCredential),
            QITABENT(GlanceCredential, ICredentialProviderCredential2),
            { 0 },
        };
        return QISearch(this, qit, riid, ppv);
    }

    // ICredentialProviderCredential
    IFACEMETHODIMP Advise(_In_ ICredentialProviderCredentialEvents* pcpce);
    IFACEMETHODIMP UnAdvise();
    IFACEMETHODIMP SetSelected(_Out_ BOOL* pbAutoLogon);
    IFACEMETHODIMP SetDeselected();
    IFACEMETHODIMP GetFieldState(DWORD dwFieldID, _Out_ CREDENTIAL_PROVIDER_FIELD_STATE* pcpfs,
        _Out_ CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE* pcpfis);
    IFACEMETHODIMP GetStringValue(DWORD dwFieldID, _Outptr_result_nullonfailure_ PWSTR* ppwsz);
    IFACEMETHODIMP GetBitmapValue(DWORD dwFieldID, _Outptr_result_nullonfailure_ HBITMAP* phbmp);
    IFACEMETHODIMP GetCheckboxValue(DWORD, _Out_ BOOL* pbChecked, _Outptr_result_nullonfailure_ PWSTR* ppwszLabel)
    { *pbChecked = FALSE; *ppwszLabel = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetComboBoxValueCount(DWORD, _Out_ DWORD* pcItems, _Out_ DWORD* pdwSelectedItem)
    { *pcItems = 0; *pdwSelectedItem = 0; return E_NOTIMPL; }
    IFACEMETHODIMP GetComboBoxValueAt(DWORD, DWORD, _Outptr_result_nullonfailure_ PWSTR* ppwszItem)
    { *ppwszItem = nullptr; return E_NOTIMPL; }
    IFACEMETHODIMP GetSubmitButtonValue(DWORD, _Out_ DWORD* pdwAdjacentTo) { *pdwAdjacentTo = 0; return E_NOTIMPL; }
    IFACEMETHODIMP SetStringValue(DWORD, _In_ PCWSTR) { return E_NOTIMPL; }
    IFACEMETHODIMP SetCheckboxValue(DWORD, BOOL) { return E_NOTIMPL; }
    IFACEMETHODIMP SetComboBoxSelectedValue(DWORD, DWORD) { return E_NOTIMPL; }
    IFACEMETHODIMP CommandLinkClicked(DWORD dwFieldID);
    IFACEMETHODIMP GetSerialization(_Out_ CREDENTIAL_PROVIDER_GET_SERIALIZATION_RESPONSE* pcpgsr,
        _Out_ CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION* pcpcs,
        _Outptr_result_maybenull_ PWSTR* ppwszOptionalStatusText,
        _Out_ CREDENTIAL_PROVIDER_STATUS_ICON* pcpsiOptionalStatusIcon);
    IFACEMETHODIMP ReportResult(NTSTATUS ntsStatus, NTSTATUS ntsSubstatus,
        _Outptr_result_maybenull_ PWSTR* ppwszOptionalStatusText,
        _Out_ CREDENTIAL_PROVIDER_STATUS_ICON* pcpsiOptionalStatusIcon);

    // ICredentialProviderCredential2
    IFACEMETHODIMP GetUserSid(_Outptr_result_nullonfailure_ PWSTR* ppszSid);

    GlanceCredential();
    HRESULT Initialize(CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus, ICredentialProviderUser* user,
        GlanceProvider* provider, bool serviceReachable, bool autoAttempt);
    bool HasCredential() const { return _password != nullptr; }

    static LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wParam, LPARAM lParam);

private:
    ~GlanceCredential();
    void StartAttempt(bool userInitiated);
    void ScheduleAutoRetry();
    void CancelAttempt();
    void SetStatus(PCWSTR text);
    void ShowTryAgain(bool show);
    void OnStatusMessage(const std::wstring& text);
    void OnResult(bool success, const std::wstring& reason, const std::wstring& password);
    void WipePassword();

    LONG _cRef = 1;
    CREDENTIAL_PROVIDER_USAGE_SCENARIO _cpus = CPUS_INVALID;
    FIELD_STATE_PAIR _fieldStates[GFI_NUM_FIELDS] = {};
    PWSTR _fieldStrings[GFI_NUM_FIELDS] = {};
    PWSTR _userSid = nullptr;
    PWSTR _qualifiedUserName = nullptr; // DOMAIN\user of the tile's user
    PWSTR _password = nullptr;          // only between a successful scan and GetSerialization
    ICredentialProviderCredentialEvents* _events = nullptr;
    GlanceProvider* _provider = nullptr; // weak: the provider owns us
    HWND _window = nullptr;              // message-only window on LogonUI's thread
    std::shared_ptr<glance::Attempt> _attempt;
    int _autoAttempts = 0;            // failed automatic scans (not counting "no face" / "still present")
    ULONGLONG _autoWindowEnd = 0;     // automatic retries stop this long after the tile was selected
    bool _selected = false;
    bool _requireAbsence = false;     // after Win+L: don't unlock until the face has left the camera once
    bool _submitPending = false;      // face recognized, waiting for LogonUI to call GetSerialization
    bool _serviceReachable = false;
    bool _autoAttempt = true;
};
