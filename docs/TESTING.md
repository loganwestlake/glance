# Testing Glance on your laptop

Automated tests cover the matching, movement check, setup ring, settings, and message formats. Everything that
needs real Windows, a real camera, and the real lock screen is checked by hand with this list. Tick each one.

## Install
- [ ] `GlanceSetup.exe` installs (SmartScreen → More info → Run anyway).
- [ ] The Glance icon appears in the hidden icons area (^ by the clock).
- [ ] The setup window opens at the end of the install.

## Setup window
- [ ] The intro screen shows the glyph, "How to Set Up Glance", and a blue **Get Started** button.
- [ ] The camera appears inside the circle, mirrored like a selfie.
- [ ] No face → "Position your face within the frame." Far away → "Move a little closer."
- [ ] Moving your head right lights ticks on the **right** of the ring, and looking up lights the **top**.
- [ ] The ring fills with a full slow head circle (not too easy, not frustrating).
- [ ] "First Glance scan complete." → **Continue** → second circle.
- [ ] Password screen: a wrong password shows the reset-in-Settings message; the right one moves on.
- [ ] The checkmark draws itself, then "Glance is now set up."
- [ ] Camera in use by another app (e.g. Teams) → "Camera Unavailable" + Try Again.

## Tray panel
- [ ] Left click opens the panel above the tray; clicking elsewhere closes it.
- [ ] **Test Glance** → "Recognized ✓" for you, "Face not recognized" for someone else.
- [ ] The on/off switch works; when off, the Glance option disappears from the lock screen.
- [ ] Set Up an Alternate Appearance works (e.g. with glasses).
- [ ] Reset Glance asks first, then the status shows "Not set up".

## Lock screen
- [ ] Windows + L → press a key → Glance is under Sign-in options next to the PIN.
- [ ] Choosing Glance shows "Looking for you…" and unlocks within ~2 s.
- [ ] After the first time, Glance is picked automatically (Windows remembers the last option).
- [ ] Restart the PC → first sign-in with Glance works too.
- [ ] Sleep/wake → unlock with Glance works.
- [ ] **A printed or on-screen photo of you does NOT unlock** (move it around too).
- [ ] Another person does NOT unlock; they see "Face not recognized" and Try Again.
- [ ] Cover the camera → "No face found" after the scan time; **Try Again** works; the PIN works.
- [ ] Stop the service (`sc stop GlanceService` as admin) → lock screen says "Glance isn't running — use your PIN".
- [ ] Change your Windows password → the lock screen says "Your password changed — open Glance to update it";
      the PIN works; Settings → Update Windows Password fixes it.
- [ ] High strictness asks "Turn your head slightly left" and unlocks after you turn.

## Uninstall
- [ ] Settings → Apps → Glance → Uninstall. The lock screen option is gone after the next lock.
- [ ] `C:\ProgramData\Glance` is gone.

## Tuning (only if needed)
- **Movement check too strict** (you have to move a lot): lower `ParallaxThreshold` in
  `src/GlanceCore/Liveness.cs` (default 0.05).
- **Photos get through:** raise it a little (try 0.07), or use High strictness.
- **Ring fills too easily or too slowly:** change `Gain` / `DeadZone` in `src/GlanceCore/Enrollment.cs`.
- **Not recognized often:** use Low strictness, redo setup in better light, or add an alternate appearance.
