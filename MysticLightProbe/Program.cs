using System;
using System.Collections.Generic;
using System.Diagnostics;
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

            if (args.Any(a => string.Equals(a, "--benchmark", StringComparison.OrdinalIgnoreCase)))
            {
                return RunBenchmark();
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

        private static int RunBenchmark()
        {
            Console.WriteLine("=== MSI Mystic Light USB HID Benchmark ===");
            Console.WriteLine($"Logical CPUs: {Environment.ProcessorCount} | Is64BitProcess: {Environment.Is64BitProcess} | OS: {Environment.OSVersion}");

            using var hid = new MsiHid185Controller();
            if (!hid.Connect(out string error))
            {
                Console.WriteLine($"HID Connect FAILED: {error}");
                return 1;
            }

            Console.WriteLine($"Device: {hid.DevicePath}");
            var zones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                MsiHid185Controller.ZoneAllSync
            };
            var settings = new MsiMysticLightSettings();

            try
            {
                // Warmup JIT & USB pipeline
                for (int i = 0; i < 10; i++)
                {
                    var c = RpmColorMapper.Compute(40.0 + i * 5.0, false, i * 20L, settings);
                    hid.ApplyColor(zones, c.R, c.G, c.B, out _);
                    Thread.Sleep(15);
                }

                var profiles = new (int TargetHz, int FrameCount)[]
                {
                    (20, 100),  // 5s @ 20 Hz
                    (30, 300),  // 10s @ 30 Hz
                    (60, 300)   // 5s @ 60 Hz
                };

                Console.WriteLine();
                Console.WriteLine("Rate  | Frames | Ok  | Eff Hz | Avg ms | p50 ms | p95 ms | p99 ms | Max ms | CPU ms | 1-Core % | Total CPU % | KB/s");
                Console.WriteLine("------+--------+-----+--------+--------+--------+--------+--------+--------+--------+----------+-------------+------");

                var proc = Process.GetCurrentProcess();
                foreach (var p in profiles)
                {
                    var latenciesMs = new List<double>(p.FrameCount);
                    int okCount = 0;
                    double intervalMs = 1000.0 / p.TargetHz;

                    proc.Refresh();
                    TimeSpan cpuStart = proc.TotalProcessorTime;
                    var wallWatch = Stopwatch.StartNew();
                    var callWatch = new Stopwatch();

                    for (int frame = 0; frame < p.FrameCount; frame++)
                    {
                        double rpmPercent = 40.0 + ((frame % 52) * 1.0); // 40%..91% continuous sweep
                        MappedColor color = RpmColorMapper.Compute(rpmPercent, false, frame * 33L, settings);

                        callWatch.Restart();
                        bool ok = hid.ApplyColor(zones, color.R, color.G, color.B, out _);
                        callWatch.Stop();

                        if (ok) okCount++;
                        latenciesMs.Add(callWatch.Elapsed.TotalMilliseconds);

                        double nextTargetMs = (frame + 1) * intervalMs;
                        double remainingMs = nextTargetMs - wallWatch.Elapsed.TotalMilliseconds;
                        if (remainingMs >= 1.0)
                        {
                            Thread.Sleep((int)remainingMs);
                        }
                    }

                    wallWatch.Stop();
                    proc.Refresh();
                    TimeSpan cpuEnd = proc.TotalProcessorTime;

                    double wallMs = wallWatch.Elapsed.TotalMilliseconds;
                    double cpuMs = (cpuEnd - cpuStart).TotalMilliseconds;
                    double effHz = p.FrameCount / (wallMs / 1000.0);
                    double singleCorePct = (cpuMs / wallMs) * 100.0;
                    double totalCpuPct = (cpuMs / (wallMs * Environment.ProcessorCount)) * 100.0;
                    double kbps = (okCount * MsiHid185Controller.ReportSize) / 1024.0 / (wallMs / 1000.0);

                    latenciesMs.Sort();
                    double avgMs = latenciesMs.Average();
                    double p50Ms = Percentile(latenciesMs, 0.50);
                    double p95Ms = Percentile(latenciesMs, 0.95);
                    double p99Ms = Percentile(latenciesMs, 0.99);
                    double maxMs = latenciesMs[latenciesMs.Count - 1];

                    Console.WriteLine(
                        $"{p.TargetHz,3}Hz | {p.FrameCount,6} | {okCount,3} | {effHz,6:F1} | {avgMs,6:F3} | {p50Ms,6:F3} | {p95Ms,6:F3} | {p99Ms,6:F3} | {maxMs,6:F3} | {cpuMs,6:F1} | {singleCorePct,7:F2}% | {totalCpuPct,10:F3}% | {kbps,4:F2}");
                }
            }
            finally
            {
                bool restored = hid.RestoreOriginal(out int restoreErr);
                Console.WriteLine();
                Console.WriteLine($"RestoreOriginal => ok={restored}, win32={restoreErr}");
            }

            return 0;
        }

        private static double Percentile(List<double> sorted, double p)
        {
            if (sorted.Count == 0) return 0.0;
            int idx = (int)Math.Ceiling(p * sorted.Count) - 1;
            if (idx < 0) idx = 0;
            if (idx >= sorted.Count) idx = sorted.Count - 1;
            return sorted[idx];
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
