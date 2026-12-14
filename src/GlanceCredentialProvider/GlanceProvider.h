// Glance credential provider: adds a "Glance" sign-in option for the enrolled user.
#pragma once

#include <windows.h>
#include <vector>
#include "helpers.h"

class GlanceCredential;

class GlanceProvider : public ICredentialProvider, public ICredentialProviderSetUserArray
{
public:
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
            QITABENT(GlanceProvider, ICredentialProvider),
            QITABENT(GlanceProvider, ICredentialProviderSetUserArray),
            { 0 },
        };
        return QISearch(this, qit, riid, ppv);
    }

    // ICredentialProvider
    IFACEMETHODIMP SetUsageScenario(CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus, DWORD dwFlags);
    IFACEMETHODIMP SetSerialization(_In_ CREDENTIAL_PROVIDER_CREDENTIAL_SERIALIZATION const*) { return E_NOTIMPL; }
    IFACEMETHODIMP Advise(_In_ ICredentialProviderEvents* pcpe, _In_ UINT_PTR upAdviseContext);
    IFACEMETHODIMP UnAdvise();
    IFACEMETHODIMP GetFieldDescriptorCount(_Out_ DWORD* pdwCount);
    IFACEMETHODIMP GetFieldDescriptorAt(DWORD dwIndex, _Outptr_result_nullonfailure_ CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR** ppcpfd);
    IFACEMETHODIMP GetCredentialCount(_Out_ DWORD* pdwCount, _Out_ DWORD* pdwDefault, _Out_ BOOL* pbAutoLogonWithDefault);
    IFACEMETHODIMP GetCredentialAt(DWORD dwIndex, _Outptr_result_nullonfailure_ ICredentialProviderCredential** ppcpc);

    // ICredentialProviderSetUserArray
    IFACEMETHODIMP SetUserArray(_In_ ICredentialProviderUserArray* users);

    // Called by a credential (on LogonUI's thread) once a face was recognized.
    void OnCredentialReady();

    friend HRESULT Glance_CreateInstance(_In_ REFIID riid, _Outptr_ void** ppv);

private:
    GlanceProvider();
    ~GlanceProvider();
    void ReleaseCredentials();
    void CreateCredentials();

    LONG _cRef = 1;
    CREDENTIAL_PROVIDER_USAGE_SCENARIO _cpus = CPUS_INVALID;
    ICredentialProviderUserArray* _users = nullptr;
    ICredentialProviderEvents* _events = nullptr;
    UINT_PTR _adviseContext = 0;
    std::vector<GlanceCredential*> _credentials;
    bool _recreate = true;
    bool _wantDefault = false;
};
