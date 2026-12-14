# Glance — Face Unlock for Windows (Design)

Date: 2026-12-13
Working name: **Glance** (placeholder; easy to rename)

## Intent and the why

The user has a personal Windows laptop with an ordinary (non-IR) webcam, so
Windows Hello Face is not available. They want iPhone-style Face ID: look at the
laptop on the real Windows lock screen and it unlocks. They also want a
tray-icon app (hidden icons area) with settings and calibration tools, styled to
look like Apple's Face ID UI.

Success: from the real lock screen (after Win+L, sleep, or a restart), the user
presses any key or clicks once to get past the picture/clock screen (a
third-party tile cannot dismiss it; the user accepted this), then looks at the
webcam and is signed in within ~2 seconds without typing. A stranger
or a photo of the user doesn't unlock it. The user can never be locked out of
their own laptop.

## Goals

1. A **sign-in tile on the real Windows lock/login screen** that unlocks the PC
   when it recognizes the enrolled face. Works for both:
   - unlocking a locked session (Win+L, wake from sleep), and
   - first sign-in after restart.
2. **Tray app** (notification area / hidden icons), starts with Windows. Clicking
   it opens a frosted panel: on/off toggle, enrolled face status, "Set Up Face",
   "Reset Face", settings.
3. **Calibration / enrollment** screen in the Face ID style: live camera view in a
   circle, ring of tick marks around it that fill as the user rolls their head in
   a circle, two passes like iPhone, ends with a checkmark animation. "Set up an
   alternate appearance" (e.g. glasses) as a second enrollment.
4. **Settings:** match strictness (Low / Standard / High), require-liveness
   toggle, auto-attempt on lock screen on/off, attempt timeout, which camera,
   start with Windows, update stored Windows password, run a "Test Face ID" check.
5. **One installer .exe** that installs everything; a working uninstaller.
6. **Build pipeline**: GitHub Actions on a Windows runner produces the installer
   (the development machine is Linux and cannot compile the Windows login
   component).

## Non-goals

- Replacing Windows Hello or working with a Windows **PIN**. The tile signs in
  with the user's Windows **password** (local account or Microsoft account
  password).
- Pixel-identical Face ID animation **on the lock screen itself**. Windows draws
  the lock screen; a credential provider tile only gets an icon, a title and a
  status line. The full Face ID look lives in the tray app and enrollment.
- Multiple users, domain/Azure AD joined machines, remote desktop sign-in.
- Apple's logo, Apple's Face ID glyph, the name "Face ID", or Apple's SF Pro font.
  The look is Face ID *style* with our own icon and name.

## Anti-goals (failure even if it technically works)

- **Any way it can lock the user out.** The normal Windows password tile must
  always remain available. Glance never filters or hides other credential
  providers. If anything goes wrong (service down, camera missing, error),
  the Glance tile just shows a status message and does nothing.
- The Windows password readable by anything but SYSTEM, or sent off the machine.
- Face data leaving the laptop. No network access at all.
- A printed photo or a phone photo held still unlocking it with default settings.
- Laggy or janky enrollment UI; it should feel smooth and Apple-like.

## Constraints

- **User's account:** a **local account** that signs in with a Windows Hello
  **PIN**. A local account with a PIN always has a password underneath; Glance
  signs in with that password. The "Windows Hello sign-in only" policy applies
  only to Microsoft accounts, so the password tile stays available, but the
  installer/tray app must still check that the password tile is not disabled and
  warn if it is. The PIN tile keeps working alongside Glance.
- Enrollment must handle a user who has forgotten the underlying password:
  if `LogonUser` rejects it, show how to reset it (Settings → Accounts →
  Sign-in options → Password) and don't finish setup until a valid password is
  stored. When the user later changes their password, the lock-screen attempt
  fails with "Your password changed — open Glance to update it", and they sign
  in with the PIN.

- Ordinary RGB webcam. Must work under poor-ish laptop lighting.
- The credential provider runs inside LogonUI.exe as SYSTEM, before any user is
  logged in. It must be small, never crash or hang LogonUI (all camera and ML work
  happens out-of-process), and time out gracefully.
