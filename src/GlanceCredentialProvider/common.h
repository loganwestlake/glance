// Glance tile fields and the text it shows.
#pragma once
#include "helpers.h"
#include <shlguid.h> // CPFG_CREDENTIAL_PROVIDER_LOGO / _LABEL

enum GLANCE_FIELD_ID
{
    GFI_TILEIMAGE = 0,
    GFI_LABEL = 1,
    GFI_LARGE_TEXT = 2,
    GFI_STATUS = 3,
    GFI_TRY_AGAIN = 4,
    GFI_NUM_FIELDS = 5,
};

struct FIELD_STATE_PAIR
{
    CREDENTIAL_PROVIDER_FIELD_STATE cpfs;
    CREDENTIAL_PROVIDER_FIELD_INTERACTIVE_STATE cpfis;
};

static const FIELD_STATE_PAIR s_rgFieldStatePairs[] =
{
    { CPFS_DISPLAY_IN_BOTH, CPFIS_NONE },          // GFI_TILEIMAGE: icon under "Sign-in options"
    { CPFS_HIDDEN, CPFIS_NONE },                   // GFI_LABEL: tooltip for the sign-in option
    { CPFS_HIDDEN, CPFIS_NONE },                   // GFI_LARGE_TEXT
    { CPFS_DISPLAY_IN_SELECTED_TILE, CPFIS_NONE }, // GFI_STATUS: "Looking for you…"
    { CPFS_HIDDEN, CPFIS_NONE },                   // GFI_TRY_AGAIN: shown after a failed attempt
};

static const CREDENTIAL_PROVIDER_FIELD_DESCRIPTOR s_rgCredProvFieldDescriptors[] =
{
    { GFI_TILEIMAGE, CPFT_TILE_IMAGE, const_cast<PWSTR>(L"Image"), CPFG_CREDENTIAL_PROVIDER_LOGO },
    { GFI_LABEL, CPFT_SMALL_TEXT, const_cast<PWSTR>(L"Tooltip"), CPFG_CREDENTIAL_PROVIDER_LABEL },
    { GFI_LARGE_TEXT, CPFT_LARGE_TEXT, const_cast<PWSTR>(L"Glance") },
    { GFI_STATUS, CPFT_SMALL_TEXT, const_cast<PWSTR>(L"Status") },
    { GFI_TRY_AGAIN, CPFT_COMMAND_LINK, const_cast<PWSTR>(L"Try Again") },
};

namespace glance_text
{
    constexpr const wchar_t* kReady = L"Look at your camera to unlock";
    constexpr const wchar_t* kStarting = L"Looking for you…";
    constexpr const wchar_t* kUnlocking = L"Unlocking…";
    constexpr const wchar_t* kNotRunning = L"Glance isn't running — use your PIN";
    constexpr const wchar_t* kPasswordChanged = L"Your password changed — open Glance to update it";
    constexpr const wchar_t* kPressEnter = L"Press Enter to unlock with Glance";
    constexpr const wchar_t* kLogonFailed = L"Couldn't sign in — use your PIN";

    inline const wchar_t* ForReason(const std::wstring& reason)
    {
        if (reason == L"NoFace") return L"No face found — Try Again or use your PIN";
        if (reason == L"NotRecognized") return L"Face not recognized — Try Again or use your PIN";
        if (reason == L"LivenessFailed") return L"Move your head slightly, then Try Again";
        if (reason == L"PhotoDetected") return L"That looked like a photo \u2014 Try Again or use your PIN";
        if (reason == L"NoCamera") return L"Camera unavailable — use your PIN";
        if (reason == L"Disabled" || reason == L"NotEnrolled") return L"Glance isn't set up — use your PIN";
        if (reason == L"PasswordChanged") return kPasswordChanged;
        if (reason == L"Timeout") return L"Took too long — Try Again or use your PIN";
        return L"Something went wrong — use your PIN";
    }
}
