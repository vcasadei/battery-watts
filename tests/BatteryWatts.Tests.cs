// Battery Watts - tests
// A tiny self-contained test runner (no NuGet packages), built by test.ps1 with the
// C# compiler that ships with Windows. It references BatteryWatts.exe and reaches its
// internal classes through [InternalsVisibleTo("BatteryWatts.Tests")].
//
//   Unit tests        : pure logic, run anywhere (including CI machines without a battery).
//   Integration tests : read the real battery / CPU meter and check for handle leaks.
//                       They are skipped when the hardware is not there.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using BatteryWatts;

namespace BatteryWatts.Tests
{
    [AttributeUsage(AttributeTargets.Method)] class TestAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] class IntegrationAttribute : Attribute { }
    class SkipException : Exception { public SkipException(string why) : base(why) { } }

    static class Assert
    {
        public static void True(bool cond, string msg) { if (!cond) throw new Exception(msg); }
        public static void False(bool cond, string msg) { True(!cond, msg); }
        public static void Equal<T>(T expected, T actual, string what)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new Exception(string.Format("{0}: expected <{1}>, got <{2}>", what, expected, actual));
        }
        public static void Near(double expected, double actual, double tol, string what)
        {
            if (Math.Abs(expected - actual) > tol)
                throw new Exception(string.Format(CultureInfo.InvariantCulture, "{0}: expected {1} Â± {2}, got {3}", what, expected, tol, actual));
        }
        public static void Null<T>(T? v, string what) where T : struct { if (v.HasValue) throw new Exception(what + ": expected null, got " + v.Value); }
        public static void Skip(string why) { throw new SkipException(why); }
    }

    static class Program
    {
        // STA, like the app's UI thread: WMI/COM objects behave differently on STA threads,
        // and the handle-leak regression test only reproduces there.
        [STAThread]
        static int Main(string[] args)
        {
            bool unitOnly = args.Contains("--unit-only");
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            int pass = 0, fail = 0, skip = 0;
            foreach (MethodInfo m in typeof(Program).Assembly.GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(m => m.GetCustomAttributes(typeof(TestAttribute), false).Any())
                .OrderBy(m => m.DeclaringType.Name).ThenBy(m => m.Name))
            {
                bool integration = m.GetCustomAttributes(typeof(IntegrationAttribute), false).Any();
                string name = m.DeclaringType.Name + "." + m.Name + (integration ? " [integration]" : "");
                if (integration && unitOnly) { skip++; Console.WriteLine("  SKIP  " + name + " (--unit-only)"); continue; }
                try
                {
                    m.Invoke(null, null);
                    pass++; Console.WriteLine("  PASS  " + name);
                }
                catch (TargetInvocationException ex)
                {
                    if (ex.InnerException is SkipException) { skip++; Console.WriteLine("  SKIP  " + name + " (" + ex.InnerException.Message + ")"); }
                    else
                    {
                        fail++;
                        ConsoleColor c = Console.ForegroundColor;
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine("  FAIL  " + name + "\n        " + ex.InnerException.Message);
                        Console.ForegroundColor = c;
                    }
                }
            }
            Console.WriteLine();
            Console.WriteLine("{0} passed, {1} failed, {2} skipped", pass, fail, skip);
            return fail == 0 ? 0 : 1;
        }
    }

    // ================================================================ unit tests

    static class CpuMeterTests
    {
        [Test] public static void Watts_converts_picowatt_hours_per_millisecond()
        {
            // 1e10 pWh = 0.01 Wh = 36 J, over 1000 ms -> 36 W
            Assert.Near(36.0, CpuMeter.Watts(0, 0, 10000000000L, 1000).Value, 1e-9, "watts");
        }
        [Test] public static void Watts_matches_measured_sample()
        {
            // Real reading from development: dE = 37,769,810,555 pWh over 6,037 ms ~ 22.5 W
            Assert.Near(22.52, CpuMeter.Watts(0, 0, 37769810555L, 6037).Value, 0.01, "watts");
        }
        [Test] public static void Watts_is_zero_when_no_energy_used()
        {
            Assert.Near(0, CpuMeter.Watts(500, 100, 500, 2100).Value, 0, "watts");
        }
        [Test] public static void Watts_is_null_when_time_does_not_advance()
        {
            Assert.Null(CpuMeter.Watts(0, 1000, 5000, 1000), "same time");
            Assert.Null(CpuMeter.Watts(0, 1000, 5000, 900), "time going back");
        }
        [Test] public static void Watts_is_null_when_counter_goes_backwards()
        {
            Assert.Null(CpuMeter.Watts(5000, 0, 4000, 1000), "counter reset");
        }
    }

    static class BatteryTests
    {
        static BatteryReading R(bool online, bool charging, bool discharging, long cr, long dr, long rem, long full)
        {
            return new BatteryReading { Online = online, Charging = charging, Discharging = discharging, ChargeRate = cr, DischargeRate = dr, Remaining = rem, Full = full };
        }

        const uint Sys = BatteryReading.CapSystemBattery;

        [Test] public static void No_readings_means_no_battery()
        {
            BatteryInfo b = BatteryInfo.Combine(new BatteryReading[0]);
            Assert.False(b.Present, "present");
        }
        [Test] public static void Charging_rate_is_converted_from_milliwatts()
        {
            BatteryInfo b = BatteryInfo.Combine(new[] { R(true, true, false, 6313, -1, 58184, 58547) });
            Assert.True(b.Present && b.Online, "present and online");
            Assert.Near(6.313, b.InW, 1e-9, "in");
            Assert.Near(0, b.OutW, 0, "out");
        }
        [Test] public static void Discharge_rate_is_reported_on_battery()
        {
            BatteryInfo b = BatteryInfo.Combine(new[] { R(false, false, true, -1, 12500, 30000, 60000) });
            Assert.False(b.Online, "online");
            Assert.Near(12.5, b.OutW, 1e-9, "out");
            Assert.Near(0, b.InW, 0, "in");
        }
        [Test] public static void Rate_is_ignored_when_its_flag_is_off()
        {
            BatteryInfo b = BatteryInfo.Combine(new[] { R(true, false, false, 9000, 9000, 1000, 2000) });
            Assert.Near(0, b.InW, 0, "in");
            Assert.Near(0, b.OutW, 0, "out");
        }
        [Test] public static void Unknown_sentinel_values_are_ignored()
        {
            long[] bad = { 0x80000000L, 0xFFFFFFFFL, -2147483648L, -1L, 1000000L };
            foreach (long v in bad)
            {
                BatteryInfo b = BatteryInfo.Combine(new[] { R(false, true, true, v, v, v, v) });
                Assert.Near(0, b.InW + b.OutW + b.Remaining + b.Full, 0, "value " + v);
            }
        }

        // ---- mapping of the battery driver's BATTERY_STATUS / BATTERY_INFORMATION ----
        [Test] public static void Driver_positive_rate_is_charging()
        {
            BatteryReading r = BatteryReading.FromDriver(BatteryReading.PowerOnline | BatteryReading.PowerCharging, 58184, 6313, 58547, Sys);
            Assert.True(r.Online && r.Charging && !r.Discharging, "flags");
            Assert.Equal(6313L, r.ChargeRate, "charge rate");
            Assert.Equal(-1L, r.DischargeRate, "discharge rate");
            Assert.Equal(58184L, r.Remaining, "remaining");
            Assert.Equal(58547L, r.Full, "full");
        }
        [Test] public static void Driver_negative_rate_is_discharging()
        {
            BatteryReading r = BatteryReading.FromDriver(BatteryReading.PowerDischarging, 30000, -12500, 60000, Sys);
            Assert.True(!r.Online && r.Discharging, "flags");
            Assert.Equal(12500L, r.DischargeRate, "discharge rate is positive");
            Assert.Equal(-1L, r.ChargeRate, "charge rate");
            Assert.Near(12.5, BatteryInfo.Combine(new[] { r }).OutW, 1e-9, "out W");
        }
        [Test] public static void Driver_zero_rate_is_idle()
        {
            BatteryReading r = BatteryReading.FromDriver(BatteryReading.PowerOnline, 60000, 0, 60000, Sys);
            Assert.Equal(0L, r.ChargeRate, "charge");
            Assert.Equal(0L, r.DischargeRate, "discharge");
            BatteryInfo b = BatteryInfo.Combine(new[] { r });
            Assert.Near(0, b.InW + b.OutW, 0, "no flow");
            Assert.Equal<int?>(100, b.Percent, "full");
        }
        [Test] public static void Driver_unknown_values_are_not_reported()
        {
            BatteryReading r = BatteryReading.FromDriver(BatteryReading.PowerCharging, BatteryReading.UnknownCapacity, BatteryReading.UnknownRate, BatteryReading.UnknownCapacity, Sys);
            Assert.Equal(-1L, r.ChargeRate, "rate");
            Assert.Equal(-1L, r.Remaining, "remaining");
            Assert.Equal(-1L, r.Full, "full");
            BatteryInfo b = BatteryInfo.Combine(new[] { r });
            Assert.True(b.Present, "still present");
            Assert.Equal<int?>(null, b.Percent, "percent unknown");
        }
        [Test] public static void Driver_relative_capacity_keeps_only_the_percentage()
        {
            BatteryReading r = BatteryReading.FromDriver(BatteryReading.PowerCharging, 42, 7, 100, Sys | BatteryReading.CapCapacityRelative);
            Assert.Equal(-1L, r.ChargeRate, "rate has no unit, ignored");
            Assert.Equal<int?>(42, BatteryInfo.Combine(new[] { r }).Percent, "percent");
        }
        [Test] public static void Valid_range_boundaries()
        {
            Assert.True(BatteryInfo.Valid(0), "0");
            Assert.True(BatteryInfo.Valid(999999), "999999");
            Assert.False(BatteryInfo.Valid(1000000), "1000000");
            Assert.False(BatteryInfo.Valid(-1), "-1");
        }
        [Test] public static void Two_batteries_are_summed()
        {
            BatteryInfo b = BatteryInfo.Combine(
                new[] { R(true, true, false, 10000, 0, 20000, 40000), R(false, true, false, 5000, 0, 10000, 20000) });
            Assert.True(b.Online, "online if any battery is online");
            Assert.Near(15.0, b.InW, 1e-9, "in");
            Assert.Near(30000, b.Remaining, 0, "remaining");
            Assert.Near(60000, b.Full, 0, "full");
            Assert.Equal<int?>(50, b.Percent, "percent");
        }
        [Test] public static void Percent_rounds_and_clamps()
        {
            Assert.Equal<int?>(99, new BatteryInfo { Remaining = 58184, Full = 58547 }.Percent, "99%");
            Assert.Equal<int?>(100, new BatteryInfo { Remaining = 61000, Full = 60000 }.Percent, "clamped to 100");
            Assert.Equal<int?>(null, new BatteryInfo { Remaining = 1000, Full = 0 }.Percent, "unknown capacity");
        }
    }

    static class TrayDisplayTests
    {
        static readonly CultureInfo En = new CultureInfo("en-US"), Br = new CultureInfo("pt-BR");
        static readonly Strings T = Strings.For("en");

        static BatteryInfo Bat(bool online, double inW, double outW)
        {
            return new BatteryInfo { Present = true, Online = online, InW = inW, OutW = outW, Remaining = 50, Full = 100 };
        }

        [Test] public static void Watts_use_one_decimal_and_the_culture_separator()
        {
            Assert.Equal("6.3", TrayDisplay.Watts(6.313, En), "en-US");
            Assert.Equal("6,3", TrayDisplay.Watts(6.313, Br), "pt-BR");
            Assert.Equal("22.5", TrayDisplay.Watts(22.46, En), "rounding");
            Assert.Equal("0.0", TrayDisplay.Watts(0, En), "zero");
        }
        [Test] public static void No_battery_shows_gray_dashes()
        {
            TrayDisplay d = TrayDisplay.Compose(new BatteryInfo(), 10, T, En);
            Assert.Equal("--", d.Top, "top");
            Assert.Equal("--", d.Bottom, "bottom");
            Assert.Equal(TrayDisplay.Gray, d.TopColor, "color");
            Assert.Equal(T.NoBattery, d.Tooltip, "tooltip");
        }
        [Test] public static void On_battery_red_is_whole_pc_draw()
        {
            TrayDisplay d = TrayDisplay.Compose(Bat(false, 0, 12.5), 30, T, En);
            Assert.Equal("0.0", d.Top, "top");
            Assert.Equal("12.5", d.Bottom, "bottom uses battery discharge, not CPU");
            Assert.True(d.BottomIsWholePc, "whole pc");
            Assert.Equal("In: 0.0 W | Out: 12.5 W (whole PC) | 50%", d.Tooltip, "tooltip");
        }
        [Test] public static void Plugged_in_red_is_cpu_power()
        {
            TrayDisplay d = TrayDisplay.Compose(Bat(true, 6.313, 0), 22.46, T, En);
            Assert.Equal("6.3", d.Top, "top");
            Assert.Equal("22.5", d.Bottom, "bottom");
            Assert.False(d.BottomIsWholePc, "cpu only");
            Assert.Equal(TrayDisplay.Green, d.TopColor, "green");
            Assert.Equal(TrayDisplay.Red, d.BottomColor, "red");
            Assert.Equal("In: 6.3 W | Out: 22.5 W (CPU only) | 50%", d.Tooltip, "tooltip");
        }
        [Test] public static void Plugged_in_without_cpu_meter_shows_dashes()
        {
            TrayDisplay d = TrayDisplay.Compose(Bat(true, 5, 0), null, T, En);
            Assert.Equal("--", d.Bottom, "bottom");
            Assert.True(d.Tooltip.Contains(T.Measuring), "tooltip says measuring");
        }
        [Test] public static void On_battery_with_zero_discharge_falls_back_to_cpu()
        {
            TrayDisplay d = TrayDisplay.Compose(Bat(false, 0, 0), 7, T, En);
            Assert.Equal("7.0", d.Bottom, "bottom");
            Assert.False(d.BottomIsWholePc, "cpu only");
        }
        [Test] public static void Unknown_capacity_shows_question_mark_percent()
        {
            BatteryInfo b = Bat(true, 1, 0); b.Full = 0;
            Assert.True(TrayDisplay.Compose(b, 1, T, En).Tooltip.EndsWith("| ?%"), "tooltip");
        }
        [Test] public static void Tooltip_never_exceeds_the_windows_limit()
        {
            foreach (string code in Strings.Codes)
                foreach (CultureInfo c in new[] { En, Br })
                    foreach (bool online in new[] { true, false })
                    {
                        TrayDisplay d = TrayDisplay.Compose(Bat(online, 999.9, 999.9), 999.9, Strings.For(code), c);
                        Assert.True(d.Tooltip.Length <= TrayDisplay.TooltipMax, code + "/" + c.Name + ": " + d.Tooltip.Length + " chars");
                    }
        }
        [Test] public static void FitTooltip_truncates_long_text()
        {
            Assert.Equal(63, TrayDisplay.FitTooltip(new string('x', 200)).Length, "length");
            Assert.Equal("short", TrayDisplay.FitTooltip("short"), "unchanged");
            Assert.Equal("", TrayDisplay.FitTooltip(null), "null");
        }
        [Test] public static void Error_state_shows_question_marks()
        {
            TrayDisplay d = TrayDisplay.ErrorState(T);
            Assert.Equal("?", d.Top, "top");
            Assert.Equal(T.Error, d.Tooltip, "tooltip");
        }
    }

    static class StringsTests
    {
        [Test] public static void Explicit_language_wins_over_windows()
        {
            Assert.Equal("pt", Strings.Resolve("pt", "en"), "pt");
            Assert.Equal("en", Strings.Resolve("en", "pt"), "en");
            Assert.Equal("es", Strings.Resolve("es", "fr"), "es");
        }
        [Test] public static void Automatic_follows_windows_or_falls_back_to_english()
        {
            Assert.Equal("pt", Strings.Resolve("auto", "pt"), "pt");
            Assert.Equal("es", Strings.Resolve("auto", "es"), "es");
            Assert.Equal("en", Strings.Resolve("auto", "fr"), "fr -> en");
            Assert.Equal("en", Strings.Resolve("auto", "en"), "en");
            Assert.Equal("en", Strings.Resolve(null, "de"), "null -> en");
        }
        [Test] public static void Every_language_has_every_text()
        {
            foreach (string code in Strings.Codes)
            {
                Strings s = Strings.For(code);
                foreach (FieldInfo f in typeof(Strings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                    if (f.FieldType == typeof(string))
                        Assert.True(!string.IsNullOrWhiteSpace((string)f.GetValue(s)), code + "." + f.Name + " is empty");
                Assert.True(s.Seconds.Contains("{0}"), code + ".Seconds needs {0}");
            }
        }
        [Test] public static void Languages_are_really_translated()
        {
            Assert.True(Strings.For("pt").Exit != Strings.For("en").Exit, "pt differs from en");
            Assert.True(Strings.For("es").Exit != Strings.For("en").Exit, "es differs from en");
        }
        [Test] public static void Language_lists_line_up()
        {
            Assert.Equal(Strings.Codes.Length, Strings.NativeNames.Length, "codes vs names");
            Assert.Equal("auto", Strings.Codes[0], "first is automatic");
        }
    }

    static class SettingsTests
    {
        [Test] public static void Defaults()
        {
            Settings s = Settings.Parse(new string[0]);
            Assert.Equal("auto", s.Language, "language");
            Assert.Equal(2, s.IntervalSeconds, "interval");
            Assert.True(s.AlwaysShow, "always show");
        }
        [Test] public static void Reads_valid_values()
        {
            Settings s = Settings.Parse(new[] { "language=pt", "interval=5", "alwaysshow=0" });
            Assert.Equal("pt", s.Language, "language");
            Assert.Equal(5, s.IntervalSeconds, "interval");
            Assert.False(s.AlwaysShow, "always show");
        }
        [Test] public static void Ignores_invalid_values_and_keeps_defaults()
        {
            Settings s = Settings.Parse(new[] { "language=klingon", "interval=0", "interval=abc", "interval=999" });
            Assert.Equal("auto", s.Language, "language");
            Assert.Equal(2, s.IntervalSeconds, "interval");
        }
        [Test] public static void Tolerates_whitespace_case_and_junk_lines()
        {
            Settings s = Settings.Parse(new[] { "", "# comment", "garbage", null, "  LANGUAGE = es  ", "Interval=10", "unknown=1" });
            Assert.Equal("es", s.Language, "language");
            Assert.Equal(10, s.IntervalSeconds, "interval");
        }
        [Test] public static void Round_trip()
        {
            Settings a = new Settings { Language = "es", IntervalSeconds = 10, AlwaysShow = false };
            Settings b = Settings.Parse(a.ToLines());
            Assert.Equal(a.Language, b.Language, "language");
            Assert.Equal(a.IntervalSeconds, b.IntervalSeconds, "interval");
            Assert.Equal(a.AlwaysShow, b.AlwaysShow, "always show");
        }
        [Test] public static void Every_interval_option_survives_a_round_trip()
        {
            foreach (int i in Settings.Intervals)
                Assert.Equal(i, Settings.Parse(new Settings { IntervalSeconds = i }.ToLines()).IntervalSeconds, "interval " + i);
        }
    }

    static class TrayVisibilityTests
    {
        const string Exe = @"C:\Users\me\AppData\Local\Programs\BatteryWatts\BatteryWatts.exe";

        [Test] public static void Matches_same_path_ignoring_case()
        {
            Assert.True(TrayVisibility.IsEntryFor(Exe.ToUpperInvariant(), Exe), "same path");
        }
        [Test] public static void Matches_known_folder_guid_paths()
        {
            Assert.True(TrayVisibility.IsEntryFor(@"{6D809377-6AF0-444B-8957-A3773F02200E}\BatteryWatts\BatteryWatts.exe", Exe), "guid path");
        }
        [Test] public static void Does_not_match_other_programs()
        {
            Assert.False(TrayVisibility.IsEntryFor(@"C:\Windows\explorer.exe", Exe), "explorer");
            Assert.False(TrayVisibility.IsEntryFor(@"C:\Tools\NotBatteryWatts.exe", Exe), "similar name");
            Assert.False(TrayVisibility.IsEntryFor(null, Exe), "null");
            Assert.False(TrayVisibility.IsEntryFor("", Exe), "empty");
        }
    }

    static class IconRendererTests
    {
        static bool HasColor(Bitmap bmp, int y0, int y1, Func<Color, bool> match)
        {
            for (int y = y0; y < y1; y++)
                for (int x = 0; x < bmp.Width; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.A > 200 && match(c)) return true;
                }
            return false;
        }

        [Test] public static void Icon_is_32px_with_green_on_top_and_red_below()
        {
            using (Bitmap bmp = IconRenderer.Render("6,3", TrayDisplay.Green, "22,5", TrayDisplay.Red))
            {
                Assert.Equal(32, bmp.Width, "width");
                Assert.Equal(32, bmp.Height, "height");
                Func<Color, bool> green = c => c.G > 150 && c.R < 120;
                Func<Color, bool> red = c => c.R > 200 && c.G < 130;
                Assert.True(HasColor(bmp, 0, 16, green), "green text in top half");
                Assert.True(HasColor(bmp, 16, 32, red), "red text in bottom half");
                Assert.False(HasColor(bmp, 0, 13, red), "no red in top half");
            }
        }
        [Test] public static void Icon_background_is_transparent()
        {
            using (Bitmap bmp = IconRenderer.Render("1", TrayDisplay.Green, "1", TrayDisplay.Red))
                Assert.Equal(0, (int)bmp.GetPixel(0, 0).A, "corner alpha");
        }
        [Test] public static void Longer_numbers_get_a_smaller_font_that_fits()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                int small = IconRenderer.FitFontSize(g, "0,0"), big = IconRenderer.FitFontSize(g, "999,9");
                Assert.True(big < small, "999,9 (" + big + "px) smaller than 0,0 (" + small + "px)");
                using (Font f = new Font("Segoe UI", big, FontStyle.Bold, GraphicsUnit.Pixel))
                    Assert.True(g.MeasureString("999,9", f, 100, StringFormat.GenericTypographic).Width <= IconRenderer.MaxTextWidth, "fits");
            }
        }
    }

    // ========================================================= integration tests

    static class IntegrationTests
    {
        [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        static int Handles() { Process p = Process.GetCurrentProcess(); p.Refresh(); return p.HandleCount; }

        [Test, Integration] public static void Real_battery_values_are_sane()
        {
            BatteryInfo b = BatteryInfo.Read();
            if (!b.Present) Assert.Skip("no battery on this machine");
            Assert.True(b.InW >= 0 && b.InW < 500, "in " + b.InW);
            Assert.True(b.OutW >= 0 && b.OutW < 500, "out " + b.OutW);
            Assert.True(b.Full > 0, "full-charge capacity reported");
            int? pct = b.Percent;
            Assert.True(pct.HasValue && pct.Value >= 0 && pct.Value <= 100, "percent " + pct);
        }

        [Test, Integration] public static void Real_cpu_meter_gives_sane_watts()
        {
            CpuMeter m = new CpuMeter();
            if (m.Read() == null && m.Read() == null)
            {
                Thread.Sleep(1100);
                if (m.Read() == null) Assert.Skip("no Energy Meter (RAPL) counter on this machine");
            }
            Thread.Sleep(1100);
            double? w = m.Read();
            Assert.True(w.HasValue, "second reading has a value");
            Assert.True(w.Value >= 0 && w.Value < 500, "cpu watts " + w);
        }

        // Regression test: the WMI-based reader leaked handles (~12 per update) and native memory.
        [Test, Integration] public static void Reading_the_battery_does_not_leak_handles()
        {
            if (!BatteryInfo.Read().Present) Assert.Skip("no battery on this machine");
            for (int i = 0; i < 20; i++) BatteryInfo.Read();   // warm up
            GC.Collect(); GC.WaitForPendingFinalizers();
            int before = Handles();
            for (int i = 0; i < 300; i++) BatteryInfo.Read();
            int growth = Handles() - before;
            Assert.True(growth < 30, "handles grew by " + growth + " over 300 reads");
        }

        [Test, Integration] public static void Drawing_icons_does_not_leak_gdi_objects()
        {
            IntPtr me = Process.GetCurrentProcess().Handle;
            for (int i = 0; i < 10; i++) DrawOne(i);
            uint before = GetGuiResources(me, 0);
            for (int i = 0; i < 500; i++) DrawOne(i);
            uint after = GetGuiResources(me, 0);
            Assert.True(after - before < 10 || after < before, "GDI objects grew from " + before + " to " + after);
        }

        // Runs the full update cycle (battery + CPU + compose + icon) for one simulated hour,
        // after a one-hour warm-up, and compares memory after forced garbage collections.
        // The warm-up matters: the first round grows by a few MB while the native heap and
        // GDI+ caches settle (measured: 3.3 MB, then 52 KB, then 0), which is not a leak.
        // The old WMI reader kept growing every round (~3.8 KB per read).
        [Test, Integration] public static void Full_update_cycle_does_not_leak_memory()
        {
            if (!BatteryInfo.Read().Present) Assert.Skip("no battery on this machine");
            CpuMeter cpu = new CpuMeter();
            Strings t = Strings.For("en");
            const int cycles = 1800;   // one hour at the default 2-second interval
            for (int i = 0; i < cycles; i++) Cycle(cpu, t);   // warm-up
            long before = PrivateAfterGc();
            for (int i = 0; i < cycles; i++) Cycle(cpu, t);
            long growthKb = (PrivateAfterGc() - before) / 1024;
            Assert.True(growthKb < 1024, "private memory grew by " + growthKb + " KB over " + cycles + " cycles");
        }

        static long PrivateAfterGc()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Process p = Process.GetCurrentProcess();
            p.Refresh();
            return p.PrivateMemorySize64;
        }

        static void Cycle(CpuMeter cpu, Strings t)
        {
            TrayDisplay d = TrayDisplay.Compose(BatteryInfo.Read(), cpu.Read(), t, CultureInfo.CurrentCulture);
            using (Bitmap bmp = IconRenderer.Render(d.Top, d.TopColor, d.Bottom, d.BottomColor))
            {
                IntPtr h = bmp.GetHicon();
                using (Icon icon = Icon.FromHandle(h)) { }
                DestroyIcon(h);
            }
        }

        static void DrawOne(int i)
        {
            using (Bitmap bmp = IconRenderer.Render(i.ToString(), TrayDisplay.Green, (i * 2).ToString(), TrayDisplay.Red))
            {
                IntPtr h = bmp.GetHicon();
                DestroyIcon(h);
            }
        }
    }
}
