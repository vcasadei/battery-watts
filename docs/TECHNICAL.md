# Battery Watts — Technical Documentation

This document is for developers and curious users: how the app gets its numbers, how it is built and tested, what it costs to run, and where its limits are. For day-to-day use see the [User Guide](USER_GUIDE.md).

## Contents

1. [Overview](#1-overview)
2. [Project layout](#2-project-layout)
3. [Architecture](#3-architecture)
4. [Data sources](#4-data-sources)
5. [What the icon shows](#5-what-the-icon-shows)
6. [Windows integration](#6-windows-integration)
7. [Resource usage](#7-resource-usage)
8. [Build](#build)
9. [Tests](#9-tests)
10. [Continuous integration and releases](#10-continuous-integration-and-releases)
11. [Limitations and known issues](#11-limitations-and-known-issues)
12. [Adding a language](#12-adding-a-language)

## 1. Overview

| | |
|---|---|
| Language | C# 5 (the version supported by the compiler bundled with Windows) |
| Runtime | .NET Framework 4.x, preinstalled on Windows 10 and 11 |
| UI | Windows Forms: `NotifyIcon` + one settings dialog |
| Output | A single `BatteryWatts.exe` (~50 KB), no dependencies, runs as the current user |
| Network | None |

## 2. Project layout

```
battery-watts/
├─ src/
│  ├─ BatteryWatts.cs        the whole app
│  └─ app.manifest           asInvoker (no admin), DPI-aware, Windows 10/11
├─ tests/
│  └─ BatteryWatts.Tests.cs  self-contained test runner + tests
├─ assets/
│  ├─ BatteryWatts.ico       app icon (made by make-art.ps1)
│  ├─ logo.svg               the logo as a vector (README)
│  └─ make-art.ps1           draws the logo: icon, logo.png, social-preview.png, Store tiles
├─ packaging/
│  ├─ AppxManifest.xml       MSIX manifest for the Microsoft Store build
│  ├─ images/                Store tiles (made by make-art.ps1)
│  ├─ make-screenshots.ps1   draws the Store screenshots (1920x1080) into store\screenshots\
│  └─ store/                 Store listing texts (listing.md), settings-window captures, screenshots
├─ docs/                     user guides (EN / PT-BR) and this document
├─ .github/workflows/        CI: build, test, attach exe to releases
├─ build.ps1                 builds dist\BatteryWatts.exe
├─ test.ps1                  builds and runs the tests
├─ coverage.ps1              runs the tests under OpenCover, writes the coverage report and badge
└─ make-msix.ps1             packs dist\BatteryWatts.msix for the Microsoft Store
```

## 3. Architecture

All code is in `src/BatteryWatts.cs`. The classes are split so that **everything that decides what to show is pure logic** and can be unit-tested without a battery; only thin wrappers touch Windows.

| Class | Responsibility | Touches Windows? |
|---|---|---|
| `Program` | Entry point; `Run()` keeps a single instance and forwards a second launch to the running copy | Mutex, named event |
| `AppPaths` | Where settings, registry values and the exe path live; tests redirect them | No |
| `IPowerSource` / `SystemPowerSource` | What the tray reads (battery + CPU + GPU); tests pass a fake | Real one: yes |
| `TrayApp` | Owns the tray icon, timer and menu; wires everything together | Yes (UI) |
| `BatteryDriver` | Enumerates batteries and queries the battery driver (IOCTL) | Yes |
| `BatteryReading` | One battery's values; `FromDriver()` maps the driver's structures | No |
| `BatteryInfo` | `Combine()` turns readings into totals and %; `Read()` = driver + combine | `Read()` only |
| `CpuMeter` | Reads the RAPL energy counter; `Watts()` converts two samples to watts | Constructor/`Read()` only |
| `GpuMeter` | NVIDIA GPU power: asks `Nvml` only while Windows reports work on the GPU, else 0 W | PDH, registry |
| `Nvml` | Reads board power from the NVIDIA driver's `nvml.dll` | Yes |
| `TrayDisplay` | Decides the two numbers, their colors and the tooltip | No |
| `IconRenderer` | Draws the 32×32 two-line icon | GDI+ only |
| `Settings` | `settings.ini` parse/serialize; *Start with Windows* registry value | Load/Save/registry only |
| `TrayVisibility` | Windows 11 *always show on taskbar* flag | Registry |
| `Strings` | UI texts in English, Portuguese and Spanish | No |
| `SettingsForm` | The settings dialog | Yes (UI) |

### Update cycle

Every *N* seconds (default 2) a `System.Windows.Forms.Timer` fires on the UI thread:

```
BatteryInfo.Read()──┐
CpuMeter.Read()   ──┼─► TrayDisplay.Compose(...) ─► IconRenderer.Render(...) ─► NotifyIcon.Icon
GpuMeter.Read()   ──┘                            └─► NotifyIcon.Text (tooltip)
```

`GpuMeter.Read()` is called only while plugged in: on battery the red number is the battery's discharge rate, which already includes the GPU.

Any exception during a cycle is caught and the icon shows `?` until the next cycle; the app never crashes because of a bad reading.

### Single instance

`Program.Main` creates the mutex `Local\BatteryWattsTray`. If it already exists, the new process signals the event `Local\BatteryWattsShowSettings` and exits. The running copy waits on that event in a background thread and opens the settings window on the UI thread (`BeginInvoke`). Result: launching the exe again opens Settings instead of creating a second icon.

## 4. Data sources

### 4.1 Battery — Windows battery class driver (IOCTL)

`BatteryDriver` talks to the battery class driver directly, the documented way described in Microsoft's *Enumerating Battery Devices*:

1. `SetupDiGetClassDevs(GUID_DEVCLASS_BATTERY {72631E54-78A4-11D0-BCF7-00AA00B7B32A})` lists the battery device interfaces. Paths are cached and re-enumerated once a minute or after an error.
2. For each battery: `CreateFile` on the device path, then three `DeviceIoControl` calls:

| IOCTL | Returns | Used for |
|---|---|---|
| `IOCTL_BATTERY_QUERY_TAG` | battery tag | identifies the battery for the next calls |
| `IOCTL_BATTERY_QUERY_INFORMATION` (`BatteryInformation`) | `Capabilities`, `FullChargedCapacity` (mWh) | skip non-system batteries (e.g. a USB UPS); charge % |
| `IOCTL_BATTERY_QUERY_STATUS` | `PowerState` flags, `Capacity` (mWh), `Rate` (mW, signed) | plugged in / charging / discharging; green and red numbers; charge % |

`PowerState` flags: `BATTERY_POWER_ON_LINE` (0x1), `BATTERY_DISCHARGING` (0x2), `BATTERY_CHARGING` (0x4). `Rate` is positive while charging and negative while discharging.

These are the values the battery's ACPI firmware reports; WMI's `root\wmi\BatteryStatus` and `powercfg /batteryreport` are built on the same driver.

Rules, in `BatteryReading.FromDriver` and `BatteryInfo.Combine`:

- `Rate > 0` becomes the charge rate, `Rate < 0` the discharge rate (sign removed), `0` means no flow.
- A rate is used only when its flag is set (charge rate only while *charging*).
- "Unknown" markers are dropped: `BATTERY_UNKNOWN_RATE` (0x80000000), `BATTERY_UNKNOWN_CAPACITY` (0xFFFFFFFF), and in general anything outside `0 … 999,999`.
- Batteries with `BATTERY_CAPACITY_RELATIVE` report capacity in percent and a rate with no unit: only the percentage is used.
- Multiple batteries are summed. *Online* is true if any battery reports it.
- Charge % = remaining ÷ full, rounded and clamped to 0–100; unknown if full capacity is unknown.

**Why not WMI.** Earlier versions read `root\wmi\BatteryStatus` through `System.Management`. On the app's STA UI thread that leaked: first about 12 handles per update (a new searcher per update), and, even with a single reused searcher, about 3.8 KB of native memory per read, roughly 7 MB per hour or 160 MB per day at the default interval. The driver path allocates nothing that outlives a read, uses no COM and is several times cheaper. Regression tests guard against both leaks (see [Tests](#9-tests)).

### 4.2 CPU power — Windows *Energy Meter* (RAPL)

Windows exposes Intel's RAPL (Running Average Power Limit) energy counters as the performance-counter set **Energy Meter**. The app reads the CPU package instance:

```
\Energy Meter(rapl_package0_pkg)\Energy   cumulative energy, picowatt-hours
\Energy Meter(rapl_package0_pkg)\Time     timestamp, milliseconds
```

Power is computed from two consecutive samples:

```
W = (E₂ − E₁) × 3.6·10⁻⁹ J/pWh  ÷  ((T₂ − T₁) / 1000)
```

The counters are opened with `PdhAddEnglishCounter` (PDH API, via P/Invoke) so the English path works on every Windows display language (on a Portuguese Windows the same set is called *Medidor de Energia*). If the counter set does not exist (many AMD and all ARM machines), `CpuMeter` reports `null` and the red number shows `--` while plugged in.

`CpuMeter.Watts` returns `null` when time does not advance or the energy counter goes backwards (counter reset), so a glitch never produces a huge or negative value.

### 4.3 NVIDIA GPU power — NVML, only while the GPU is busy

Laptops with an NVIDIA GPU (Optimus) draw a lot more than the CPU package while gaming or rendering. The NVIDIA driver installs `nvml.dll` in `System32`; `Nvml` calls `nvmlInit_v2`, `nvmlDeviceGetCount_v2`, `nvmlDeviceGetHandleByIndex_v2` and `nvmlDeviceGetPowerUsage` (milliwatts, board power) and sums every NVIDIA GPU. No admin rights are needed.

**The catch: NVML wakes the GPU.** When the GPU has no work, the driver powers it down (D3). An NVML query powers it up again: measured on an RTX 3050 Laptop, each read of a sleeping GPU took ~750 ms and reported 5–7 W. Polling it every 2 seconds would keep the GPU from sleeping, waste battery and block the UI thread.

So `GpuMeter` first asks Windows whether the GPU is doing anything, through the `\GPU Engine(*)\Utilization Percentage` performance counters (the same data Task Manager shows; reading them never touches the GPU). Their instance names carry the adapter's LUID (`pid_1234_luid_0x00000000_0x00013BA4_phys_0_eng_0_engtype_3D`); the NVIDIA adapters' LUIDs come from `HKLM\SOFTWARE\Microsoft\DirectX\{adapter}` (`VendorId` = `0x10DE`, `AdapterLuid`).

| NVIDIA engines' utilization since the last update | GPU figure |
|---|---|
| above 0 % | NVML board power (the GPU is awake anyway, the read takes a few ms) |
| 0 % | **0 W**, NVML is not called |
| no NVIDIA adapter, no `nvml.dll` or no counter | `null`: the label stays *CPU only* |

Measured: with the GPU idle, `GpuMeter.Read()` takes 3–7 ms and never calls NVML, and the GPU stays in D3. NVML reads do not count as GPU engine work, so the meter cannot keep itself busy.

Details:

- NVML is initialised the first time the GPU is busy, never at startup, and the reading taken right after `nvmlInit` is discarded (one returned 749 W at idle).
- Readings above 500 W are dropped as bogus. A single failed or bogus reading repeats the previous good one; two in a row give `null` for that update.
- While the GPU winds down after work (a few seconds at 0 % utilization) it is counted as 0 W, so the figure can be slightly low right after a game closes.
- Only NVIDIA is supported. AMD (ADL) and Intel Arc have no equivalent standard API wired in; Intel and AMD **integrated** graphics are inside the CPU package and already counted by RAPL.

### 4.4 Why there is no whole-system number on AC power

While the charger is connected, the battery reports only what flows **into** it. The power that goes from the charger straight to the system is not measured by anything Windows exposes in a standard way (USB-C PD controllers and embedded controllers keep it to themselves). The CPU package power (plus the NVIDIA GPU's, when there is one) is the best available figure, which is why the UI labels it *CPU only* or *CPU+GPU*. Screen, SSD, Wi-Fi, chipset and USB devices are not included.

## 5. What the icon shows

Decided by `TrayDisplay.Compose`:

| State | Top (green) | Bottom (red) | Tooltip label |
|---|---|---|---|
| No battery | `--` (gray) | `--` (gray) | *No battery found* |
| On battery, discharge > 0 | charge rate (0.0) | **battery discharge rate** | *whole PC* |
| Plugged in, CPU meter and NVIDIA GPU | charge rate | **CPU package + GPU power** (GPU 0 W while idle) | *CPU+GPU* |
| Plugged in, CPU meter, no NVIDIA GPU | charge rate | **CPU package power** | *CPU only* |
| Plugged in, no CPU meter | charge rate | `--` | *measuring* |
| Exception while reading | `?` | `?` | *Could not read the battery* |

Numbers use one decimal (none from 100 W up, so three digits stay readable in the icon) and the user's Windows number format (`6,3` in pt-BR, `6.3` in en-US). The tooltip is truncated to 63 characters, the `NotifyIcon.Text` limit on .NET Framework (longer text throws).

### Icon rendering

`IconRenderer.Render` draws on a 32×32 ARGB bitmap: the top number in a 32×16 band and the bottom number in the next 32×16 band, Segoe UI Bold, starting at 17 px and shrinking until the text is at most 31 px wide. Windows scales the bitmap to the tray size (16 px at 100%, 24 px at 150%, 32 px at 200%).

The bitmap becomes an `HICON` via `Bitmap.GetHicon()`. Each update creates a new icon, assigns it to the `NotifyIcon`, then destroys the previous one with `DestroyIcon`, so GDI object count stays constant (verified: 15 GDI objects for the life of the process).

## 6. Windows integration

| Feature | Where | Notes |
|---|---|---|
| Settings | `%APPDATA%\BatteryWatts\settings.ini` | `language=auto\|en\|pt\|es`, `interval=1..60`, `alwaysshow=0\|1`. Unknown keys and invalid values are ignored. |
| Start with Windows | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `BatteryWatts` | Quoted exe path. Rewritten at every start so moving the exe keeps it working. |
| Start with Windows (Store build) | `StartupTask` `BatteryWattsStartup`, declared in `packaging/AppxManifest.xml` | Inside an MSIX package Windows ignores `HKCU\...\Run`, so `PackagedStartup` uses the WinRT `StartupTask` instead (packaged is detected with `GetCurrentPackageFullName`). Off by default. If the user disabled it in Task Manager, Windows does not let the app turn it back on, so the *Startup apps* settings page is opened instead. |
| Always show on taskbar | `HKCU\Control Panel\NotifyIconSettings\<id>\IsPromoted` (DWORD) | **Windows 11 only, undocumented.** Windows creates the `<id>` key the first time the icon is shown, so the app retries every 2 s for up to a minute. The entry is matched by `ExecutablePath`, which may use a known-folder GUID prefix, so matching is by file name. Hidden in the settings dialog when the key does not exist (Windows 10). |
| Always show on taskbar (Store build) | — | Not possible from inside an MSIX package: Windows sends the package's HKCU writes to a private copy of the registry (`SystemAppData\Helium\User.dat`) that Explorer never reads, and the capability that turns this off (`unvirtualizedResources`) is not for Store apps. The settings dialog shows a link to `ms-settings:taskbar` instead of the checkbox, where the user turns the icon on under *Other system tray icons*. |
| Manifest | `src/app.manifest` | `asInvoker` (never asks for admin), system DPI aware, Windows 10/11 compatibility GUID. |

No admin rights are needed for anything. Nothing is written outside the current user's profile and `HKCU`.

## 7. Resource usage

Measured on the development laptop (Intel Core 7 240H, 16 logical processors, Windows 11, default 2-second interval), sampling the running process every minute for 10 minutes:

| Metric | Value |
|---|---|
| CPU, average | **0.010 %** of the machine (0.17 % of one core) |
| CPU time per update | **~3.3 ms** |
| Memory, working set | **~44 MB** (~55 MB after the tray menu has been opened once) |
| Memory, private bytes | **~31 MB** (~35 MB after the tray menu has been opened once) |
| Handles | **~290, stable** (~340 after the menu) |
| Threads | 5–10 |
| GDI / USER objects | 15 / 14, stable (30 / 25 after the menu) |

Opening the right-click menu for the first time is a one-time step up: Windows Forms creates the menu's window and keeps it for reuse. The numbers stay flat afterwards.

Most of the memory is the .NET Framework runtime and Windows Forms, which are loaded by any .NET Framework UI app; the app's own data is a few kilobytes. Windows shares much of the runtime's working set between processes. Private bytes may creep up by a few hundred KB between garbage collections; the memory test (section 9) forces collections and shows no growth over a simulated hour.

History: the first version (a WMI searcher per update) grew by ~12 handles per update and used ~13.5 ms of CPU per update; the second (one reused WMI searcher) fixed handles but still grew by ~0.3 MB of private memory per minute. The current driver-based reader is flat; see [4.1](#41-battery--windows-battery-class-driver-ioctl).

To measure it yourself, sample `Get-Process BatteryWatts` over a few minutes and compare `TotalProcessorTime`, `WorkingSet64` and `HandleCount`.

## Build

Requirements: Windows 10 or 11. Nothing to install: the build uses `csc.exe` from `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\`.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Output: `dist\BatteryWatts.exe`.

`build.ps1`:
1. Runs `assets\make-art.ps1` if `assets\BatteryWatts.ico` is missing. That script draws the logo (green tile, white battery, bolt) with System.Drawing and writes the icon (16 to 64 px as 32-bit BMP entries, 256 px as PNG), `docs\images\logo.png` and `docs\images\social-preview.png`. `assets\logo.svg` is the same drawing as a vector; change both together.
2. Compiles `src\BatteryWatts.cs` with `/target:winexe /optimize+ /codepage:65001`, the icon and the manifest, referencing `System`, `System.Drawing` and `System.Windows.Forms`.

`build.ps1` also references `Windows.Foundation.winmd` and `Windows.ApplicationModel.winmd` from `%WINDIR%\System32\WinMetadata` and the `System.Runtime` facade from the .NET Framework GAC, for the `StartupTask` API of the Store build. Those types are only touched in non-inlined methods of `PackagedStartup`, so the plain exe never loads them.

Because the compiler is the C# 5 one, avoid newer syntax: no string interpolation (`$"..."`), `?.`, `nameof`, expression-bodied members, `out var` or auto-property initializers.

### Microsoft Store package (MSIX)

```powershell
powershell -ExecutionPolicy Bypass -File .\make-msix.ps1
```

Output: `dist\BatteryWatts.msix` (unpacked layout in `dist\msix\`). The script builds the exe, copies it with `packaging\images\` and `packaging\AppxManifest.xml` (with `$VERSION$` replaced by the exe's file version, whose 4th part must be 0), then runs `makeappx pack`. `makeappx.exe` comes from an installed Windows SDK or, if there is none, from the `Microsoft.Windows.SDK.BuildTools` NuGet package, downloaded once into `tools\`.

The package is not signed: the Store signs it with Microsoft's certificate during certification. The manifest's `Identity` `Name` and `Publisher` and the `PublisherDisplayName` must be the ones Partner Center shows under *Product identity*. To try the packaged app locally, turn on Developer Mode and run `Add-AppxPackage -Register dist\msix\AppxManifest.xml`.

## 9. Tests

```powershell
powershell -ExecutionPolicy Bypass -File .\test.ps1             # all tests
powershell -ExecutionPolicy Bypass -File .\test.ps1 -UnitOnly   # pure logic only
```

`test.ps1` builds the app, compiles `tests\BatteryWatts.Tests.cs` against `dist\BatteryWatts.exe` and runs it. The app exposes its internals to the test assembly with `[InternalsVisibleTo("BatteryWatts.Tests")]`. There is no NuGet or test-framework dependency: the runner discovers `[Test]` methods by reflection, prints `PASS` / `FAIL` / `SKIP` per test and returns a non-zero exit code on failure.

The runner's main thread is **STA**, like the app's UI thread. This matters: the WMI handle leak only reproduces on STA threads.

| Group | What it covers |
|---|---|
| `CpuMeterTests` | pWh/ms → W conversion, a real measured sample, zero energy, time not advancing, counter reset |
| `GpuMeterTests` | LUID → counter instance name, instance matching, NVML mW → W and dropping bogus values |
| `BatteryTests` | driver mapping (signed rate, unknown markers, relative capacity), mW → W, flags gating rates, two batteries, % rounding and clamping |
| `TrayDisplayTests` | every row of the table in [section 5](#5-what-the-icon-shows), culture decimal separator, tooltip ≤ 63 chars in every language |
| `StringsTests` | language resolution (explicit / automatic / fallback), every text present in every language |
| `SettingsTests` | defaults, valid and invalid values, whitespace/case/junk lines, round trip |
| `TrayVisibilityTests` | registry entry matching: exact path, known-folder GUID path, other programs |
| `IconRendererTests` | 32×32 size, green on top and red below, transparent background, long numbers get a smaller font that fits |
| `SettingsStorageTests`, `TrayVisibilityRegistryTests` | settings file load/save/locked file; *Start with Windows* value; refresh after moving the exe; Windows 11 tray entries; registry access denied |
| `CpuMeterPlumbingTests`, `BatteryDriverTests` | PDH with stand-in counters; device enumeration; non-battery devices; caching and re-enumeration after errors |
| `GpuMeterPlumbingTests` | NVIDIA LUIDs from a test DirectX registry key; busy adapter reads NVML, idle adapter reads 0 W without calling it; one failed NVML reading repeats the last; unavailable without adapter, `nvml.dll` or counter |
| `ProgramTests`, `TrayAppTests`, `SettingsFormTests` | single instance and second launch; tray startup, readings, error state, applying/saving settings (also when saving fails), settings window OK/Cancel, taskbar visibility retries, exit; settings window labels, language switch, list widths, *Save* |
| `IntegrationTests` *(hardware)* | real battery values are sane, real CPU meter is sane, real NVIDIA GPU reading is sane, **no handle leak over 300 battery reads**, **no GDI leak over 500 icons**, **no memory growth over one simulated hour of updates** |

Integration tests are skipped automatically when the hardware is missing (no battery, no RAPL counter, no NVIDIA GPU), and with `-UnitOnly`.

How the leak tests were validated:

- **Handles**: with the old per-update WMI searcher temporarily put back, the test failed with *handles grew by 1803 over 300 reads*.
- **Memory**: it caught the WMI reader's native leak (~3.8 KB per read) that the handle test could not see. It runs a one-hour warm-up before measuring, because the first round always grows by a few MB while the native heap and GDI+ caches settle (measured 3.3 MB, then 52 KB, then 0 in three consecutive rounds); a real leak keeps growing every round.

### Coverage

```powershell
powershell -ExecutionPolicy Bypass -File .\coverage.ps1             # all tests
powershell -ExecutionPolicy Bypass -File .\coverage.ps1 -UnitOnly   # what CI measures
```

`coverage.ps1` downloads [OpenCover](https://github.com/OpenCover/opencover) 4.7.1221 from nuget.org into `tools\` the first time (no install, no admin: the profiler is registered for the current user only while the tests run), runs the tests under it and writes `dist\coverage.xml` and `dist\coverage.json` (a shields.io endpoint file). On every push to `main`, CI writes `coverage.json` to the `badges` branch (a branch holding only that file) and the README badge reads it from there, so the badge shows the coverage of `main`, measured without hardware.

Measured coverage, unit tests only (what CI measures, no battery):

| Class | Lines | Branches |
|---|---|---|
| `Program`, `AppPaths`, `SettingsForm`, `TrayDisplay`, `IconRenderer`, `TrayVisibility`, `CpuMeter`, `BatteryInfo`, `BatteryReading`, `Strings`, `SystemPowerSource` | 100 % | 86–100 % |
| `Settings` | 98 % | 100 % |
| `BatteryDriver` | 96 % | 79 % |
| `TrayApp` | 96 % | 82 % |
| `GpuMeter` | 91 % | 88 % |
| `Nvml` | 44 % | 82 % |
| **Total** | **96.1 %** (546 / 568) | **91 %** |

Measured on the development laptop, which has an NVIDIA driver: `Nvml`'s "no driver" branches only run on machines without one (such as CI), and its success path only on machines with one. `GpuMeter`'s uncovered lines are PDH error returns.

How the code that touches Windows is covered without touching the real system:

- **Settings file and registry**: `AppPaths` points at a temp folder and at `HKCU\Software\BatteryWatts.Tests\<guid>`; both are deleted after each test. A test denies write access on a test key to prove registry errors never reach the UI.
- **Settings window**: the real `SettingsForm` is shown off-screen; tests change the lists and check boxes and click *Save*.
- **Tray app**: built with a fake `IPowerSource`, a unique event name and a short retry interval; `ShowDialog` is replaced by a delegate so tests drive the settings window without a modal loop. A second launch is simulated by signalling the event.
- **CPU meter**: the PDH plumbing runs against two counters every Windows has (`\System\Context Switches/sec`, `\System\System Calls/sec`) in place of RAPL.
- **GPU meter**: `\Processor(*)\% Processor Time` stands in for `\GPU Engine(*)`: the test busy-waits so `_Total` is above zero, and NVML is a fake delegate; the DirectX registry lookup runs on the test registry key.
- **Battery driver**: enumeration runs against the disk device class, which every machine has; reading a disk fails cleanly at the battery-tag step; caching and error handling run with fake enumerate/read delegates.

**Excluded from the metric** (`[ExcludeFromCodeCoverage]`, 4 methods):

- `Program.Main`: three lines that call `Run()`, which is tested.
- `BatteryDriver.QueryBattery`: the IOCTLs after the battery tag. Only a real battery returns a tag, so this cannot run on CI; it is exercised by the hardware integration tests, and the mapping it ends with (`BatteryReading.FromDriver`) is unit-tested.
- `Nvml.Init` and `Nvml.Sum`: the NVML calls, which need an NVIDIA GPU. Exercised by `Real_nvidia_gpu_gives_sane_watts`; the value check they use (`Nvml.Watts`) is unit-tested.

The tray tests show real notification icons for a moment while they run.

## 10. Continuous integration and releases

`.github/workflows/build.yml` runs on every push to `main`, every pull request and every `v*` tag, on `windows-latest`:

1. `coverage.ps1 -UnitOnly`: builds, runs the unit tests under OpenCover (GitHub's machines have no battery).
2. `make-msix.ps1 -NoBuild`: packs `BatteryWatts.msix` for the Microsoft Store.
3. Uploads `BatteryWatts.exe`, `BatteryWatts.msix` and the coverage report as build artifacts.
4. On a push to `main`, force-pushes `coverage.json` to the `badges` branch for the README badge.
5. On a `v*` tag, creates/updates the GitHub Release for that tag and attaches the exe and `coverage.json`, with release notes generated from the commits.

To publish a version: update `AssemblyVersion` / `AssemblyFileVersion` in `src/BatteryWatts.cs`, commit, then `git tag v1.0.0` and `git push origin v1.0.0`. For the Store, download `BatteryWatts.msix` from that run's artifacts and upload it in a new Partner Center submission.

## 11. Limitations and known issues

- **Windows only.** The battery IOCTLs, PDH and `NotifyIcon` are Windows APIs.
- **CPU (+ NVIDIA GPU) figure on AC power**, see [4.4](#44-why-there-is-no-whole-system-number-on-ac-power). AMD and Intel Arc dedicated GPUs are not counted; see [4.3](#43-nvidia-gpu-power--nvml-only-while-the-gpu-is-busy).
- **RAPL availability**: present on most Intel laptops; often missing on AMD; absent on ARM.
- **Firmware quality**: some laptops report `ChargeRate`/`DischargeRate` as 0 or update them only every 10–30 seconds. The app shows what Windows reports.
- **`IsPromoted`** is undocumented and could change in a future Windows 11 update. If it stops working, the icon simply goes back to the overflow menu.
- **Not code-signed**: SmartScreen warns on first run.
- **Tray icon size**: two numbers in 16–24 px are small by nature; units appear only in the tooltip.

## 12. Adding a language

1. In `Strings`, add the code to `Codes` and its native name to `NativeNames` (same position).
2. Add a `case` in `Strings.For` filling **every** field. `StringsTests.Every_language_has_every_text` fails if one is missing.
3. If Windows should pick it automatically, add the two-letter code to `Strings.Resolve`.
4. Run `test.ps1`. `TrayDisplayTests.Tooltip_never_exceeds_the_windows_limit` checks the new texts fit in the tooltip.
