# Battery Watts — User Guide

*Português: [GUIA_DO_USUARIO.md](GUIA_DO_USUARIO.md)*

Battery Watts puts a small icon next to the Windows clock that shows, live, how much power is going **into** your laptop battery and how much is being **used**.

## Contents

1. [Requirements](#1-requirements)
2. [Installing](#2-installing)
3. [Reading the icon](#3-reading-the-icon)
4. [Settings](#4-settings)
5. [Everyday tips](#5-everyday-tips)
6. [Troubleshooting](#6-troubleshooting)
7. [Updating](#7-updating)
8. [Uninstalling](#8-uninstalling)
9. [Privacy](#9-privacy)

## 1. Requirements

- A **laptop** (or tablet) running **Windows 10 or Windows 11**.
- Nothing else: no installer, no .NET download, no admin rights.

Desktops without a battery can run it, but there is nothing to show (the icon reads `--`).

## 2. Installing

1. Open the project's **Releases** page on GitHub and download **`BatteryWatts.exe`**.
2. Create a folder that will stay put, for example:
   `C:\Users\<you>\AppData\Local\Programs\BatteryWatts\`
   (type `%LOCALAPPDATA%\Programs` in the Explorer address bar to get there).
3. Move `BatteryWatts.exe` into it and double-click it.
4. **"Windows protected your PC"**: the app is not code-signed (signing certificates are paid), so SmartScreen warns about it. Click **More info → Run anyway**. This only happens the first time.
5. The icon appears next to the clock. Double-click it and tick **Start with Windows** if you want it to start automatically.

> Don't run it from the Downloads folder if you enable *Start with Windows*: if you later delete or move the file, the automatic start will stop working. If you move it, just open it once from the new place; it updates the startup entry by itself.

## 3. Reading the icon

The icon shows two numbers, in watts, with one decimal (none from 100 W up, to keep the digits readable):

![Battery Watts in the taskbar](images/tray.png)

- **Green (top):** power going **into** the battery (here 30.9 W).
- **Red (bottom):** power being **used** (here 17.6 W).

(The decimal separator follows your Windows region settings: `6,3` or `6.3`.)

Hover the mouse over the icon to see the same numbers with units, what the red number is measuring, and the charge level:

```
In: 6,3 W | Out: 22,5 W (CPU only) | 99%
```

### What the red number means

This is the most important thing to understand:

| Situation | Red number | Accuracy |
|---|---|---|
| **On battery** (unplugged) | Power used by the **whole laptop** | Exact: it is what the battery reports |
| **Plugged in** | Power used by the **processor**, plus the **NVIDIA graphics card** if the laptop has one (tooltip: *CPU+GPU*) | The real total is higher: screen, SSD, Wi-Fi, USB devices, etc. are not included |

Windows simply has no reading of the whole laptop's consumption while the charger is connected, so the processor and the graphics card are the best available figures. While the NVIDIA card has nothing to do, it is switched off and counts as 0 W.

### Common situations

| You see | Meaning |
|---|---|
| Green `0,0` while plugged in | Battery is full (or charging is paused by the laptop's battery-care setting). The charger powers the laptop directly. |
| Green low (e.g. `3,0`) while plugged in | Battery is nearly full: charging slows down on purpose near 100%. |
| Green `0,0` and red high, unplugged | Normal: running on battery. |
| Red `--` while plugged in | Your processor doesn't expose a power meter to Windows (common on AMD and ARM laptops). Unplug to see the whole-laptop number. |
| Both `--` in gray | No battery found. |
| `?` | Windows could not read the battery this time. It usually fixes itself on the next update. |

## 4. Settings

Open them by **double-clicking the icon**, or **right-click → Settings...**. Running `BatteryWatts.exe` again while it is already open also opens the settings.

<img src="images/settings-en.png" alt="Settings window" width="390">

| Option | What it does |
|---|---|
| **Language** | *Automatic* follows the Windows language. Or choose English, Português or Español. The window switches language as soon as you pick one. |
| **Update every** | 1, 2 (default), 5 or 10 seconds. Shorter is more responsive; the app is light either way. |
| **Start with Windows** | Starts the app when you sign in. No admin rights needed. |
| **Always show the icon on the taskbar** | *(Windows 11 only, on by default)* Keeps the icon next to the clock instead of hidden behind the **^** arrow. |

Click **Save** to apply. Settings are kept in `%APPDATA%\BatteryWatts\settings.ini`.

## 5. Everyday tips

- **Is my charger fast enough?** Unplug, note the red number (whole-laptop use). Plug in with the laptop well below 80%: the green number is what reaches the battery. If green is near zero while the laptop is busy, the charger is too weak for that workload.
- **What is draining my battery?** Unplug and watch the red number while you open and close apps. Lower screen brightness and close heavy browser tabs to see it drop.
- **Battery stuck at 80%?** Many laptops have a "battery care / conservation mode" that stops charging early. Green shows `0,0` then; that is the laptop's choice, not a fault.

## 6. Troubleshooting

**I can't see the icon.**
- Windows 11: open Settings, make sure *Always show the icon on the taskbar* is ticked, and save. If it still hides, sign out and back in.
- Windows 10: click the **^** arrow next to the clock and drag the icon onto the taskbar.
- Make sure the app is running: look for *BatteryWatts* in Task Manager. If it isn't, start `BatteryWatts.exe` again.

**The numbers are always `0,0`.**
Some laptops don't report charge/discharge rates to Windows. Check by opening PowerShell and running:
```powershell
Get-CimInstance -Namespace root\wmi -ClassName BatteryStatus | Select ChargeRate, DischargeRate
```
If both are always `0`, the laptop's firmware doesn't provide them and Battery Watts can't show them.

**It doesn't start with Windows.**
Open Settings, untick and tick *Start with Windows* again, and save. Also check Task Manager → *Startup apps*: *BatteryWatts* must be *Enabled*.

**Windows Defender / antivirus blocked it.**
Unsigned, new programs are sometimes flagged. You can build the exe yourself from the source code (see the [technical documentation](TECHNICAL.md#build)) and compare.

## 7. Updating

1. Right-click the icon → **Exit**.
2. Replace `BatteryWatts.exe` with the new version in the same folder.
3. Start it again. Your settings are kept.

## 8. Uninstalling

1. Open Settings, untick **Start with Windows**, save.
2. Right-click the icon → **Exit**.
3. Delete `BatteryWatts.exe` and the folder `%APPDATA%\BatteryWatts`.

## 9. Privacy

Battery Watts does not connect to the internet, collect data or send anything anywhere. It only reads battery and processor power values from Windows and writes its own settings file.
