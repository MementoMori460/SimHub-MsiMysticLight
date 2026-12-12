using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SimHub.MsiMysticLight;

namespace MysticLightProbe
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Any(a => string.Equals(a, "--test-mapper", StringComparison.OrdinalIgnoreCase)))
            {
                return RunMapperTests();
            }

            return RunHidTest();
        }

        private static int RunHidTest()
        {
            Console.WriteLine($"Process Is64Bit: {Environment.Is64BitProcess}");
            using var hid = new MsiHid185Controller();
            if (!hid.Connect(out string error))
            {
                Console.WriteLine($"HID Connect FAILED: {error}");
                return 1;
            }

            Console.WriteLine($"Connected HID Device: {hid.DevicePath}");
            byte[] orig = hid.GetOriginalReportCopy();
            PrintZonesSummary("Initial MCU state", orig);

            var zones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                MsiHid185Controller.ZoneAllSync
            };

            var sequence = new (string Name, byte R, byte G, byte B, bool VerifyReadback)[]
            {
                ("Green", 0, 255, 0, true),
                ("Yellow", 255, 220, 0, false),
                ("Blue", 0, 100, 255, false),
                ("Red", 255, 0, 0, true)
            };

            byte[] verifyBuf = new byte[MsiHid185Controller.ReportSize];
            foreach (var step in sequence)
            {
                bool ok = hid.ApplyColor(zones, step.R, step.G, step.B, out int err);
                Console.WriteLine($"Apply {step.Name} ({step.R},{step.G},{step.B}) => ok={ok}, win32={err}");
                if (!ok)
                {
                    hid.RestoreOriginal(out _);
                    return 2;
                }

                if (step.VerifyReadback)
                {
                    Thread.Sleep(40);
                    bool readOk = hid.ReadCurrentReport(verifyBuf, out int readErr);
                    Console.WriteLine($"  Readback ok={readOk} err={readErr} | ON_BOARD_LED=({verifyBuf[75]},{verifyBuf[76]},{verifyBuf[77]}) flags=0x{verifyBuf[78]:X2} | JRAINBOW1=({verifyBuf[32]},{verifyBuf[33]},{verifyBuf[34]}) | JRGB1=({verifyBuf[2]},{verifyBuf[3]},{verifyBuf[4]})");
                    if (!readOk || verifyBuf[75] != step.R || verifyBuf[76] != step.G || verifyBuf[77] != step.B)
                    {
                        Console.WriteLine("  WARNING: Readback did not match written RGB!");
                    }
                }

                Thread.Sleep(650);
            }

            bool restored = hid.RestoreOriginal(out int restoreErr);
            Console.WriteLine($"RestoreOriginal => ok={restored}, win32={restoreErr}");
            if (hid.ReadCurrentReport(verifyBuf, out _))
            {
                PrintZonesSummary("Restored MCU state", verifyBuf);
            }

            return restored ? 0 : 3;
        }

        private static void PrintZonesSummary(string title, byte[] buf)
        {
            if (buf == null || buf.Length < MsiHid185Controller.ReportSize) return;
            Console.WriteLine($"{title}:");
            Console.WriteLine($"  JRGB1       (1):  eff=0x{buf[1]:X2} RGB=({buf[2]},{buf[3]},{buf[4]}) flags=0x{buf[5]:X2} cf=0x{buf[9]:X2}");
            Console.WriteLine($"  JRAINBOW1  (31):  eff=0x{buf[31]:X2} RGB=({buf[32]},{buf[33]},{buf[34]}) flags=0x{buf[35]:X2} cf=0x{buf[39]:X2} leds={buf[41]}");
            Console.WriteLine($"  JRAINBOW2  (42):  eff=0x{buf[42]:X2} RGB=({buf[43]},{buf[44]},{buf[45]}) flags=0x{buf[46]:X2} cf=0x{buf[50]:X2} leds={buf[52]}");
            Console.WriteLine($"  ON_BOARD   (74):  eff=0x{buf[74]:X2} RGB=({buf[75]},{buf[76]},{buf[77]}) flags=0x{buf[78]:X2} cf=0x{buf[82]:X2}");
            Console.WriteLine($"  JRGB2     (134):  eff=0x{buf[134]:X2} RGB=({buf[135]},{buf[136]},{buf[137]}) flags=0x{buf[138]:X2} cf=0x{buf[142]:X2}");
        }

        private static int RunMapperTests()
        {
            var settings = new MsiMysticLightSettings();

            void AssertColor(string label, MappedColor actual, byte expR, byte expG, byte expB, bool expOff = false)
            {
                if (actual.R != expR || actual.G != expG || actual.B != expB || actual.IsFlashingOff != expOff)
                {
                    throw new InvalidOperationException(
                        $"FAIL [{label}]: expected ({expR},{expG},{expB},off={expOff}) got ({actual.R},{actual.G},{actual.B},off={actual.IsFlashingOff})");
                }
                Console.WriteLine($"PASS [{label}]: ({actual.R}, {actual.G}, {actual.B}) off={actual.IsFlashingOff}");
            }

            AssertColor("0% RPM", RpmColorMapper.Compute(0, false, 0, settings), 0, 255, 0);
            AssertColor("40% RPM", RpmColorMapper.Compute(40, false, 0, settings), 0, 255, 0);
            AssertColor("56% RPM (mid Low->Mid)", RpmColorMapper.Compute(56, false, 0, settings), 128, 238, 0);
            AssertColor("72% RPM (Yellow)", RpmColorMapper.Compute(72, false, 0, settings), 255, 220, 0);
            AssertColor("82% RPM (Orange)", RpmColorMapper.Compute(82, false, 0, settings), 255, 110, 0);
            AssertColor("92% RPM flash ON (t=0)", RpmColorMapper.Compute(92, false, 0, settings), 255, 0, 0, false);
            AssertColor("92% RPM flash OFF (t=100)", RpmColorMapper.Compute(92, false, 100, settings), 0, 0, 0, true);
            AssertColor("RedlineReached flag flash ON (t=200)", RpmColorMapper.Compute(75, true, 200, settings), 255, 0, 0, false);
            AssertColor("RedlineReached flag flash OFF (t=300)", RpmColorMapper.Compute(75, true, 300, settings), 0, 0, 0, true);

            settings.BrightnessPercent = 50.0;
            AssertColor("72% RPM @ 50% brightness", RpmColorMapper.Compute(72, false, 0, settings), 128, 110, 0);

            settings.RedlineFlashEnabled = false;
            settings.BrightnessPercent = 100.0;
            AssertColor("95% RPM steady redline", RpmColorMapper.Compute(95, false, 100, settings), 255, 0, 0, false);

            Console.WriteLine("All RpmColorMapper tests passed.");
            return 0;
        }
    }
}