- Must work with the camera that the user's tray app may also use (the camera
  can only be opened by one process at a time).
- Windows 10 22H2 and Windows 11, x64.
- Code-signing certificate is not available; SmartScreen will warn on install.
  Acceptable for personal use. Document "More info → Run anyway".

## Approaches considered

| Approach | Trade-off | Decision |
|---|---|---|
| **A. Custom credential provider tile + SYSTEM service + tray app** | Real lock screen unlock with any webcam. Lock-screen visuals limited to a tile. Most engineering; webcam spoofable without liveness. | **Picked by the user.** |
| B. Buy a Windows Hello IR webcam | Most secure, zero login code. Microsoft's lock screen look; tray app would be cosmetic. | Rejected: user wants it to work with their current webcam. |
| C. Full-screen fake lock screen overlay | Exact Face ID look, simplest. Not the real lock screen; restart still shows Windows login. | Rejected: user wants the real lock screen. |

## Architecture (decided)

Three components plus an installer.

### 1. `GlanceService` — Windows service (C# / .NET 8, runs as LocalSystem)

- Owns all **lock-screen** camera use and face matching.
- Face detection: OpenCV **YuNet** (ONNX). Face recognition: OpenCV **SFace**
  (ONNX) embeddings, cosine similarity. Both from OpenCV Model Zoo (Apache-2.0),
  via **OpenCvSharp4** (`OpenCvSharp4.Windows` runtime package).
