// Battery Watts - MIT License
// A Windows tray icon that shows how many watts are going into the battery (green, top)
// and how many watts are being used (red, bottom).
//
//   On battery : red = whole-system draw, reported by the battery itself (exact).
//   On AC power: red = CPU package power (RAPL / Windows "Energy Meter") plus the NVIDIA GPU's
//                power (NVML), because Windows has no whole-system power reading while plugged in.
//
// Builds with the C# compiler that ships with Windows (.NET Framework 4.x): see build.ps1.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Battery Watts")]
[assembly: AssemblyDescription("Shows battery charge and power draw in watts in the Windows tray")]
[assembly: AssemblyProduct("Battery Watts")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Vitor Casadei - MIT License")]
[assembly: AssemblyVersion("1.0.7.0")]
[assembly: AssemblyFileVersion("1.0.7.0")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("BatteryWatts.Tests")]

namespace BatteryWatts
{
    static class Program
    {
        public const string MutexName = "Local\\BatteryWattsTray";
        public const string ShowSettingsEvent = "Local\\BatteryWattsShowSettings";

        // Entry point only: its body is Run(), which is tested.
        [STAThread, ExcludeFromCodeCoverage]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Run(MutexName, ShowSettingsEvent, delegate { return new TrayApp(); });
        }

        // Single instance: if another copy already holds the mutex, ask it to open its settings
        // window and return false. Otherwise run the app's message loop and return true.
        internal static bool Run(string mutexName, string eventName, Func<ApplicationContext> createApp)
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew)
                {
                    SignalRunningInstance(eventName);
                    return false;
                }
                Application.Run(createApp());
                return true;
            }
        }

        internal static bool SignalRunningInstance(string eventName)
        {
            EventWaitHandle ev;
            if (!EventWaitHandle.TryOpenExisting(eventName, out ev)) return false;
            ev.Set();
            ev.Dispose();
            return true;
        }
    }

    // ------------------------------------------------- where the app reads/writes
    // Defaults are the real locations; tests point them at a temp folder and a test registry key.
    static class AppPaths
    {
        internal static string SettingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BatteryWatts");
        internal static RegistryKey UserHive = Registry.CurrentUser;
        internal static string ExePath = Application.ExecutablePath;
        // True when installed from the Microsoft Store (MSIX); tests always run unpackaged.
        internal static bool Packaged = PackagedStartup.IsPackaged();
    }

    // ------------------------------------- start with Windows, MSIX (Store) build
    // Inside an MSIX package, writes to HKCU\...\Run are virtualized and Windows ignores them, so the
    // packaged app uses the StartupTask declared in packaging\AppxManifest.xml instead. The WinRT
    // types live in methods of their own (never inlined), so the plain exe never loads them.
    static class PackagedStartup
    {
        internal const string TaskId = "BatteryWattsStartup";
        const int AppModelErrorNoPackage = 15700;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetCurrentPackageFullName(ref int length, System.Text.StringBuilder name);

        public static bool IsPackaged()
        {
            try { int len = 0; return GetCurrentPackageFullName(ref len, null) != AppModelErrorNoPackage; }
            catch (EntryPointNotFoundException) { return false; }   // Windows 7
        }

        // A WinRT failure (missing task, policy) never reaches the UI: it reads as "off".
        [ExcludeFromCodeCoverage]
        public static bool Get()
        {
            try { return GetState(); }
            catch (Exception) { return false; }
        }

        [ExcludeFromCodeCoverage]
        public static void Set(bool on)
        {
            try { SetState(on); }
            catch (Exception) { }
        }

        [ExcludeFromCodeCoverage]
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static bool GetState()
        {
            Windows.ApplicationModel.StartupTaskState s = Task().State;
            return s == Windows.ApplicationModel.StartupTaskState.Enabled || s == Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }

        // Turning it on after the user disabled it in Task Manager / Settings is not allowed by
        // Windows: the Startup apps settings page is opened so the user can turn it back on there.
        [ExcludeFromCodeCoverage]
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void SetState(bool on)
        {
            Windows.ApplicationModel.StartupTask t = Task();
            if (!on) { t.Disable(); return; }
            if (t.State == Windows.ApplicationModel.StartupTaskState.DisabledByUser)
            {
                System.Diagnostics.Process.Start("ms-settings:startupapps");
                return;
            }
            Wait(t.RequestEnableAsync());
        }

        [ExcludeFromCodeCoverage]
        static Windows.ApplicationModel.StartupTask Task()
        {
            return Wait(Windows.ApplicationModel.StartupTask.GetAsync(TaskId));
        }

        // Blocks on a WinRT async call (they finish in milliseconds here) without the
        // System.Runtime.WindowsRuntime awaiter, which csc 4.x cannot use.
        [ExcludeFromCodeCoverage]
        static T Wait<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            while (op.Status == Windows.Foundation.AsyncStatus.Started) Thread.Sleep(5);
            return op.GetResults();
        }
    }

    // ------------------------------------------------------------------ texts
    class Strings
    {
        public string Settings, Exit, In, Out, Whole, Cpu, CpuGpu, Measuring, NoBattery, Error;
        public string SettingsTitle, Language, Automatic, StartWithWindows, AlwaysShow, ShowOnTaskbar, UpdateEvery, Seconds, Save, Cancel, Info;

        public static readonly string[] Codes = { "auto", "en", "pt", "es" };
        public static readonly string[] NativeNames = { null, "English", "Português", "Español" };

        public static string Resolve(string code)
        {
            return Resolve(code, CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        }

        // code: a value from Codes; windowsLanguage: two-letter ISO code of the Windows UI language.
        public static string Resolve(string code, string windowsLanguage)
        {
            if (code == "en" || code == "pt" || code == "es") return code;
            return (windowsLanguage == "pt" || windowsLanguage == "es") ? windowsLanguage : "en";
        }

        public static Strings For(string code)
        {
            switch (Resolve(code))
            {
                case "pt": return new Strings {
                    Settings = "Configurações...", Exit = "Sair",
                    In = "Entrando", Out = "Gastando", Whole = "PC inteiro", Cpu = "só CPU", CpuGpu = "CPU+GPU", Measuring = "medindo",
                    NoBattery = "Nenhuma bateria encontrada", Error = "Erro ao ler a bateria",
                    SettingsTitle = "Battery Watts - Configurações", Language = "Idioma:", Automatic = "Automático (Windows)",
                    StartWithWindows = "Iniciar com o Windows", AlwaysShow = "Sempre mostrar o ícone na barra de tarefas", ShowOnTaskbar = "Mostrar o ícone na barra de tarefas...", UpdateEvery = "Atualizar a cada:", Seconds = "{0} s",
                    Save = "Salvar", Cancel = "Cancelar",
                    Info = "Verde (em cima): watts entrando na bateria.\nVermelho (embaixo): watts sendo gastos. Na bateria é o PC inteiro; na tomada é o processador mais a placa de vídeo NVIDIA, se houver." };
                case "es": return new Strings {
                    Settings = "Configuración...", Exit = "Salir",
                    In = "Entrando", Out = "Consumo", Whole = "todo el PC", Cpu = "solo CPU", CpuGpu = "CPU+GPU", Measuring = "midiendo",
                    NoBattery = "No se encontró batería", Error = "Error al leer la batería",
                    SettingsTitle = "Battery Watts - Configuración", Language = "Idioma:", Automatic = "Automático (Windows)",
                    StartWithWindows = "Iniciar con Windows", AlwaysShow = "Mostrar siempre el icono en la barra de tareas", ShowOnTaskbar = "Mostrar el icono en la barra de tareas...", UpdateEvery = "Actualizar cada:", Seconds = "{0} s",
                    Save = "Guardar", Cancel = "Cancelar",
                    Info = "Verde (arriba): vatios que entran en la batería.\nRojo (abajo): vatios consumidos. Con batería es todo el PC; enchufado es el procesador más la tarjeta gráfica NVIDIA, si la hay." };
                default: return new Strings {
                    Settings = "Settings...", Exit = "Exit",
                    In = "In", Out = "Out", Whole = "whole PC", Cpu = "CPU only", CpuGpu = "CPU+GPU", Measuring = "measuring",
                    NoBattery = "No battery found", Error = "Could not read the battery",
                    SettingsTitle = "Battery Watts - Settings", Language = "Language:", Automatic = "Automatic (Windows)",
                    StartWithWindows = "Start with Windows", AlwaysShow = "Always show the icon on the taskbar", ShowOnTaskbar = "Show the icon on the taskbar...", UpdateEvery = "Update every:", Seconds = "{0} s",
                    Save = "Save", Cancel = "Cancel",
                    Info = "Green (top): watts going into the battery.\nRed (bottom): watts being used. On battery it is the whole PC; plugged in it is the CPU plus the NVIDIA graphics card, if there is one." };
            }
        }
    }

    // --------------------------------------------------------------- settings
    class Settings
    {
        public string Language = "auto";
        public int IntervalSeconds = 2;
        public bool AlwaysShow = true;
        public static readonly int[] Intervals = { 1, 2, 5, 10 };

        internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string RunValue = "BatteryWatts";

        internal static string FilePath { get { return Path.Combine(AppPaths.SettingsDir, "settings.ini"); } }

        // A missing or unreadable file gives the defaults: the app must always start.
        public static Settings Load()
        {
            try { if (File.Exists(FilePath)) return Parse(File.ReadAllLines(FilePath)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return new Settings();
        }

        public void Save()
        {
            Directory.CreateDirectory(AppPaths.SettingsDir);
            File.WriteAllLines(FilePath, ToLines());
        }

        // settings.ini format: one key=value per line. Unknown keys and invalid values are ignored
        // (the default is kept), so an old or hand-edited file never stops the app from starting.
        public static Settings Parse(IEnumerable<string> lines)
        {
            Settings s = new Settings();
            foreach (string line in lines)
            {
                if (line == null) continue;
                int i = line.IndexOf('=');
                if (i < 0) continue;
                string k = line.Substring(0, i).Trim().ToLowerInvariant(), v = line.Substring(i + 1).Trim();
                int n;
                if (k == "language" && Array.IndexOf(Strings.Codes, v) >= 0) s.Language = v;
                else if (k == "interval" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 1 && n <= 60) s.IntervalSeconds = n;
                else if (k == "alwaysshow") s.AlwaysShow = v != "0";
            }
            return s;
        }

        public string[] ToLines()
        {
            return new[] {
                "language=" + Language,
                "interval=" + IntervalSeconds.ToString(CultureInfo.InvariantCulture),
                "alwaysshow=" + (AlwaysShow ? "1" : "0") };
        }

        public static bool StartWithWindows
        {
            get
            {
                if (AppPaths.Packaged) return PackagedStartup.Get();
                using (RegistryKey k = AppPaths.UserHive.OpenSubKey(RunKey))
                    return k != null && k.GetValue(RunValue) != null;
            }
            set
            {
                if (AppPaths.Packaged) { PackagedStartup.Set(value); return; }
                using (RegistryKey k = AppPaths.UserHive.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(RunValue, "\"" + AppPaths.ExePath + "\"");
                    else k.DeleteValue(RunValue, false);
                }
            }
        }

        // Keeps the startup entry pointing at this exe if the user moved it (a packaged app can't move).
        public static void RefreshStartupPath()
        {
            if (!AppPaths.Packaged && StartWithWindows) StartWithWindows = true;
        }
    }

    // ---------------------------------------------- tray icon always visible
    // Windows 11 keeps one entry per tray icon in HKCU\Control Panel\NotifyIconSettings;
    // IsPromoted = 1 shows the icon on the taskbar instead of the ^ overflow menu.
    // Windows creates the entry the first time the icon appears, so callers retry until it exists.
    static class TrayVisibility
    {
        internal const string Root = @"Control Panel\NotifyIconSettings";

        // Not in the Store (MSIX) build: Windows sends a packaged app's HKCU writes to a private
        // copy of the registry, which Explorer never reads. That build links to the taskbar
        // settings page instead (SettingsForm.lnkTaskbar).
        public static bool Supported
        {
            get
            {
                if (AppPaths.Packaged) return false;
                using (RegistryKey k = AppPaths.UserHive.OpenSubKey(Root)) return k != null;
            }
        }

        // Returns true if this app's entry was found (and updated if needed).
        public static bool Apply(bool show)
        {
            if (AppPaths.Packaged) return false;
            using (RegistryKey root = AppPaths.UserHive.OpenSubKey(Root))
            {
                if (root == null) return false;
                bool found = false;
                foreach (string name in root.GetSubKeyNames())
                    using (RegistryKey k = root.OpenSubKey(name, true))
                    {
                        if (!IsEntryFor(k.GetValue("ExecutablePath") as string, AppPaths.ExePath)) continue;
                        found = true;
                        object cur = k.GetValue("IsPromoted");
                        int want = show ? 1 : 0;
                        if (!(cur is int) || (int)cur != want) k.SetValue("IsPromoted", want, RegistryValueKind.DWord);
                    }
                return found;
            }
        }

        // Never lets a registry problem reach the UI: the icon just stays where Windows put it.
        // (Access denied surfaces as SecurityException or UnauthorizedAccessException, a key being
        // deleted by Explorer as IOException: all mean "leave it", so they are handled alike.)
        public static bool TryApply(bool show)
        {
            try { return Apply(show); }
            catch (Exception) { return false; }
        }

        // Windows may store the path with a known-folder GUID prefix
        // (e.g. "{GUID}\BatteryWatts\BatteryWatts.exe"), so match on the file name.
        public static bool IsEntryFor(string registryPath, string exePath)
        {
            if (string.IsNullOrEmpty(registryPath) || string.IsNullOrEmpty(exePath)) return false;
            string exeName = Path.GetFileName(exePath);
            return string.Equals(registryPath, exePath, StringComparison.OrdinalIgnoreCase)
                || registryPath.EndsWith("\\" + exeName, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ----------------------------------------------------------------- native
    static class Native
    {
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);

        [StructLayout(LayoutKind.Sequential)]
        public struct PDH_RAW_COUNTER { public uint CStatus; public uint TsLow; public uint TsHigh; public long FirstValue; public long SecondValue; public uint MultiCount; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern int PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")] public static extern int PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] public static extern int PdhGetRawCounterValue(IntPtr counter, out uint type, out PDH_RAW_COUNTER value);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] public static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr itemBuffer);
        public const uint PDH_FMT_DOUBLE = 0x200, PDH_FMT_NOCAP100 = 0x8000;
        public const int PDH_MORE_DATA = unchecked((int)0x800007D2);
    }

    // ------------------------------------------------- CPU power (RAPL meter)
    class CpuMeter
    {
        internal const string EnergyCounter = @"\Energy Meter(rapl_package0_pkg)\Energy";
        internal const string TimeCounter = @"\Energy Meter(rapl_package0_pkg)\Time";

        readonly IntPtr query, energy, time;
        readonly bool available;
        long prevE = -1, prevT = -1;

        public CpuMeter() : this(EnergyCounter, TimeCounter) { }

        // Counter paths are injectable so tests can drive the PDH plumbing with counters that
        // exist on every Windows machine (most CI machines have no RAPL meter).
        internal CpuMeter(string energyPath, string timePath)
        {
            available = Native.PdhOpenQuery(null, IntPtr.Zero, out query) == 0
                && Native.PdhAddEnglishCounter(query, energyPath, IntPtr.Zero, out energy) == 0
                && Native.PdhAddEnglishCounter(query, timePath, IntPtr.Zero, out time) == 0;
        }

        public bool Available { get { return available; } }

        public double? Read()
        {
            if (!available || Native.PdhCollectQueryData(query) != 0) return null;
            uint type;
            Native.PDH_RAW_COUNTER e, t;
            Native.PdhGetRawCounterValue(energy, out type, out e);
            Native.PdhGetRawCounterValue(time, out type, out t);
            long pe = prevE, pt = prevT;
            prevE = e.FirstValue; prevT = t.FirstValue;
            if (pt < 0) return null;   // first sample: nothing to compare with yet
            return Watts(pe, pt, e.FirstValue, t.FirstValue);
        }

        // Energy counter is in picowatt-hours, time counter in milliseconds.
        // 1 pWh = 3.6e-9 J, so W = (dE * 3.6e-9) / (dT / 1000).
        // Returns null when time did not advance or the energy counter went backwards (reset/overflow).
        public static double? Watts(long prevEnergy, long prevTime, long energy, long time)
        {
            if (time <= prevTime || energy < prevEnergy) return null;
            return (energy - prevEnergy) * 3.6e-9 / ((time - prevTime) / 1000.0);
        }
    }

    // ------------------------------------------------- NVIDIA GPU power (NVML)
    // nvml.dll ships with the NVIDIA driver (System32). Every query wakes a sleeping laptop GPU
    // (Optimus puts it in D3 when idle; a read then takes ~750 ms and powers it up), so GpuMeter
    // only calls this while Windows reports work on the GPU, when it is awake anyway.
    static class Nvml
    {
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);

        public const double MaxWatts = 500;   // anything above is a bad reading
        static IntPtr[] devices;
        static bool failed;

        internal static bool Installed
        {
            get { return File.Exists(Path.Combine(Environment.SystemDirectory, "nvml.dll")); }
        }

        // Sum of every NVIDIA GPU's board power in watts, or null if NVML cannot tell.
        public static double? ReadWatts()
        {
            if (failed) return null;
            try
            {
                if (devices == null && !Init()) { failed = true; return null; }
                return Sum(devices);
            }
            catch (DllNotFoundException) { failed = true; return null; }
            catch (EntryPointNotFoundException) { failed = true; return null; }
        }

        // Init and Sum are excluded from coverage like BatteryDriver.QueryBattery: they only run
        // with an NVIDIA GPU, which CI machines lack. The hardware integration test
        // Real_nvidia_gpu_gives_sane_watts exercises them, and the value check (Watts) is unit-tested.
        [ExcludeFromCodeCoverage]
        static bool Init()
        {
            uint n;
            if (nvmlInit_v2() != 0 || nvmlDeviceGetCount_v2(out n) != 0 || n == 0) return false;
            List<IntPtr> list = new List<IntPtr>();
            for (uint i = 0; i < n; i++)
            {
                IntPtr d;
                if (nvmlDeviceGetHandleByIndex_v2(i, out d) == 0) list.Add(d);
            }
            devices = list.ToArray();
            Sum(devices);   // the first reading after init is garbage (seen: 749 W at idle)
            return devices.Length > 0;
        }

        [ExcludeFromCodeCoverage]
        static double? Sum(IntPtr[] devs)
        {
            double sum = 0;
            bool any = false;
            foreach (IntPtr d in devs)
            {
                uint mw;
                if (nvmlDeviceGetPowerUsage(d, out mw) != 0) return null;
                double? w = Watts(mw);
                if (!w.HasValue) return null;   // a partial sum would look real: report nothing
                sum += w.Value;
                any = true;
            }
            return any ? sum : (double?)null;
        }

        public static double? Watts(uint milliwatts)
        {
            double w = milliwatts / 1000.0;
            return w > MaxWatts ? (double?)null : w;
        }
    }

    // ---------------------------------------- dedicated GPU power (gated NVML)
    // Watts drawn by the NVIDIA GPU, or 0 while it has no work (it is then powered down by the
    // driver, and asking NVML would wake it up). "Has work" comes from Windows' per-adapter
    // "GPU Engine" counters, which never touch the GPU itself. The NVIDIA adapters are found by
    // their LUID in HKLM\SOFTWARE\Microsoft\DirectX, the same LUID the counter instances carry
    // (e.g. pid_1234_luid_0x00000000_0x00013BA4_phys_0_eng_0_engtype_3D).
    class GpuMeter
    {
        internal const string EngineCounter = @"\GPU Engine(*)\Utilization Percentage";
        internal const string DirectXKey = @"SOFTWARE\Microsoft\DirectX";
        internal const int NvidiaVendor = 0x10DE;

        readonly IntPtr query, counter;
        readonly bool available;
        readonly string[] luids;
        readonly Func<double?> readPower;

        public GpuMeter() : this(EngineCounter, NvidiaLuids(Registry.LocalMachine), Nvml.Installed, Nvml.ReadWatts) { }

        // Everything is injectable so tests can run on machines without an NVIDIA GPU.
        internal GpuMeter(string counterPath, string[] luids, bool nvmlInstalled, Func<double?> readPower)
        {
            this.luids = luids;
            this.readPower = readPower;
            available = luids.Length > 0 && nvmlInstalled
                && Native.PdhOpenQuery(null, IntPtr.Zero, out query) == 0
                && Native.PdhAddEnglishCounter(query, counterPath, IntPtr.Zero, out counter) == 0;
            if (available) Native.PdhCollectQueryData(query);   // first sample for the rate
        }

        public bool Available { get { return available; } }

        double? lastPower;

        // null: no NVIDIA GPU, or it is busy and NVML could not read it.
        // NVML now and then returns an error or a bogus value (seen: 749 W) while the GPU wakes up;
        // a single bad reading repeats the previous good one instead of dropping the GPU.
        public double? Read()
        {
            if (!available) return null;
            double? busy = Utilization();
            if (!busy.HasValue) return null;
            double? w = busy.Value > 0 ? readPower() : 0;
            if (!w.HasValue) { w = lastPower; lastPower = null; }
            else lastPower = w;
            return w;
        }

        // Summed utilization (%) of every engine of the NVIDIA adapters since the last call.
        internal double? Utilization()
        {
            if (Native.PdhCollectQueryData(query) != 0) return null;
            uint size = 0, count;
            int rc = Native.PdhGetFormattedCounterArrayW(counter, Native.PDH_FMT_DOUBLE | Native.PDH_FMT_NOCAP100, ref size, out count, IntPtr.Zero);
            if (rc != Native.PDH_MORE_DATA) return rc == 0 ? 0 : (double?)null;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (Native.PdhGetFormattedCounterArrayW(counter, Native.PDH_FMT_DOUBLE | Native.PDH_FMT_NOCAP100, ref size, out count, buf) != 0) return null;
                // PDH_FMT_COUNTERVALUE_ITEM_W: name pointer, then status at +8 and the double at +16
                // (24 bytes per item on both 32- and 64-bit: the value union is 8-byte aligned).
                double sum = 0;
                for (int i = 0; i < count; i++)
                {
                    IntPtr item = new IntPtr(buf.ToInt64() + i * 24);
                    uint status = (uint)Marshal.ReadInt32(item, 8);
                    if (status > 1) continue;   // only PDH_CSTATUS_VALID_DATA / NEW_DATA
                    if (Matches(Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)), luids))
                        sum += BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                }
                return sum;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public static bool Matches(string instance, string[] luids)
        {
            if (string.IsNullOrEmpty(instance)) return false;
            foreach (string l in luids)
                if (instance.IndexOf(l, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static string LuidName(long luid)
        {
            return string.Format(CultureInfo.InvariantCulture, "luid_0x{0:X8}_0x{1:X8}", (uint)(luid >> 32), (uint)luid);
        }

        // DirectX keeps one subkey per adapter with VendorId (DWORD) and AdapterLuid (QWORD).
        internal static string[] NvidiaLuids(RegistryKey hive)
        {
            List<string> result = new List<string>();
            try
            {
                using (RegistryKey dx = hive.OpenSubKey(DirectXKey))
                {
                    if (dx == null) return result.ToArray();
                    foreach (string name in dx.GetSubKeyNames())
                        using (RegistryKey k = dx.OpenSubKey(name))
                        {
                            object vendor = k.GetValue("VendorId"), luid = k.GetValue("AdapterLuid");
                            if (vendor is int && (int)vendor == NvidiaVendor && luid is long)
                            {
                                string n = LuidName((long)luid);
                                if (!result.Contains(n)) result.Add(n);
                            }
                        }
                }
            }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            return result.ToArray();
        }
    }

    // ---------------------------------------------------------------- battery
    // One battery. Rates in mW, capacities in mWh; -1 = not reported.
    struct BatteryReading
    {
        public bool Online, Charging, Discharging;
        public long ChargeRate, DischargeRate, Remaining, Full;

        // Battery driver constants (poclass.h / batclass.h).
        public const uint PowerOnline = 0x1, PowerDischarging = 0x2, PowerCharging = 0x4;
        public const uint CapSystemBattery = 0x80000000, CapCapacityRelative = 0x40000000;
        public const uint UnknownCapacity = 0xFFFFFFFF;
        public const int UnknownRate = unchecked((int)0x80000000);

        // Maps the driver's BATTERY_STATUS + BATTERY_INFORMATION to a reading.
        // rate: mW, positive = charging, negative = discharging.
        public static BatteryReading FromDriver(uint powerState, uint capacity, int rate, uint fullCapacity, uint capabilities)
        {
            BatteryReading r = new BatteryReading
            {
                Online = (powerState & PowerOnline) != 0,
                Charging = (powerState & PowerCharging) != 0,
                Discharging = (powerState & PowerDischarging) != 0,
                ChargeRate = -1, DischargeRate = -1,
                Remaining = capacity == UnknownCapacity ? -1L : (long)capacity,
                Full = fullCapacity == UnknownCapacity ? -1L : (long)fullCapacity
            };
            if ((capabilities & CapCapacityRelative) != 0)
            {
                // Capacity is a percentage and the rate has no unit: keep the % only.
                r.Full = 100;
                return r;
            }
            if (rate != UnknownRate)
            {
                if (rate > 0) r.ChargeRate = rate;
                else if (rate < 0) r.DischargeRate = -(long)rate;
                else { r.ChargeRate = 0; r.DischargeRate = 0; }
            }
            return r;
        }
    }

    class BatteryInfo
    {
        public bool Present, Online;
        public double InW, OutW, Remaining, Full;

        // Firmware reports "unknown" as 0x80000000 / 0xFFFFFFFF (or negative after sign conversion).
        // Anything outside 0..1,000,000 mW (1 kW) is treated as not reported.
        public static bool Valid(long value) { return value >= 0 && value < 1000000; }

        // Sums every battery, for laptops that have more than one.
        public static BatteryInfo Combine(IEnumerable<BatteryReading> readings)
        {
            BatteryInfo r = new BatteryInfo();
            foreach (BatteryReading b in readings)
            {
                r.Present = true;
                if (b.Online) r.Online = true;
                if (b.Charging && Valid(b.ChargeRate)) r.InW += b.ChargeRate / 1000.0;
                if (b.Discharging && Valid(b.DischargeRate)) r.OutW += b.DischargeRate / 1000.0;
                if (Valid(b.Remaining)) r.Remaining += b.Remaining;
                if (Valid(b.Full)) r.Full += b.Full;
            }
            return r;
        }

        // Charge level in %, or null if capacity is unknown. Clamped to 0..100.
        public int? Percent
        {
            get
            {
                if (Full <= 0) return null;
                return (int)Math.Max(0, Math.Min(100, Math.Round(100 * Remaining / Full)));
            }
        }

        public static BatteryInfo Read() { return Combine(BatteryDriver.ReadAll()); }
    }

    // ------------------------------------------------- what the tray reads from
    interface IPowerSource
    {
        BatteryInfo ReadBattery();
        double? ReadCpu();
        double? ReadGpu();
    }

    class SystemPowerSource : IPowerSource
    {
        readonly CpuMeter cpu = new CpuMeter();
        readonly GpuMeter gpu = new GpuMeter();
        public BatteryInfo ReadBattery() { return BatteryInfo.Read(); }
        public double? ReadCpu() { return cpu.Read(); }
        public double? ReadGpu() { return gpu.Read(); }
    }

    // ------------------------------------------------- battery driver (IOCTL)
    // Talks to the Windows battery class driver directly, the documented way
    // ("Enumerating Battery Devices" in the Windows docs). WMI's BatteryStatus is built on the
    // same driver, but querying it through System.Management leaked ~3.8 KB of native memory
    // per read on the app's STA thread; this path allocates nothing that outlives a read.
    static class BatteryDriver
    {
        internal static readonly Guid BatteryClass = new Guid("72631E54-78A4-11D0-BCF7-00AA00B7B32A");
        const int DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10;
        const uint IOCTL_BATTERY_QUERY_TAG = 0x294040, IOCTL_BATTERY_QUERY_INFORMATION = 0x294044, IOCTL_BATTERY_QUERY_STATUS = 0x29404C;
        const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct BATTERY_QUERY_INFORMATION { public uint BatteryTag; public int InformationLevel; public int AtRate; }
        [StructLayout(LayoutKind.Sequential)]
        struct BATTERY_INFORMATION
        {
            public uint Capabilities; public byte Technology; public byte R1, R2, R3; public uint Chemistry;
            public uint DesignedCapacity, FullChargedCapacity, DefaultAlert1, DefaultAlert2, CriticalBias, CycleCount;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct BATTERY_WAIT_STATUS { public uint BatteryTag, Timeout, PowerState, LowCapacity, HighCapacity; }
        [StructLayout(LayoutKind.Sequential)]
        struct BATTERY_STATUS { public uint PowerState, Capacity, Voltage; public int Rate; }

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr devs, IntPtr devInfo, ref Guid classGuid, int index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr devs, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);
        [DllImport("setupapi.dll")]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr devs);
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, ref uint inBuf, int inSize, out uint outBuf, int outSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, ref BATTERY_QUERY_INFORMATION inBuf, int inSize, out BATTERY_INFORMATION outBuf, int outSize, out int returned, IntPtr overlapped);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, ref BATTERY_WAIT_STATUS inBuf, int inSize, out BATTERY_STATUS outBuf, int outSize, out int returned, IntPtr overlapped);

        // Device paths are cached and re-enumerated once a minute (or after an error), so a
        // battery added or removed is picked up without enumerating devices every update.
        static List<string> paths;
        static DateTime pathsAt = DateTime.MinValue;

        internal static void ResetCache() { paths = null; pathsAt = DateTime.MinValue; }

        // Device interface paths of a device class (the battery class in the app; tests also
        // use a class every machine has, to exercise this code without a battery).
        internal static List<string> EnumeratePaths(Guid deviceClass)
        {
            List<string> result = new List<string>();
            Guid cls = deviceClass;
            IntPtr devs = SetupDiGetClassDevs(ref cls, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devs == IntPtr.Zero || devs == new IntPtr(-1)) return result;
            try
            {
                for (int i = 0; i < 16; i++)
                {
                    SP_DEVICE_INTERFACE_DATA did = new SP_DEVICE_INTERFACE_DATA();
                    did.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                    if (!SetupDiEnumDeviceInterfaces(devs, IntPtr.Zero, ref cls, i, ref did)) break;
                    int required;
                    SetupDiGetDeviceInterfaceDetail(devs, ref did, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(required);
                    try
                    {
                        // SP_DEVICE_INTERFACE_DETAIL_DATA_W: cbSize is 8 on 64-bit, 6 on 32-bit.
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(devs, ref did, buf, required, out required, IntPtr.Zero))
                            result.Add(Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(devs); }
            return result;
        }

        internal delegate bool DeviceReader(string path, out BatteryReading reading, out bool isSystemBattery);

        public static List<BatteryReading> ReadAll()
        {
            return ReadAll(delegate { return EnumeratePaths(BatteryClass); }, TryRead);
        }

        // Enumeration and per-device reads are injectable so the caching and error handling
        // can be tested without a battery.
        internal static List<BatteryReading> ReadAll(Func<List<string>> enumerate, DeviceReader read)
        {
            if (paths == null || (DateTime.UtcNow - pathsAt).TotalSeconds >= 60)
            {
                paths = enumerate();
                pathsAt = DateTime.UtcNow;
            }
            List<BatteryReading> readings = new List<BatteryReading>();
            bool failed = false;
            foreach (string path in paths)
            {
                BatteryReading r;
                bool isSystemBattery;
                if (!read(path, out r, out isSystemBattery)) failed = true;
                else if (isSystemBattery) readings.Add(r);
            }
            if (failed) pathsAt = DateTime.MinValue;   // re-enumerate next time
            return readings;
        }

        internal static bool TryRead(string path, out BatteryReading reading, out bool isSystemBattery)
        {
            reading = new BatteryReading();
            isSystemBattery = false;
            using (Microsoft.Win32.SafeHandles.SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return false;
                int ret;
                uint wait = 0, tag;
                if (!DeviceIoControl(h, IOCTL_BATTERY_QUERY_TAG, ref wait, 4, out tag, 4, out ret, IntPtr.Zero) || tag == 0) return false;
                return QueryBattery(h, tag, out reading, out isSystemBattery);
            }
        }

        // The only code excluded from coverage: it needs a real battery tag, which only a
        // battery device can return, so it cannot run on CI machines. Everything it does is
        // checked by the hardware integration tests (Real_battery_values_are_sane and the leak
        // tests), and the value mapping it ends with is BatteryReading.FromDriver, unit-tested.
        [ExcludeFromCodeCoverage]
        static bool QueryBattery(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint tag, out BatteryReading reading, out bool isSystemBattery)
        {
            reading = new BatteryReading();
            isSystemBattery = false;
            int ret;
            BATTERY_QUERY_INFORMATION q = new BATTERY_QUERY_INFORMATION { BatteryTag = tag, InformationLevel = 0 /* BatteryInformation */ };
            BATTERY_INFORMATION info;
            if (!DeviceIoControl(h, IOCTL_BATTERY_QUERY_INFORMATION, ref q, Marshal.SizeOf(q), out info, Marshal.SizeOf(typeof(BATTERY_INFORMATION)), out ret, IntPtr.Zero)) return false;
            if ((info.Capabilities & BatteryReading.CapSystemBattery) == 0) return true;   // e.g. a UPS, not the laptop's battery
            isSystemBattery = true;

            BATTERY_WAIT_STATUS ws = new BATTERY_WAIT_STATUS { BatteryTag = tag };
            BATTERY_STATUS st;
            if (!DeviceIoControl(h, IOCTL_BATTERY_QUERY_STATUS, ref ws, Marshal.SizeOf(ws), out st, Marshal.SizeOf(typeof(BATTERY_STATUS)), out ret, IntPtr.Zero)) return false;

            reading = BatteryReading.FromDriver(st.PowerState, st.Capacity, st.Rate, info.FullChargedCapacity, info.Capabilities);
            return true;
        }
    }

    // ----------------------------------------------------- what the icon shows
    // Pure decision logic: no Windows APIs, so it is fully unit-tested.
    class TrayDisplay
    {
        public static readonly Color Green = Color.FromArgb(60, 220, 90);
        public static readonly Color Red = Color.FromArgb(255, 80, 80);
        public static readonly Color Gray = Color.Silver;
        public const int TooltipMax = 63;   // NotifyIcon.Text limit on .NET Framework

        public string Top, Bottom, Tooltip;
        public Color TopColor, BottomColor;
        public bool BottomIsWholePc;        // true: red = whole-system draw; false: CPU (+GPU) / unknown

        // One decimal, dropped from 100 W up: a fourth digit makes the icon text too small to read.
        // The limit applies to the rounded value, so 99.95 shows "100" and not "100.0".
        public static string Watts(double w, CultureInfo culture)
        {
            bool threeDigits = Math.Round(w, 1, MidpointRounding.AwayFromZero) >= 100;
            return w.ToString(threeDigits ? "N0" : "N1", culture);
        }

        public static string FitTooltip(string text)
        {
            if (text == null) return "";
            return text.Length > TooltipMax ? text.Substring(0, TooltipMax) : text;
        }

        public static TrayDisplay Compose(BatteryInfo b, double? cpuWatts, Strings t, CultureInfo culture)
        {
            return Compose(b, cpuWatts, null, t, culture);
        }

        // gpuWatts: dedicated GPU power, added to the CPU figure while plugged in (null: no such GPU).
        public static TrayDisplay Compose(BatteryInfo b, double? cpuWatts, double? gpuWatts, Strings t, CultureInfo culture)
        {
            TrayDisplay d = new TrayDisplay();
            if (b == null || !b.Present)
            {
                d.Top = d.Bottom = "--";
                d.TopColor = d.BottomColor = Gray;
                d.Tooltip = FitTooltip(t.NoBattery);
                return d;
            }

            string label;
            if (!b.Online && b.OutW > 0) { d.Bottom = Watts(b.OutW, culture); label = t.Whole; d.BottomIsWholePc = true; }
            else if (cpuWatts.HasValue && cpuWatts.Value >= 0)
            {
                if (gpuWatts.HasValue && gpuWatts.Value >= 0) { d.Bottom = Watts(cpuWatts.Value + gpuWatts.Value, culture); label = t.CpuGpu; }
                else { d.Bottom = Watts(cpuWatts.Value, culture); label = t.Cpu; }
            }
            else { d.Bottom = "--"; label = t.Measuring; }

            d.Top = Watts(b.InW, culture);
            d.TopColor = Green;
            d.BottomColor = Red;
            int? pct = b.Percent;
            d.Tooltip = FitTooltip(string.Format("{0}: {1} W | {2}: {3} W ({4}) | {5}%",
                t.In, d.Top, t.Out, d.Bottom, label, pct.HasValue ? pct.Value.ToString(CultureInfo.InvariantCulture) : "?"));
            return d;
        }

        public static TrayDisplay ErrorState(Strings t)
        {
            return new TrayDisplay { Top = "?", Bottom = "?", TopColor = Green, BottomColor = Red, Tooltip = FitTooltip(t.Error) };
        }
    }

    // ------------------------------------------------------------ icon pixels
    static class IconRenderer
    {
        public const int Size = 32;
        public const int MaxTextWidth = 31;

        // Two lines of text, each in a 32x16 band. Caller disposes the bitmap.
        public static Bitmap Render(string top, Color topColor, string bottom, Color bottomColor)
        {
            Bitmap bmp = new Bitmap(Size, Size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                DrawFit(g, top, topColor, 0);
                DrawFit(g, bottom, bottomColor, Size / 2);
            }
            return bmp;
        }

        // Largest font size (17 px down to 8 px) at which the text fits the icon width.
        public static int FitFontSize(Graphics g, string text)
        {
            for (int size = 17; size > 8; size--)
                using (Font f = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                    if (g.MeasureString(text, f, 100, StringFormat.GenericTypographic).Width <= MaxTextWidth) return size;
            return 8;
        }

        static void DrawFit(Graphics g, string text, Color color, float top)
        {
            using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (SolidBrush brush = new SolidBrush(color))
            using (Font font = new Font("Segoe UI", FitFontSize(g, text), FontStyle.Bold, GraphicsUnit.Pixel))
                g.DrawString(text, font, brush, new RectangleF(-2, top, Size + 4, Size / 2), sf);
        }
    }

    // ------------------------------------------------------------------- tray
    class TrayApp : ApplicationContext
    {
        internal readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        internal readonly ToolStripMenuItem miSettings = new ToolStripMenuItem();
        internal readonly ToolStripMenuItem miExit = new ToolStripMenuItem();
        internal readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        internal readonly System.Windows.Forms.Timer visibilityTimer = new System.Windows.Forms.Timer();
        readonly Control invoker = new Control();
        readonly IPowerSource source;
        internal Settings settings;
        internal Strings T;
        internal TrayDisplay lastDisplay;
        IntPtr iconHandle = IntPtr.Zero;
        Icon currentIcon;
        internal SettingsForm openForm;
        int visibilityTries;

        // How the settings window is shown; tests replace it to drive the form without a modal loop.
        internal Func<SettingsForm, DialogResult> ShowDialog = delegate (SettingsForm f) { return f.ShowDialog(); };

        public TrayApp() : this(new SystemPowerSource(), Program.ShowSettingsEvent, 2000) { }

        internal TrayApp(IPowerSource source, string showSettingsEvent, int visibilityRetryMs)
        {
            this.source = source;
            settings = Settings.Load();
            T = Strings.For(settings.Language);
            Settings.RefreshStartupPath();

            miSettings.Click += delegate { ShowSettings(); };
            miExit.Click += delegate { ExitThread(); };
            menu.Items.Add(miSettings);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miExit);
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { ShowSettings(); };
            tray.Visible = true;
            ApplyTexts();

            timer.Interval = settings.IntervalSeconds * 1000;
            timer.Tick += delegate { UpdateTray(); };
            source.ReadCpu();   // first sample, so the next one can compute watts
            UpdateTray();
            timer.Start();

            // Apply "always show on taskbar" once Windows has registered the icon
            // (it creates the registry entry a moment after the icon first appears).
            visibilityTimer.Interval = visibilityRetryMs;
            visibilityTimer.Tick += delegate { RetryVisibility(); };
            if (TrayVisibility.Supported) visibilityTimer.Start();

            // A second launch of the exe signals this event: open settings.
            invoker.CreateControl();
            EventWaitHandle ev = new EventWaitHandle(false, EventResetMode.AutoReset, showSettingsEvent);
            Thread listener = new Thread(delegate ()
            {
                while (ev.WaitOne())
                    invoker.BeginInvoke(new MethodInvoker(ShowSettings));
            });
            listener.IsBackground = true;
            listener.Start();
        }

        internal void RetryVisibility()
        {
            if (TrayVisibility.TryApply(settings.AlwaysShow) || ++visibilityTries >= 30) visibilityTimer.Stop();
        }

        void ApplyTexts()
        {
            miSettings.Text = T.Settings;
            miExit.Text = T.Exit;
        }

        internal void ShowSettings()
        {
            if (openForm != null) { openForm.Activate(); return; }
            using (openForm = new SettingsForm(settings))
            {
                if (ShowDialog(openForm) == DialogResult.OK) Apply(openForm.Result, openForm.StartWithWindows);
            }
            openForm = null;
        }

        // Saves and applies new settings. Saving problems never stop the new settings from applying.
        internal void Apply(Settings newSettings, bool startWithWindows)
        {
            settings = newSettings;
            try { settings.Save(); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            try { Settings.StartWithWindows = startWithWindows; }
            catch (System.Security.SecurityException) { }
            catch (UnauthorizedAccessException) { }
            TrayVisibility.TryApply(settings.AlwaysShow);
            T = Strings.For(settings.Language);
            ApplyTexts();
            timer.Interval = settings.IntervalSeconds * 1000;
            UpdateTray();
        }

        internal void UpdateTray()
        {
            TrayDisplay d;
            try
            {
                BatteryInfo b = source.ReadBattery();
                double? cpu = source.ReadCpu();
                // On battery the red number is the whole PC already: leave the GPU alone.
                double? gpu = b != null && b.Online ? source.ReadGpu() : null;
                d = TrayDisplay.Compose(b, cpu, gpu, T, CultureInfo.CurrentCulture);
            }
            catch (Exception) { d = TrayDisplay.ErrorState(T); }   // a bad reading must never crash the app
            SetIcon(d);
            tray.Text = d.Tooltip;
            lastDisplay = d;
        }

        void SetIcon(TrayDisplay d)
        {
            IntPtr h;
            using (Bitmap bmp = IconRenderer.Render(d.Top, d.TopColor, d.Bottom, d.BottomColor))
                h = bmp.GetHicon();
            Icon icon = Icon.FromHandle(h);
            tray.Icon = icon;
            if (currentIcon != null) currentIcon.Dispose();
            if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
            currentIcon = icon;
            iconHandle = h;
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            visibilityTimer.Stop();
            tray.Visible = false;
            tray.Dispose();
            if (currentIcon != null) currentIcon.Dispose();
            if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
            base.ExitThreadCore();
        }
    }

    // ---------------------------------------------------------- settings form
    class SettingsForm : Form
    {
        internal readonly Label lblLanguage = new Label(), lblInterval = new Label(), lblInfo = new Label();
        internal readonly ComboBox cbLanguage = new ComboBox(), cbInterval = new ComboBox();
        internal readonly CheckBox chkStartup = new CheckBox(), chkAlwaysShow = new CheckBox();
        internal readonly Button btnSave = new Button(), btnCancel = new Button();
        // Store build only, in place of chkAlwaysShow (see TrayVisibility.Supported).
        internal readonly LinkLabel lnkTaskbar = new LinkLabel();
        internal const string TaskbarSettingsUri = "ms-settings:taskbar";
        internal Action<string> OpenUri = delegate (string uri) { System.Diagnostics.Process.Start(uri); };

        public Settings Result { get; private set; }
        public bool StartWithWindows { get { return chkStartup.Checked; } }

        public SettingsForm(Settings current)
        {
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(12);
            Font = SystemFonts.MessageBoxFont;
            Icon = Icon.ExtractAssociatedIcon(AppPaths.ExePath);   // the exe's own icon (always present)

            cbLanguage.DropDownStyle = ComboBoxStyle.DropDownList;
            cbInterval.DropDownStyle = ComboBoxStyle.DropDownList;
            cbLanguage.Width = 200; cbInterval.Width = 200;
            lblLanguage.AutoSize = true; lblInterval.AutoSize = true;
            lblLanguage.Anchor = AnchorStyles.Left; lblInterval.Anchor = AnchorStyles.Left;
            chkStartup.AutoSize = true;
            chkAlwaysShow.AutoSize = true;
            chkAlwaysShow.Visible = TrayVisibility.Supported;   // Windows 11 only
            lnkTaskbar.AutoSize = true;
            lnkTaskbar.Margin = new Padding(3, 6, 3, 3);
            lnkTaskbar.LinkClicked += delegate { OpenUri(TaskbarSettingsUri); };
            lblInfo.AutoSize = true; lblInfo.MaximumSize = new Size(360, 0);
            lblInfo.ForeColor = SystemColors.GrayText;
            lblInfo.Margin = new Padding(3, 12, 3, 3);
            btnSave.AutoSize = true; btnCancel.AutoSize = true;
            btnSave.DialogResult = DialogResult.OK; btnCancel.DialogResult = DialogResult.Cancel;
            AcceptButton = btnSave; CancelButton = btnCancel;

            TableLayoutPanel grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            grid.Controls.Add(lblLanguage, 0, 0); grid.Controls.Add(cbLanguage, 1, 0);
            grid.Controls.Add(lblInterval, 0, 1); grid.Controls.Add(cbInterval, 1, 1);
            grid.Controls.Add(chkStartup, 0, 2); grid.SetColumnSpan(chkStartup, 2);
            Control trayRow = AppPaths.Packaged ? (Control)lnkTaskbar : chkAlwaysShow;
            grid.Controls.Add(trayRow, 0, 3); grid.SetColumnSpan(trayRow, 2);
            grid.Controls.Add(lblInfo, 0, 4); grid.SetColumnSpan(lblInfo, 2);
            FlowLayoutPanel buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
            buttons.Controls.Add(btnCancel); buttons.Controls.Add(btnSave);
            grid.Controls.Add(buttons, 0, 5); grid.SetColumnSpan(buttons, 2);
            Controls.Add(grid);

            chkStartup.Checked = Settings.StartWithWindows;
            chkAlwaysShow.Checked = current.AlwaysShow;
            int langIndex = Math.Max(0, Array.IndexOf(Strings.Codes, current.Language));
            int intervalIndex = Math.Max(0, Array.IndexOf(Settings.Intervals, current.IntervalSeconds));
            ApplyTexts(Strings.For(current.Language), langIndex, intervalIndex);

            // Preview the chosen language right away.
            cbLanguage.SelectedIndexChanged += delegate
            {
                ApplyTexts(Strings.For(Strings.Codes[cbLanguage.SelectedIndex]), cbLanguage.SelectedIndex, cbInterval.SelectedIndex);
                FitCombos();
            };

            btnSave.Click += delegate
            {
                Result = new Settings
                {
                    Language = Strings.Codes[Math.Max(0, cbLanguage.SelectedIndex)],
                    IntervalSeconds = Settings.Intervals[Math.Max(0, cbInterval.SelectedIndex)],
                    AlwaysShow = chkAlwaysShow.Checked
                };
            };
        }

        // Widen both lists to their longest item. Done after the form has been scaled for the
        // screen DPI (OnLoad), so the measured pixel width is not scaled a second time.
        int minComboWidth;
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            minComboWidth = cbLanguage.Width;
            FitCombos();
        }

        void FitCombos()
        {
            if (minComboWidth == 0) return;   // not loaded yet
            int w = 0;
            foreach (ComboBox cb in new[] { cbLanguage, cbInterval })
                foreach (object item in cb.Items)
                    w = Math.Max(w, TextRenderer.MeasureText(item.ToString(), cb.Font).Width);
            w += SystemInformation.VerticalScrollBarWidth + 16;   // drop-down arrow + padding
            cbLanguage.Width = cbInterval.Width = Math.Max(minComboWidth, w);
        }

        // Guards against re-entry: refilling the language list raises SelectedIndexChanged.
        bool applying;
        void ApplyTexts(Strings t, int langIndex, int intervalIndex)
        {
            if (applying) return;
            applying = true;
            Text = t.SettingsTitle;
            lblLanguage.Text = t.Language;
            lblInterval.Text = t.UpdateEvery;
            chkStartup.Text = t.StartWithWindows;
            chkAlwaysShow.Text = t.AlwaysShow;
            lnkTaskbar.Text = t.ShowOnTaskbar;
            lblInfo.Text = t.Info;
            btnSave.Text = t.Save;
            btnCancel.Text = t.Cancel;

            cbLanguage.BeginUpdate();
            cbLanguage.Items.Clear();
            for (int i = 0; i < Strings.Codes.Length; i++) cbLanguage.Items.Add(i == 0 ? t.Automatic : Strings.NativeNames[i]);
            cbLanguage.SelectedIndex = langIndex;
            cbLanguage.EndUpdate();

            cbInterval.BeginUpdate();
            cbInterval.Items.Clear();
            foreach (int s in Settings.Intervals) cbInterval.Items.Add(string.Format(t.Seconds, s));
            cbInterval.SelectedIndex = intervalIndex < 0 ? 1 : intervalIndex;
            cbInterval.EndUpdate();
            applying = false;
        }
    }
}
