#include <initguid.h>
#include "GlanceProvider.h"

#include <new>
#include <propkey.h>
#include "Dll.h"
#include "GlanceCredential.h"
#include "PipeClient.h"
#include "guid.h"

namespace
{
    constexpr DWORD kStatusBudgetMs = 300; // keep the lock screen snappy even if the service is slow

    // True when the tile user (DOMAIN\user or user) is the account Glance was set up for.
    bool IsEnrolledUser(ICredentialProviderUser* user, const std::wstring& enrolled)
    {
        if (enrolled.empty()) return false;
        PWSTR name = nullptr;
        bool match = false;
        if (SUCCEEDED(user->GetStringValue(PKEY_Identity_UserName, &name)) && name)
        {
            match = CompareStringOrdinal(name, -1, enrolled.c_str(), -1, TRUE) == CSTR_EQUAL;
            CoTaskMemFree(name);
        }
        if (!match && SUCCEEDED(user->GetStringValue(PKEY_Identity_QualifiedUserName, &name)) && name)
        {
            const wchar_t* slash = wcsrchr(name, L'\\');
            match = CompareStringOrdinal(slash ? slash + 1 : name, -1, enrolled.c_str(), -1, TRUE) == CSTR_EQUAL;
            CoTaskMemFree(name);
        }
        return match;
    }

    bool IsLocalUser(ICredentialProviderUser* user)
    {
        GUID provider = {};
        return SUCCEEDED(user->GetProviderID(&provider)) && provider == Identity_LocalUserProvider;
    }
}

GlanceProvider::GlanceProvider()
{
    DllAddRef();
}

GlanceProvider::~GlanceProvider()
{
    ReleaseCredentials();
    if (_users) _users->Release();
    if (_events) _events->Release();
    DllRelease();
}

HRESULT GlanceProvider::SetUsageScenario(CREDENTIAL_PROVIDER_USAGE_SCENARIO cpus, DWORD)
{
    switch (cpus)
    {
    case CPUS_LOGON:
    case CPUS_UNLOCK_WORKSTATION:
        _cpus = cpus;
        _recreate = true;
        return S_OK;
    default:
        return E_NOTIMPL; // not offered for UAC prompts, password change, etc.
    }
}

HRESULT GlanceProvider::Advise(_In_ ICredentialProviderEvents* pcpe, _In_ UINT_PTR upAdviseContext)
{
    if (_events) _events->Release();
    _events = pcpe;
    _events->AddRef();
    _adviseContext = upAdviseContext;
    return S_OK;
}

HRESULT GlanceProvider::UnAdvise()
{
    if (_events) _events->Release();
    _events = nullptr;
    return S_OK;
}

HRESULT GlanceProvider::GetFieldDescriptorCount(_Out_ DWORD* pdwCount)
{
    *pdwCount = GFI_NUM_FIELDS;
    return S_OK;
}

HRESULT GlanceProvider::GetFieldDescriptorAt(DWORD dwIndex, _Outptr_result_nullonfailure_ CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR** ppcpfd)
{
    *ppcpfd = nullptr;
    if (dwIndex >= GFI_NUM_FIELDS) return E_INVALIDARG;
    return FieldDescriptorCoAllocCopy(s_rgCredProvFieldDescriptors[dwIndex], ppcpfd);
}

HRESULT GlanceProvider::SetUserArray(_In_ ICredentialProviderUserArray* users)
{
    if (_users) _users->Release();
    _users = users;
    _users->AddRef();
    _recreate = true;
    return S_OK;
}

void GlanceProvider::ReleaseCredentials()
{
    for (auto* c : _credentials) c->Release();
    _credentials.clear();
}

void GlanceProvider::CreateCredentials()
{
    ReleaseCredentials();
    _wantDefault = false;
    if (!_users) return;

    glance::ServiceStatus status = glance::QueryServiceStatus(kStatusBudgetMs);
    // Reachable but turned off or not set up: offer nothing, the normal sign-in options stay as they are.
    if (status.reachable && !status.ready) return;

    DWORD count = 0;
    _users->GetCount(&count);
    for (DWORD i = 0; i < count; i++)
    {
        ICredentialProviderUser* user = nullptr;
        if (FAILED(_users->GetAt(i, &user))) continue;
        // Ready: only the enrolled local account. Service down: the first local account, to say so.
        bool offer = IsLocalUser(user) && (status.reachable ? IsEnrolledUser(user, status.user) : _credentials.empty());
        if (offer)
        {
            auto* cred = new (std::nothrow) GlanceCredential();
            if (cred && SUCCEEDED(cred->Initialize(_cpus, user, this, status.reachable, status.autoAttempt)))
                _credentials.push_back(cred);
            else if (cred)
                cred->Release();
        }
        user->Release();
    }
    _wantDefault = status.reachable && status.autoAttempt && !_credentials.empty();
}

HRESULT GlanceProvider::GetCredentialCount(_Out_ DWORD* pdwCount, _Out_ DWORD* pdwDefault, _Out_ BOOL* pbAutoLogonWithDefault)
{
    if (_recreate)
    {
        CreateCredentials();
        _recreate = false;
    }
    *pdwCount = static_cast<DWORD>(_credentials.size());
    *pdwDefault = CREDENTIAL_PROVIDER_NO_DEFAULT;
    *pbAutoLogonWithDefault = FALSE;

    for (DWORD i = 0; i < _credentials.size(); i++)
    {
        if (_credentials[i]->HasCredential())
        {
            // A face was just recognized: ask LogonUI to submit this tile now.
            *pdwDefault = i;
            *pbAutoLogonWithDefault = TRUE;
            return S_OK;
        }
    }
    if (_wantDefault) *pdwDefault = 0;
    return S_OK;
}

HRESULT GlanceProvider::GetCredentialAt(DWORD dwIndex, _Outptr_result_nullonfailure_ ICredentialProviderCredential** ppcpc)
{
    *ppcpc = nullptr;
    if (dwIndex >= _credentials.size()) return E_INVALIDARG;
    return _credentials[dwIndex]->QueryInterface(IID_PPV_ARGS(ppcpc));
}

void GlanceProvider::OnCredentialReady()
{
    if (_events) _events->CredentialsChanged(_adviseContext);
}

HRESULT Glance_CreateInstance(_In_ REFIID riid, _Outptr_ void** ppv)
{
    *ppv = nullptr;
    auto* provider = new (std::nothrow) GlanceProvider();
    if (!provider) return E_OUTOFMEMORY;
    HRESULT hr = provider->QueryInterface(riid, ppv);
    provider->Release();
    return hr;
}