- Liveness (on by default): reject a frame sequence where the face is
  rigid/static. Require natural micro-movement of the 5 YuNet landmarks
  relative to each other across ~10 frames plus at least one detected blink, or
  equivalent. Exact method left to the builder; must stop a still photo held in
  front of the camera. Must not make normal unlock take more than ~2.5 s.
  *(Builder's call, recorded:)* Default liveness targets still and hand-moved
  printed/phone photos. A video replay of the user on a phone is **out of scope**
  for the default; the "High" strictness setting adds a head-turn challenge
  ("Turn your head slightly left") which raises the bar but is slower. The README
  states plainly that this is less secure than an iPhone or Windows Hello.
- Stores:
  - Face templates (embeddings only, no photos) in
    `%ProgramData%\Glance\faces.bin`, encrypted with DPAPI (LocalMachine scope),
    folder ACL'd to SYSTEM + Administrators only.
  - Windows username, domain and password in **LSA private data**
    (`LsaStorePrivateData`). Readable only by SYSTEM.
  - Settings in `%ProgramData%\Glance\settings.json`.
- Exposes two **named pipes**:
  - `\\.\pipe\GlanceAuth` — only SYSTEM may connect (used by the credential
    provider). Request: `Authenticate(timeoutMs)`. Response: success +
    username/domain/password, or failure reason
    (`NoFace`, `NotRecognized`, `LivenessFailed`, `NoCamera`, `Disabled`,
    `NotEnrolled`, `Timeout`). Can stream status updates
    ("Looking for you…", "Hold still…") while it works.
  - `\\.\pipe\GlanceControl` — only the enrolled interactive user + admins.
    Used by the tray app: get status, save enrollment templates, delete
    templates, set password (service verifies with `LogonUser` before storing),
    get/set settings, run test match.
- Does not hold the camera open when not authenticating.

### 2. `GlanceCredentialProvider` — credential provider DLL (C++, COM)

- Based on Microsoft's `SampleV2CredentialProvider`
  (Windows-classic-samples, MIT). Implements `ICredentialProvider`,
  `ICredentialProviderCredential2`.
- Usage scenarios: `CPUS_LOGON` and `CPUS_UNLOCK_WORKSTATION` only.
- Tile: Glance icon (bitmap), title "Glance", status line field.
- Flow: when the tile is shown/selected and auto-attempt is on, it opens
  `GlanceAuth` on a background thread, updates the status text as the service
  reports progress, and on success packs a `KERB_INTERACTIVE_UNLOCK_LOGON` with the
  returned credentials and auto-submits (via `CredentialsChanged` +
  `GetSerialization`). It wipes the password from memory right after use.
- Failure: status shows the reason ("Face not recognized — try again or use your
  password"). A "Try Again" command link restarts the attempt. Never more than
  a set number of automatic retries (default 3) per lock screen showing.
- Glance should be the **default tile** when enrolled and enabled, so it starts
  scanning as soon as the lock screen is dismissed. Password tile always one
  click away under "Sign-in options".
- Never blocks the LogonUI UI thread. Any pipe/service error → fail closed with
  a message.

### 3. `GlanceTray` — tray app (C# / .NET 8, WPF)

- Notification-area icon (our own face-outline-in-rounded-square glyph). Left
  click opens the panel near the tray; right click gives Open / Test / Quit.
- Starts at login (HKCU Run key, toggle in settings).
- **Panel** (~360×480, rounded corners, acrylic/frosted background, dark by
  default): big Glance glyph, status ("Glance is on · 1 appearance"), on/off
  switch, "Set Up Glance" / "Set Up an Alternate Appearance" / "Reset Glance",
  "Settings", "Test".
- **Enrollment window** (centered, dark, borderless, rounded):
  1. Intro screen: glyph + "How to Set Up Glance" + "Get Started" pill button.
  2. Camera preview masked to a circle; around it a ring of ~60 short radial
     tick marks, grey. As the user moves their head in a circle, ticks in the
     corresponding direction turn green (head yaw/pitch from YuNet landmarks).
     Instruction text: "Move your head slowly to complete the circle."
  3. "First Glance scan complete." → Continue → second pass.
  4. Checkmark draws in, "Glance is now set up." Done.
  5. Then asks for the Windows password once ("Glance needs your Windows
     password to unlock your PC. It's stored encrypted and only used on this
     PC.") and sends it to the service, which verifies it.
- The tray app does its own camera capture during enrollment and test, computes
  SFace embeddings, and sends embeddings (not images) to the service. Same ONNX
  models as the service.
- Fonts: Segoe UI Variable (closest system font to SF Pro). Accent green
  `#34C759`-like for completed ticks, system blue for buttons. 60 fps animations,
  spring-like easing.

### 4. Installer

- **Inno Setup** script producing `GlanceSetup.exe` (admin required).
- Installs to `C:\Program Files\Glance\`, registers the credential provider
  (COM CLSID under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{CLSID}`
  and `HKCR\CLSID\{CLSID}`), installs and starts the service, adds the tray app
  to startup, launches the tray app at the end.
- Uninstaller unregisters the credential provider first, then stops/removes the
  service, wipes LSA secret and ProgramData.
- Recovery note in README: if anything ever misbehaves, use the password tile;
  worst case, boot to Safe Mode (third-party credential providers still load,
  but the password tile is always there) and run the uninstaller, or delete the
  provider's registry key.

### 5. Build

- Repo layout: `src/GlanceService`, `src/GlanceTray`, `src/GlanceCore` (shared C#:
  face pipeline, pipe protocol), `src/GlanceCredentialProvider` (C++ VS project),
  `installer/glance.iss`, `models/` (YuNet + SFace ONNX), `.github/workflows/build.yml`.
- GitHub Actions `windows-latest`: build C++ with MSBuild, publish .NET apps
  self-contained win-x64, compile Inno Setup, upload `GlanceSetup.exe` as an
  artifact (and as a Release on tags).
- Unit tests for the C# side (pipe protocol, matching thresholds, template
  storage, settings) run on Linux and in CI. The credential provider and camera
  are tested manually on the user's laptop with a written test checklist.

## Matching thresholds (starting values, tunable)

- SFace cosine similarity: Low 0.30, Standard 0.363 (OpenCV's recommended),
  High 0.42. Must match on ≥3 of the best 5 frames within the attempt window.
- Attempt window default 4 s on the lock screen.

## Left to the builder

- Exact liveness method, as long as it meets the anti-goal and the time budget.
- Pipe message format (length-prefixed JSON is fine).
- Exact tick-ring geometry, easing curves and animation timing, within the
  Face ID-style description above.
- Icon artwork (simple, original).
- Logging (to `%ProgramData%\Glance\logs`, no secrets or images ever logged).
