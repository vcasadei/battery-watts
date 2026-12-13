# Battery Watts

A tiny Windows tray app that shows, live, **how many watts are going into your laptop battery** and **how many watts are being used**.

![Battery Watts in the Windows 11 taskbar: 30,9 W going into the battery (green) and 17,6 W used by the CPU (red)](docs/images/tray.png)

Green (top): watts charging the battery. Red (bottom): watts being used.

Hover the icon for details (`In: 6.3 W | Out: 22.5 W (CPU only) | 99%`). Double-click it to open **Settings**: language, update interval, start with Windows, always show on the taskbar.

<img src="docs/images/settings-en.png" alt="Settings window" width="390">

- A single ~50 KB `.exe`: no installer, no dependencies, no admin rights.
- Very light: about 0.01% CPU and 45 MB of RAM, mostly the .NET runtime ([details](docs/TECHNICAL.md#7-resource-usage)).
- No internet access, no data collection.
- English, Português, Español.

## What the numbers mean

| | Green (top) | Red (bottom) |
|---|---|---|
| **On battery** | 0.0 | Whole-laptop power draw, reported by the battery. Exact. |
| **Plugged in** | Power going into the battery | **CPU power only.** Windows has no whole-laptop reading while plugged in, so the real total is higher. |

## Install

1. Download `BatteryWatts.exe` from [Releases](../../releases).
2. Put it in a permanent folder (e.g. `%LOCALAPPDATA%\Programs\BatteryWatts\`) and run it.
3. Double-click the tray icon and tick **Start with Windows** if you like.

The exe is not code-signed, so SmartScreen may show *"Windows protected your PC"*: click **More info → Run anyway**.

## Requirements

Windows 10 or 11 on a laptop. Battery numbers depend on the laptop reporting them to Windows (most do); the CPU number while plugged in needs an Intel-style RAPL energy meter (most Intel laptops; many AMD and all ARM laptops don't have it). See [Compatibility](docs/TECHNICAL.md#11-limitations-and-known-issues).

## Documentation

- [User Guide](docs/USER_GUIDE.md): installing, reading the icon, settings, tips, troubleshooting
- [Guia do usuário (Português)](docs/GUIA_DO_USUARIO.md)
- [Technical documentation](docs/TECHNICAL.md): architecture, data sources, resource usage, build, tests

## Build and test

Only Windows is needed: the build uses the C# compiler that ships with .NET Framework 4.x.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1   # -> dist\BatteryWatts.exe
powershell -ExecutionPolicy Bypass -File .\test.ps1    # build + run the tests
```

---

## Português

App para a bandeja do Windows que mostra em tempo real **quantos watts estão entrando na bateria** (verde, em cima) e **quantos estão sendo gastos** (vermelho, embaixo). Na bateria, o vermelho é o consumo do laptop inteiro; na tomada, é **só o processador**.

Baixe o `BatteryWatts.exe` em [Releases](../../releases), coloque numa pasta fixa e execute. Dê dois cliques no ícone para abrir as configurações. Manual completo: [Guia do usuário](docs/GUIA_DO_USUARIO.md).

## License

[MIT](LICENSE)
