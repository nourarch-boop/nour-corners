# Nour Corners

Hot corners for Windows. Rest the mouse in a corner of the screen, at the middle of its top edge or at the middle of
its left edge, or swipe there with a finger on a touchscreen, and Nour Corners does what you picked for that spot:
Back, Task View, Show desktop, Start menu, Notifications and calendar, Quick settings, Search, Widgets, Screenshot
or Lock the PC.

The left edge has two actions: one for when the desktop is under it, one for when an app is. A finger that starts
right at an edge or corner over the desktop does not draw the desktop's blue selection box.

It lives in the taskbar corner. Click its icon to choose what each spot does.

## Build

Needs only Windows: it is built with the .NET Framework compiler that comes with it.

```powershell
.\build-nour-corners.ps1
```

This makes `NourCorners-new.exe` and runs its self-test.

## Install

```powershell
powershell -ExecutionPolicy Bypass -File .\install-nour-corners.ps1
```

Installs for this Windows user in `%LOCALAPPDATA%\Programs\Nour Corners`, with a Start menu entry, a start at
sign-in and an entry in Settings > Apps > Installed apps. `check-nour-corners-install.ps1` checks the install.

## Files

- `NourCorners.cs`: the app: the spots, the window, the tray menu and the self-test.
- `FingerInput.cs`: finger swipes on the touchscreen.
- `NourCorners-fonts`: the Inter font, under the SIL Open Font License (`Inter-OFL.txt`).
