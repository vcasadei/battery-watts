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
using System.Windows.Forms;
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
            // TestEnv deletes its own keys; remove the (now empty) parent too.
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\BatteryWatts.Tests", false);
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

    static class GpuMeterTests
    {
        [Test] public static void Luid_name_matches_the_counter_instance_format()
        {
            Assert.Equal("luid_0x00000000_0x00013BA4", GpuMeter.LuidName(0x13BA4), "low part");
            Assert.Equal("luid_0x00000001_0xFFFFFFFF", GpuMeter.LuidName(0x1FFFFFFFFL), "high part");
        }
        [Test] public static void Instances_match_by_luid_ignoring_case()
        {
            string[] nv = { "luid_0x00000000_0x00013BA4" };
            Assert.True(GpuMeter.Matches("pid_1234_luid_0x00000000_0x00013ba4_phys_0_eng_0_engtype_3D", nv), "same adapter");
            Assert.False(GpuMeter.Matches("pid_1234_luid_0x00000000_0x0001379d_phys_0_eng_0_engtype_3D", nv), "intel adapter");
            Assert.False(GpuMeter.Matches(null, nv), "null");
            Assert.False(GpuMeter.Matches("", nv), "empty");
        }
        [Test] public static void Nvml_milliwatts_become_watts_and_absurd_values_are_dropped()
        {
            Assert.Near(6.13, Nvml.Watts(6130).Value, 1e-9, "6130 mW");
            Assert.Near(0, Nvml.Watts(0).Value, 0, "zero");
            Assert.Null(Nvml.Watts(749673), "the garbage first reading seen after init");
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
        [Test] public static void Watts_drop_the_decimal_from_100_up()
        {
            Assert.Equal("99.9", TrayDisplay.Watts(99.9, En), "below 100");
            Assert.Equal("99.9", TrayDisplay.Watts(99.94, En), "rounds down to 99.9");
            Assert.Equal("100", TrayDisplay.Watts(99.96, En), "rounds up to 100");
            Assert.Equal("100", TrayDisplay.Watts(100, En), "exactly 100");
            Assert.Equal("123", TrayDisplay.Watts(123.4, Br), "pt-BR");
            TrayDisplay d = TrayDisplay.Compose(Bat(true, 104.6, 0), 80.0, 45.3, T, En);
            Assert.Equal("105", d.Top, "green");
            Assert.Equal("125", d.Bottom, "red");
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
        [Test] public static void Plugged_in_red_adds_the_gpu_power()
        {
            TrayDisplay d = TrayDisplay.Compose(Bat(true, 6.313, 0), 22.46, 40.0, T, En);
            Assert.Equal("62.5", d.Bottom, "cpu + gpu");
            Assert.False(d.BottomIsWholePc, "not whole pc");
            Assert.Equal("In: 6.3 W | Out: 62.5 W (CPU+GPU) | 50%", d.Tooltip, "tooltip");
        }
        [Test] public static void Idle_gpu_still_says_cpu_plus_gpu()
        {
            TrayDisplay d = TrayDisplay.Compose(Bat(true, 1, 0), 10, 0, T, En);
            Assert.Equal("10.0", d.Bottom, "bottom");
            Assert.True(d.Tooltip.Contains("(CPU+GPU)"), "label");
        }
        [Test] public static void Without_a_gpu_reading_it_is_cpu_only()
        {
            TrayDisplay d = TrayDisplay.Compose(Bat(true, 1, 0), 10, null, T, En);
            Assert.True(d.Tooltip.Contains("(CPU only)"), "label");
            d = TrayDisplay.Compose(Bat(true, 1, 0), 10, -1, T, En);
            Assert.True(d.Tooltip.Contains("(CPU only)"), "negative gpu ignored");
        }
        [Test] public static void Gpu_is_never_added_to_the_whole_pc_figure_or_shown_without_cpu()
        {
            TrayDisplay d = TrayDisplay.Compose(Bat(false, 0, 12.5), 30, 40, T, En);
            Assert.Equal("12.5", d.Bottom, "battery discharge already includes the gpu");
            d = TrayDisplay.Compose(Bat(true, 1, 0), null, 40, T, En);
            Assert.Equal("--", d.Bottom, "no cpu meter: measuring");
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
                        TrayDisplay d = TrayDisplay.Compose(Bat(online, 999.9, 999.9), 999.9, 999.9, Strings.For(code), c);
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
                Assert.Equal(8, IconRenderer.FitFontSize(g, "8888888888"), "never smaller than 8 px");
                using (Font f = new Font("Segoe UI", big, FontStyle.Bold, GraphicsUnit.Pixel))
                    Assert.True(g.MeasureString("999,9", f, 100, StringFormat.GenericTypographic).Width <= IconRenderer.MaxTextWidth, "fits");
            }
        }
    }

    // ===================================================== environment-bound units
    // These exercise the code that touches files, the registry, PDH, device enumeration and
    // Windows Forms. They never touch the real settings: AppPaths points at a temp folder and
    // at HKCU\Software\BatteryWatts.Tests\<guid>, both deleted afterwards.

    sealed class TestEnv : IDisposable
    {
        const string TestRoot = @"Software\BatteryWatts.Tests";
        readonly string oldDir = AppPaths.SettingsDir, oldExe = AppPaths.ExePath;
        readonly bool oldPackaged = AppPaths.Packaged;
        readonly Microsoft.Win32.RegistryKey oldHive = AppPaths.UserHive;
        public readonly string Dir, KeyName;
        public readonly Microsoft.Win32.RegistryKey Hive;

        public TestEnv()
        {
            Dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "BatteryWatts.Tests." + Guid.NewGuid().ToString("N"));
            KeyName = TestRoot + @"\" + Guid.NewGuid().ToString("N");
            Hive = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(KeyName);
            AppPaths.SettingsDir = Dir;
            AppPaths.UserHive = Hive;
            AppPaths.ExePath = System.Reflection.Assembly.GetExecutingAssembly().Location;   // a real exe with an icon
        }

        // Adds a Windows 11 tray-icon entry, like Explorer does.
        public Microsoft.Win32.RegistryKey AddTrayEntry(string id, string exePath)
        {
            Microsoft.Win32.RegistryKey k = Hive.CreateSubKey(TrayVisibility.Root + @"\" + id);
            k.SetValue("ExecutablePath", exePath);
            return k;
        }

        public void Dispose()
        {
            AppPaths.SettingsDir = oldDir; AppPaths.UserHive = oldHive; AppPaths.ExePath = oldExe; AppPaths.Packaged = oldPackaged;
            Hive.Dispose();
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(KeyName, false);
            if (System.IO.Directory.Exists(Dir)) System.IO.Directory.Delete(Dir, true);
        }
    }

    static class SettingsStorageTests
    {
        [Test] public static void Load_without_a_file_gives_defaults()
        {
            using (new TestEnv())
            {
                Settings s = Settings.Load();
                Assert.Equal("auto", s.Language, "language");
                Assert.Equal(2, s.IntervalSeconds, "interval");
            }
        }
        [Test] public static void Save_creates_the_folder_and_Load_reads_it_back()
        {
            using (TestEnv env = new TestEnv())
            {
                new Settings { Language = "es", IntervalSeconds = 5, AlwaysShow = false }.Save();
                Assert.True(System.IO.File.Exists(System.IO.Path.Combine(env.Dir, "settings.ini")), "file written");
                Settings s = Settings.Load();
                Assert.Equal("es", s.Language, "language");
                Assert.Equal(5, s.IntervalSeconds, "interval");
                Assert.False(s.AlwaysShow, "always show");
            }
        }
        [Test] public static void Load_of_a_locked_file_gives_defaults()
        {
            using (new TestEnv())
            {
                new Settings { Language = "pt" }.Save();
                using (new System.IO.FileStream(Settings.FilePath, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
                    Assert.Equal("auto", Settings.Load().Language, "defaults while locked");
            }
        }
        [Test] public static void Start_with_Windows_writes_and_removes_the_quoted_exe_path()
        {
            using (TestEnv env = new TestEnv())
            {
                Assert.False(Settings.StartWithWindows, "off by default");
                Settings.StartWithWindows = true;
                Assert.True(Settings.StartWithWindows, "on");
                using (Microsoft.Win32.RegistryKey run = env.Hive.OpenSubKey(Settings.RunKey))
                    Assert.Equal("\"" + AppPaths.ExePath + "\"", (string)run.GetValue(Settings.RunValue), "value");
                Settings.StartWithWindows = false;
                Assert.False(Settings.StartWithWindows, "off again");
                Settings.StartWithWindows = false;   // removing twice is harmless
            }
        }
        [Test] public static void Refresh_points_startup_at_the_moved_exe_only_when_enabled()
        {
            using (TestEnv env = new TestEnv())
            {
                Settings.RefreshStartupPath();
                Assert.False(Settings.StartWithWindows, "not enabled by a refresh");
                Settings.StartWithWindows = true;
                AppPaths.ExePath = @"D:\Moved\BatteryWatts.exe";
                Settings.RefreshStartupPath();
                using (Microsoft.Win32.RegistryKey run = env.Hive.OpenSubKey(Settings.RunKey))
                    Assert.Equal("\"D:\\Moved\\BatteryWatts.exe\"", (string)run.GetValue(Settings.RunValue), "updated path");
            }
        }
    }

    static class TrayVisibilityRegistryTests
    {
        [Test] public static void Not_supported_without_the_windows_11_key()
        {
            using (new TestEnv())
            {
                Assert.False(TrayVisibility.Supported, "supported");
                Assert.False(TrayVisibility.Apply(true), "apply finds nothing");
                Assert.False(TrayVisibility.TryApply(true), "tryapply finds nothing");
            }
        }
        [Test] public static void Promotes_and_demotes_only_this_apps_entry()
        {
            using (TestEnv env = new TestEnv())
            {
                Microsoft.Win32.RegistryKey other = env.AddTrayEntry("1", @"C:\Windows\explorer.exe");
                Microsoft.Win32.RegistryKey mine = env.AddTrayEntry("2", AppPaths.ExePath);
                Assert.True(TrayVisibility.Supported, "supported");
                Assert.True(TrayVisibility.Apply(true), "found");
                Assert.Equal(1, (int)mine.GetValue("IsPromoted"), "promoted");
                Assert.True(other.GetValue("IsPromoted") == null, "other app untouched");
                Assert.True(TrayVisibility.TryApply(true), "already promoted: still found");
                Assert.True(TrayVisibility.Apply(false), "demote");
                Assert.Equal(0, (int)mine.GetValue("IsPromoted"), "demoted");
                other.Dispose(); mine.Dispose();
            }
        }
        [Test] public static void Registry_errors_never_reach_the_caller()
        {
            using (TestEnv env = new TestEnv())
            using (Microsoft.Win32.RegistryKey mine = env.AddTrayEntry("mine", AppPaths.ExePath))
            {
                string me = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
                System.Security.AccessControl.RegistryAccessRule deny = new System.Security.AccessControl.RegistryAccessRule(
                    me, System.Security.AccessControl.RegistryRights.SetValue, System.Security.AccessControl.AccessControlType.Deny);
                System.Security.AccessControl.RegistrySecurity sec = mine.GetAccessControl();
                sec.AddAccessRule(deny);
                mine.SetAccessControl(sec);
                try
                {
                    Assert.False(TrayVisibility.TryApply(true), "access denied is swallowed");
                }
                finally
                {
                    sec.RemoveAccessRule(deny);
                    mine.SetAccessControl(sec);
                }
            }
        }
        [Test] public static void Store_build_never_writes_the_tray_entry()
        {
            using (TestEnv env = new TestEnv())
            using (Microsoft.Win32.RegistryKey mine = env.AddTrayEntry("mine", AppPaths.ExePath))
            {
                AppPaths.Packaged = true;
                Assert.False(TrayVisibility.Supported, "not supported when packaged");
                Assert.False(TrayVisibility.Apply(true), "apply does nothing");
                Assert.True(mine.GetValue("IsPromoted") == null, "entry untouched");
            }
        }
        [Test] public static void Root_without_this_app_returns_false()
        {
            using (TestEnv env = new TestEnv())
            {
                env.AddTrayEntry("1", @"C:\Windows\explorer.exe").Dispose();
                Assert.False(TrayVisibility.Apply(true), "not found");
            }
        }
    }

    static class CpuMeterPlumbingTests
    {
        [Test] public static void Missing_counter_means_unavailable()
        {
            CpuMeter m = new CpuMeter(@"\No Such Counter Set(x)\Nothing", @"\No Such Counter Set(x)\Nothing");
            Assert.False(m.Available, "available");
            Assert.True(m.Read() == null, "read");
        }
        [Test] public static void Reads_through_pdh_with_counters_every_machine_has()
        {
            // Two monotonically increasing counters stand in for RAPL energy and time.
            CpuMeter m = new CpuMeter(@"\System\Context Switches/sec", @"\System\System Calls/sec");
            Assert.True(m.Available, "available");
            Assert.True(m.Read() == null, "first sample has nothing to compare with");
            Thread.Sleep(300);
            Assert.True(m.Read().HasValue, "second sample gives a value");
        }
        [Test] public static void Default_meter_constructs_on_any_machine()
        {
            CpuMeter m = new CpuMeter();
            m.Read();   // null without RAPL; a number with it. Must not throw either way.
        }
    }

    static class GpuMeterPlumbingTests
    {
        // Processor counters stand in for "GPU Engine": every machine has them, and the
        // _Total instance is always busy, while no instance contains "nothing-matches".
        const string Busy = @"\Processor(*)\% Processor Time";

        // Keeps the processor busy so _Total is surely above zero at the next read.
        static void Spin()
        {
            DateTime until = DateTime.UtcNow.AddMilliseconds(200);
            while (DateTime.UtcNow < until) { }
        }

        [Test] public static void Unavailable_without_nvidia_adapters_nvml_or_counter()
        {
            int calls = 0;
            Func<double?> power = delegate { calls++; return 5; };
            Assert.False(new GpuMeter(Busy, new string[0], true, power).Available, "no nvidia adapter");
            Assert.False(new GpuMeter(Busy, new[] { "_total" }, false, power).Available, "no nvml.dll");
            GpuMeter missing = new GpuMeter(@"\No Such Counter Set(*)\Nothing", new[] { "_total" }, true, power);
            Assert.False(missing.Available, "no counter");
            Assert.True(missing.Read() == null, "read");
            Assert.Equal(0, calls, "nvml never asked");
        }
        [Test] public static void Busy_adapter_is_read_through_nvml()
        {
            int calls = 0;
            GpuMeter m = new GpuMeter(Busy, new[] { "_total" }, true, delegate { calls++; return 42.5; });
            Assert.True(m.Available, "available");
            Spin();
            Assert.Near(42.5, m.Read().Value, 0, "watts from nvml");
            Assert.Equal(1, calls, "asked once");
        }
        [Test] public static void A_single_failed_nvml_reading_repeats_the_last_good_one()
        {
            Queue<double?> answers = new Queue<double?>(new double?[] { 30, null, null, 20 });
            GpuMeter m = new GpuMeter(Busy, new[] { "_total" }, true, delegate { return answers.Dequeue(); });
            Spin(); Assert.Near(30, m.Read().Value, 0, "good");
            Spin(); Assert.Near(30, m.Read().Value, 0, "one failure: previous value");
            Spin(); Assert.True(m.Read() == null, "two failures in a row: unknown");
            Spin(); Assert.Near(20, m.Read().Value, 0, "recovers");
        }
        [Test] public static void Idle_adapter_reads_zero_without_waking_the_gpu()
        {
            int calls = 0;
            GpuMeter m = new GpuMeter(Busy, new[] { "nothing-matches" }, true, delegate { calls++; return 42.5; });
            Thread.Sleep(200);
            Assert.Near(0, m.Read().Value, 0, "idle is 0 W");
            Assert.Equal(0, calls, "nvml not asked");
        }
        [Test] public static void Nvidia_adapters_are_found_in_the_directx_registry()
        {
            using (TestEnv env = new TestEnv())
            {
                Assert.Equal(0, GpuMeter.NvidiaLuids(env.Hive).Length, "no DirectX key");
                using (Microsoft.Win32.RegistryKey dx = env.Hive.CreateSubKey(GpuMeter.DirectXKey))
                {
                    Action<string, int, long> add = delegate (string name, int vendor, long luid)
                    {
                        using (Microsoft.Win32.RegistryKey k = dx.CreateSubKey(name))
                        {
                            k.SetValue("VendorId", vendor, Microsoft.Win32.RegistryValueKind.DWord);
                            k.SetValue("AdapterLuid", luid, Microsoft.Win32.RegistryValueKind.QWord);
                        }
                    };
                    add("{a}", 0x8086, 0x1379D);
                    add("{b}", 0x10DE, 0x13BA4);
                    add("{c}", 0x10DE, 0x13BA4);   // duplicate entry
                    dx.CreateSubKey("{d}").Dispose();   // no values
                }
                string[] got = GpuMeter.NvidiaLuids(env.Hive);
                Assert.Equal(1, got.Length, "one nvidia adapter");
                Assert.Equal("luid_0x00000000_0x00013BA4", got[0], "luid");
            }
        }
        [Test] public static void Nvml_never_throws()
        {
            // No NVIDIA driver (CI): null, and every later call gives up at once. With one: watts.
            double? w = Nvml.ReadWatts();
            Assert.True(w == null || (w.Value >= 0 && w.Value < Nvml.MaxWatts), "nvml " + w);
            Nvml.ReadWatts();
        }
        [Test] public static void Default_meter_constructs_on_any_machine()
        {
            new GpuMeter().Read();   // null without NVIDIA; 0 or watts with it. Must not throw.
            new SystemPowerSource().ReadGpu();
        }
    }

    static class BatteryDriverTests
    {
        static readonly Guid DiskInterface = new Guid("53F56307-B6BF-11D0-94F2-00A0C91EFB8B");

        static BatteryReading Sys(long rate) { return new BatteryReading { Online = true, Charging = true, ChargeRate = rate, Remaining = 1, Full = 2 }; }

        [Test] public static void Keeps_system_batteries_skips_others_and_retries_after_errors()
        {
            BatteryDriver.ResetCache();
            int enumerations = 0;
            Func<List<string>> enumerate = delegate { enumerations++; return new List<string> { "ok", "ups", "broken" }; };
            BatteryDriver.DeviceReader read = delegate (string p, out BatteryReading r, out bool system)
            {
                r = Sys(5000); system = p == "ok";
                return p != "broken";
            };
            List<BatteryReading> got = BatteryDriver.ReadAll(enumerate, read);
            Assert.Equal(1, got.Count, "only the system battery");
            BatteryDriver.ReadAll(enumerate, read);
            Assert.Equal(2, enumerations, "a failed read forces a new enumeration");
            BatteryDriver.ResetCache();
        }
        [Test] public static void Paths_are_cached_while_reads_succeed()
        {
            BatteryDriver.ResetCache();
            int enumerations = 0;
            Func<List<string>> enumerate = delegate { enumerations++; return new List<string> { "ok" }; };
            BatteryDriver.DeviceReader read = delegate (string p, out BatteryReading r, out bool system) { r = Sys(1); system = true; return true; };
            BatteryDriver.ReadAll(enumerate, read);
            BatteryDriver.ReadAll(enumerate, read);
            Assert.Equal(1, enumerations, "enumerated once");
            BatteryDriver.ResetCache();
        }
        [Test] public static void Enumerates_device_interfaces()
        {
            Assert.True(BatteryDriver.EnumeratePaths(DiskInterface).Count > 0, "every machine has a disk");
            Assert.Equal(0, BatteryDriver.EnumeratePaths(Guid.NewGuid()).Count, "unknown class");
        }
        [Test] public static void Reading_a_device_that_is_not_a_battery_fails_cleanly()
        {
            BatteryReading r; bool system;
            Assert.False(BatteryDriver.TryRead(@"\\.\NoSuchDevice", out r, out system), "missing device");
            Assert.False(BatteryDriver.TryRead(BatteryDriver.EnumeratePaths(DiskInterface)[0], out r, out system), "a disk has no battery tag");
            Assert.False(system, "not a system battery");
        }
        [Test] public static void ReadAll_and_Read_work_on_any_machine()
        {
            BatteryDriver.ResetCache();
            BatteryInfo b = BatteryInfo.Read();   // no battery on CI: not present; laptop: present
            Assert.True(b != null, "info");
            Assert.True(new SystemPowerSource().ReadBattery() != null, "system source");
            BatteryDriver.ResetCache();
        }
    }

    class FakePower : IPowerSource
    {
        public BatteryInfo Battery = new BatteryInfo { Present = true, Online = true, InW = 6.3, Remaining = 50, Full = 100 };
        public double? Cpu = 12.5, Gpu = null;
        public int GpuReads;
        public bool Throw;
        public BatteryInfo ReadBattery() { if (Throw) throw new InvalidOperationException("boom"); return Battery; }
        public double? ReadCpu() { return Cpu; }
        public double? ReadGpu() { GpuReads++; return Gpu; }
    }

    static class ProgramTests
    {
        static string Unique(string kind) { return @"Local\BatteryWatts.Tests." + kind + "." + Guid.NewGuid().ToString("N"); }

        [Test] public static void Signal_returns_false_when_nothing_is_running()
        {
            Assert.False(BatteryWatts.Program.SignalRunningInstance(Unique("event")), "no listener");
        }
        [Test] public static void Second_launch_signals_the_running_copy_and_exits()
        {
            string mutex = Unique("mutex"), evName = Unique("event");
            using (EventWaitHandle ev = new EventWaitHandle(false, EventResetMode.AutoReset, evName))
            using (Mutex running = new Mutex(true, mutex))
            {
                bool started = BatteryWatts.Program.Run(mutex, evName, delegate { throw new Exception("must not start"); });
                Assert.False(started, "did not start");
                Assert.True(ev.WaitOne(0), "running copy was signalled");
            }
        }
        [Test] public static void First_launch_runs_the_app_until_it_exits()
        {
            bool created = false;
            bool started = BatteryWatts.Program.Run(Unique("mutex"), Unique("event"), delegate
            {
                created = true;
                ApplicationContext ctx = new ApplicationContext();
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer { Interval = 10 };
                t.Tick += delegate { t.Stop(); ctx.ExitThread(); };
                t.Start();
                return ctx;
            });
            Assert.True(started && created, "ran");
        }
    }

    static class TrayAppTests
    {
        static TrayApp NewApp(FakePower p, string evName) { return new TrayApp(p, evName, 10); }
        static string Unique() { return @"Local\BatteryWatts.Tests.event." + Guid.NewGuid().ToString("N"); }

        static void Raise(object target, string method)
        {
            target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, new object[] { EventArgs.Empty });
        }

        [Test] public static void Starts_with_saved_language_and_shows_readings()
        {
            using (new TestEnv())
            {
                new Settings { Language = "pt", IntervalSeconds = 5 }.Save();
                TrayApp app = NewApp(new FakePower(), Unique());
                try
                {
                    Assert.Equal("Sair", app.miExit.Text, "menu language");
                    Assert.Equal(5000, app.timer.Interval, "interval");
                    Assert.True(app.tray.Visible, "icon shown");
                    Assert.True(app.tray.Icon != null, "icon drawn");
                    Assert.Equal(TrayDisplay.Watts(12.5, CultureInfo.CurrentCulture), app.lastDisplay.Bottom, "cpu number shown");
                    Assert.Equal(TrayDisplay.Watts(6.3, CultureInfo.CurrentCulture), app.lastDisplay.Top, "charge number shown");
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void Plugged_in_adds_the_gpu_and_on_battery_does_not_read_it()
        {
            using (new TestEnv())
            {
                FakePower p = new FakePower { Gpu = 30 };
                TrayApp app = NewApp(p, Unique());
                try
                {
                    Assert.Equal(TrayDisplay.Watts(42.5, CultureInfo.CurrentCulture), app.lastDisplay.Bottom, "cpu + gpu");
                    p.Battery = new BatteryInfo { Present = true, Online = false, OutW = 15, Remaining = 50, Full = 100 };
                    int reads = p.GpuReads;
                    app.UpdateTray();
                    Assert.Equal(TrayDisplay.Watts(15, CultureInfo.CurrentCulture), app.lastDisplay.Bottom, "whole pc");
                    Assert.Equal(reads, p.GpuReads, "gpu not read on battery");
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void A_failing_reading_shows_question_marks()
        {
            using (new TestEnv())
            {
                FakePower p = new FakePower();
                TrayApp app = NewApp(p, Unique());
                try
                {
                    p.Throw = true;
                    app.UpdateTray();
                    Assert.Equal("?", app.lastDisplay.Top, "error state");
                    Raise(app.timer, "OnTick");   // the timer path does the same
                    Assert.Equal("?", app.lastDisplay.Top, "error state from timer");
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void Applying_settings_saves_them_and_updates_everything()
        {
            using (TestEnv env = new TestEnv())
            {
                TrayApp app = NewApp(new FakePower(), Unique());
                try
                {
                    app.Apply(new Settings { Language = "es", IntervalSeconds = 10, AlwaysShow = false }, true);
                    Assert.Equal("Salir", app.miExit.Text, "menu language");
                    Assert.Equal(10000, app.timer.Interval, "interval");
                    Assert.Equal("es", Settings.Load().Language, "saved");
                    Assert.True(Settings.StartWithWindows, "startup enabled");
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void Applying_still_works_when_the_settings_cannot_be_saved()
        {
            using (TestEnv env = new TestEnv())
            {
                TrayApp app = NewApp(new FakePower(), Unique());
                try
                {
                    System.IO.File.WriteAllText(env.Dir + ".blocker", "");
                    AppPaths.SettingsDir = env.Dir + ".blocker";   // a file where the folder should be
                    app.Apply(new Settings { Language = "en" }, false);
                    Assert.Equal("Exit", app.miExit.Text, "applied anyway");
                    System.IO.File.Delete(env.Dir + ".blocker");
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void Settings_window_OK_applies_and_Cancel_does_not()
        {
            using (new TestEnv())
            {
                TrayApp app = NewApp(new FakePower(), Unique());
                try
                {
                    app.ShowDialog = delegate (SettingsForm f)
                    {
                        app.ShowSettings();   // a second request while open just activates it
                        f.Show();
                        f.cbLanguage.SelectedIndex = 2;   // Português
                        f.cbInterval.SelectedIndex = 0;   // 1 s
                        f.btnSave.PerformClick();
                        return DialogResult.OK;
                    };
                    app.miSettings.PerformClick();
                    Assert.Equal("Sair", app.miExit.Text, "applied");
                    Assert.Equal(1000, app.timer.Interval, "interval");
                    Assert.True(app.openForm == null, "form released");

                    app.ShowDialog = delegate (SettingsForm f) { f.cbLanguage.SelectedIndex = 1; return DialogResult.Cancel; };
                    Raise(app.tray, "OnDoubleClick");
                    Assert.Equal("Sair", app.miExit.Text, "cancel changes nothing");
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void Second_launch_opens_the_settings_window()
        {
            using (new TestEnv())
            {
                string evName = Unique();
                TrayApp app = NewApp(new FakePower(), evName);
                try
                {
                    bool opened = false;
                    app.ShowDialog = delegate { opened = true; return DialogResult.Cancel; };
                    Assert.True(BatteryWatts.Program.SignalRunningInstance(evName), "signalled");
                    DateTime until = DateTime.UtcNow.AddSeconds(5);
                    while (!opened && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(10); }
                    Assert.True(opened, "settings opened by the second launch");
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void Taskbar_visibility_is_applied_when_windows_registers_the_icon()
        {
            using (TestEnv env = new TestEnv())
            {
                env.AddTrayEntry("other", @"C:\Windows\explorer.exe").Dispose();   // Windows 11 key exists
                TrayApp app = NewApp(new FakePower(), Unique());
                try
                {
                    Assert.True(app.visibilityTimer.Enabled, "waiting for the entry");
                    app.RetryVisibility();
                    Assert.True(app.visibilityTimer.Enabled, "still waiting");
                    Microsoft.Win32.RegistryKey mine = env.AddTrayEntry("mine", AppPaths.ExePath);
                    Raise(app.visibilityTimer, "OnTick");
                    Assert.False(app.visibilityTimer.Enabled, "done");
                    Assert.Equal(1, (int)mine.GetValue("IsPromoted"), "promoted");
                    mine.Dispose();
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void Visibility_retries_give_up_after_a_minute()
        {
            using (TestEnv env = new TestEnv())
            {
                env.AddTrayEntry("other", @"C:\Windows\explorer.exe").Dispose();
                TrayApp app = NewApp(new FakePower(), Unique());
                try
                {
                    for (int i = 0; i < 30; i++) app.RetryVisibility();
                    Assert.False(app.visibilityTimer.Enabled, "gave up");
                }
                finally { app.ExitThread(); }
            }
        }
        [Test] public static void Exit_removes_the_icon()
        {
            using (new TestEnv())
            {
                TrayApp app = NewApp(new FakePower(), Unique());
                app.miExit.PerformClick();
                Assert.False(app.timer.Enabled, "timer stopped");
            }
        }
        [Test] public static void Default_constructor_uses_the_real_sources()
        {
            using (new TestEnv())
            {
                // Uses the real battery/CPU and the real event name, so a running Battery Watts
                // would receive nothing: the listener only waits on the event.
                TrayApp app = new TrayApp();
                app.ExitThread();
            }
        }
    }

    static class SettingsFormTests
    {
        static SettingsForm Open(Settings s)
        {
            SettingsForm f = new SettingsForm(s);
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-5000, -5000);
            return f;
        }

        [Test] public static void Shows_current_settings_in_their_language()
        {
            using (TestEnv env = new TestEnv())
            {
                Settings.StartWithWindows = true;
                using (SettingsForm f = Open(new Settings { Language = "pt", IntervalSeconds = 5, AlwaysShow = false }))
                {
                    Assert.Equal(Strings.For("pt").SettingsTitle, f.Text, "title");
                    Assert.Equal(2, f.cbLanguage.SelectedIndex, "language");
                    Assert.Equal(2, f.cbInterval.SelectedIndex, "5 s");
                    Assert.True(f.chkStartup.Checked, "startup from registry");
                    Assert.False(f.chkAlwaysShow.Checked, "always show");
                    Assert.True(f.StartWithWindows, "exposed");
                }
            }
        }
        [Test] public static void Store_build_links_to_the_taskbar_settings_instead_of_the_checkbox()
        {
            using (new TestEnv())
            {
                AppPaths.Packaged = true;
                using (SettingsForm f = Open(new Settings { Language = "pt", AlwaysShow = false }))
                {
                    string opened = null;
                    f.OpenUri = delegate (string uri) { opened = uri; };
                    Assert.True(f.lnkTaskbar.Parent != null, "link on the form");
                    Assert.True(f.chkAlwaysShow.Parent == null, "checkbox not on the form");
                    Assert.Equal(Strings.For("pt").ShowOnTaskbar, f.lnkTaskbar.Text, "link text");
                    typeof(LinkLabel).GetMethod("OnLinkClicked", BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(f.lnkTaskbar, new object[] { new LinkLabelLinkClickedEventArgs(f.lnkTaskbar.Links[0]) });
                    Assert.Equal(SettingsForm.TaskbarSettingsUri, opened, "opens taskbar settings");
                    f.Show();   // buttons only click while visible
                    f.btnSave.PerformClick();
                    Assert.False(f.Result.AlwaysShow, "saved value kept");
                }
            }
        }
        [Test] public static void Unknown_values_fall_back_to_the_first_option()
        {
            using (new TestEnv())
            using (SettingsForm f = Open(new Settings { Language = "xx", IntervalSeconds = 7 }))
            {
                Assert.Equal(0, f.cbLanguage.SelectedIndex, "automatic");
                Assert.Equal(0, f.cbInterval.SelectedIndex, "first interval");
            }
        }
        [Test] public static void Picking_a_language_relabels_the_window_and_widens_the_lists()
        {
            using (new TestEnv())
            using (SettingsForm f = Open(new Settings { Language = "en" }))
            {
                f.cbLanguage.SelectedIndex = 2;   // before the window loads: no resizing yet
                Assert.Equal(Strings.For("pt").Save, f.btnSave.Text, "relabelled");
                f.Show();
                Application.DoEvents();
                int w = TextRenderer.MeasureText(Strings.For("pt").Automatic, f.cbLanguage.Font).Width;
                Assert.True(f.cbLanguage.Width > w, "list wide enough for '" + Strings.For("pt").Automatic + "'");
                f.cbLanguage.SelectedIndex = 3;
                Assert.Equal(Strings.For("es").Cancel, f.btnCancel.Text, "relabelled after load");
                Assert.Equal(f.cbLanguage.Width, f.cbInterval.Width, "lists aligned");
                f.Close();
            }
        }
        [Test] public static void Save_builds_the_new_settings()
        {
            using (new TestEnv())
            using (SettingsForm f = Open(new Settings()))
            {
                f.Show();   // buttons only click while visible
                f.cbLanguage.SelectedIndex = 3;
                f.cbInterval.SelectedIndex = 3;
                f.chkAlwaysShow.Checked = false;
                f.btnSave.PerformClick();
                Assert.Equal("es", f.Result.Language, "language");
                Assert.Equal(10, f.Result.IntervalSeconds, "interval");
                Assert.False(f.Result.AlwaysShow, "always show");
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

        [Test, Integration] public static void Real_nvidia_gpu_gives_sane_watts()
        {
            if (!Nvml.Installed || GpuMeter.NvidiaLuids(Microsoft.Win32.Registry.LocalMachine).Length == 0)
                Assert.Skip("no NVIDIA GPU on this machine");
            // Asks NVML directly (this wakes the GPU, which is fine in a test).
            // A reading can fail while the GPU wakes up: allow a few tries.
            double? w = null;
            for (int i = 0; i < 5 && !w.HasValue; i++) { w = Nvml.ReadWatts(); if (!w.HasValue) Thread.Sleep(500); }
            Assert.True(w.HasValue, "nvml reading");
            Assert.True(w.Value >= 0 && w.Value < Nvml.MaxWatts, "gpu watts " + w);
            GpuMeter m = new GpuMeter();
            Assert.True(m.Available, "meter available");
            Thread.Sleep(500);
            double? gated = m.Read();
            Assert.True(gated.HasValue && gated.Value >= 0 && gated.Value < Nvml.MaxWatts, "gated reading " + gated);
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
