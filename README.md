# Glance — face unlock for Windows

<img src="docs/glance-icon.png" width="96" align="right" alt="Glance icon">

Glance lets you unlock your Windows laptop by looking at its ordinary webcam. It's
for laptops without a Windows Hello infrared camera.

- **Lock screen sign-in option.** Glance shows up next to your PIN under *Sign-in options*. Lock your PC
  (**Windows + L**), press any key, and look at the camera.
- **Tray app.** Glance lives in the hidden icons area by the clock. Click it for the on/off switch, setup,
  a test button, and settings.
- **Face ID-style setup.** You look at the camera and roll your head in a circle while a ring of ticks turns
  green, twice. When you're done you get a checkmark.
- **Private.** Glance stores face data (numbers, never photos) and your Windows password encrypted on this PC
  only. It never uses the internet.
- **Can't lock you out.** Your PIN and password always stay on the lock screen. If anything goes wrong, Glance
  shows a message and you use your PIN.

> **Security, honestly:** a normal webcam is less secure than an iPhone or a Windows Hello camera. Glance's
> *Movement Check* stops photos of you, even ones that are moved around, but a video of you played on a phone
> might get past it. Turning on **High** in Settings adds a "turn your head" check.

## Get the installer (`GlanceSetup-<version>.exe`)

GitHub builds the installer for you. It's free.

1. Create a new repository on GitHub. Private is fine.
2. Upload this folder to it, or push it with git.
3. Open the repository's **Actions** tab. The **Build Glance** run starts by itself and takes about 10 minutes.
4. Open the finished run and download **GlanceSetup-1.0.N** under *Artifacts* (N goes up with every build). It's a zip with `GlanceSetup-1.0.N.exe`
   inside.

To get a release download instead, push a tag such as `v1.0.0`.

## Install and set up

1. Run `GlanceSetup-<version>.exe`. Newer versions install over older ones. Windows SmartScreen may warn you because the installer isn't code-signed. Click
   **More info → Run anyway**.
2. Leave **Set up Glance now** ticked at the end. The setup window opens:
   - **Get Started** → look at the camera and slowly move your head in a circle until the ring is green.
   - **Continue** → do the circle a second time.
   - Enter your **Windows password** once. This is the password behind your PIN, not the PIN itself. Glance
     needs it to sign you in, and it checks the password before saving it.
     *Forgot it?* Reset it in **Settings → Accounts → Sign-in options → Password**, then try again.
3. Press **Windows + L**, press any key, choose the **Glance** icon under *Sign-in options* (only needed the
   first time; Windows remembers it), and look at the camera.

## Using it

**Locking while you're still sitting there?** Glance won't unlock again on its own until it has seen you step
away. It shows *"Press Enter to unlock with Glance"*, and pressing **Enter** scans right away. Pressing Enter
on the Glance option always starts a scan.

| Where | What you can do |
|---|---|
| Tray icon, left click | On/off switch, set up an alternate appearance (glasses, hat…), Test Glance, Settings, Reset |
| Tray icon, right click | Open, Test, Settings, Quit |
| Settings | How strict the match is (Low / Standard / High), anti-photo check, optional head-turn check, start scanning automatically, which camera, scan time, update your Windows password, start with Windows |

**Is it unlocking for the wrong people or a photo?**

- **Other people (even family):** raise **Settings → How strict** to High. Higher is pickier about it being you.
- **A photo or a phone screen:** the **anti-photo check** (Settings, on by default) looks at texture, glare and
  screen patterns to spot a fake — no movement needed. It catches obvious photos and screens but is not perfect:
  a high-quality print in good light, or a video of you, can still beat a regular webcam. For the toughest cases
  turn on **Ask me to turn my head**, or use a Windows Hello infrared camera.
- **Calibrate it:** run `GlanceTray.exe --spoofcheck` (or Glance tray → it's also logged on every attempt in
  `C:\ProgramData\Glance\logs`). Check your real face, then a photo of yourself, and compare the scores.

**Changed your Windows password?** The lock screen will say *"Your password changed — open Glance to update
it."* Sign in with your PIN, then use **Settings → Update Windows Password**.

## If something goes wrong

- Your **PIN and password are always available** under *Sign-in options*.
- Turn Glance off from the tray icon, or uninstall it from **Settings → Apps**. Uninstalling removes it from the
  lock screen first and then deletes all face data and the stored password.
- If you ever need to remove the lock screen option by hand, run this in an administrator Command Prompt and
  restart:
  ```
  reg delete "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{8E3F2A61-5C7B-4D1E-9A0F-3B6C2D4E5F71}" /f
  ```
- Logs (no photos, no passwords) are in `C:\ProgramData\Glance\logs` (admin only).

## How it works

```
 Lock screen (LogonUI)                 Glance Service (SYSTEM)                 Tray app (you)
 ┌────────────────────────┐  pipe     ┌──────────────────────────┐   pipe    ┌───────────────────┐
 │ GlanceCredentialProvider│ ───────▶ │ camera → YuNet (find face)│ ◀──────── │ setup, settings,  │
 │  "Looking for you…"     │ ◀─────── │ SFace (match) → movement  │           │ test, password    │
 │  signs in with password │  result  │ check → password (LSA)    │           └───────────────────┘
 └────────────────────────┘           └──────────────────────────┘
```

| Folder | What |
|---|---|
| `src/GlanceCore` | Shared C# logic: matching, movement check, setup ring tracking, pipe protocol (unit-tested) |
| `src/GlanceService` | Windows service: camera, face models, encrypted storage, pipes |
| `src/GlanceTray` | Tray app and Face ID-style windows (WPF, written in C# only) |
| `src/GlanceCredentialProvider` | C++ lock screen sign-in option |
| `installer/` | Inno Setup script |
| `tests/` | C# tests and the C++ message-parser tests |

Build locally on Windows (Visual Studio 2022 with C++ and .NET 8, plus Inno Setup 6). This is the same as the
GitHub workflow in `.github/workflows/build.yml`:

```
pwsh scripts/download-models.ps1
dotnet test tests/GlanceCore.Tests
dotnet publish src/GlanceService -c Release -r win-x64 --self-contained -o publish/service
dotnet publish src/GlanceTray -c Release -r win-x64 --self-contained -o publish/tray
msbuild src/GlanceCredentialProvider/GlanceCredentialProvider.vcxproj /p:Configuration=Release /p:Platform=x64
iscc installer/glance.iss
```

See `docs/TESTING.md` for the on-laptop test checklist and `THIRD-PARTY-NOTICES.txt` for licenses.
Glance is not affiliated with Apple or Microsoft.
