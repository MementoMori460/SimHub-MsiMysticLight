using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SimHub.MsiMysticLight
{
    public sealed class HidZoneOption
    {
        public string Key { get; }
        public string Label { get; }
        public bool IsAllSync { get; }

        public HidZoneOption(string key, string label, bool isAllSync = false)
        {
            Key = key;
            Label = label;
            IsAllSync = isAllSync;
        }
    }

    public sealed class MsiHid185Controller : IDisposable
    {
        public const int ReportSize = 185;
        public const byte ReportId = 0x52;

        public const string ZoneAllSync = "HID:ALL_SYNC";
        public const string ZoneJRainbow1 = "HID:JRAINBOW1";
        public const string ZoneJRainbow2 = "HID:JRAINBOW2";
        public const string ZoneJRgb1 = "HID:JRGB1";
        public const string ZoneJRgb2 = "HID:JRGB2";
        public const string ZoneOnboard = "HID:ONBOARD";

        // Offsets in 185-byte MSI MS-7D25 Feature Report 0x52
        private const int OffJRgb1 = 1;
        private const int OffJPipe1 = 11;
        private const int OffJPipe2 = 21;
        private const int OffJRainbow1 = 31;
        private const int OffJRainbow2 = 42;
        private const int OffJCorsair = 53;
        private const int OffJCorsairOuter = 64;
        private const int OffOnboardLed = 74;
        private const int OffOnboardLed1 = 84;
        private const int OffOnboardLed2 = 94;
        private const int OffOnboardLed3 = 104;
        private const int OffOnboardLed4 = 114;
        private const int OffOnboardLed5 = 124;
        private const int OffJRgb2 = 134;
        private const int OffOnboardLed6 = 144;
        private const int OffOnboardLed7 = 154;
        private const int OffOnboardLed8 = 164;
        private const int OffOnboardLed9 = 174;
        private const int OffSaveData = 184;

        private static readonly int[] AllSyncZoneOffsets =
        {
            OffJRgb1,
            OffJPipe1,
            OffJPipe2,
            OffJRainbow1,
            OffJRainbow2,
            OffJCorsair,
            OffJCorsairOuter,
            OffOnboardLed,
            OffOnboardLed1,
            OffOnboardLed2,
            OffOnboardLed3,
            OffOnboardLed4,
            OffOnboardLed5,
            OffJRgb2,
            OffOnboardLed6,
            OffOnboardLed7,
            OffOnboardLed8,
            OffOnboardLed9
        };

        private static readonly int[] OnboardOffsets =
        {
            OffOnboardLed,
            OffOnboardLed1,
            OffOnboardLed2,
            OffOnboardLed3,
            OffOnboardLed4,
            OffOnboardLed5,
            OffOnboardLed6,
            OffOnboardLed7,
            OffOnboardLed8,
            OffOnboardLed9
        };

        public static readonly IReadOnlyList<HidZoneOption> AllZones = new[]
        {
            new HidZoneOption(ZoneAllSync, "[Motherboard] All Motherboard Zones (All Sync — Recommended)", isAllSync: true),
            new HidZoneOption(ZoneJRainbow1, "[Motherboard] JRAINBOW1 (5V ARGB Header 1)"),
            new HidZoneOption(ZoneJRainbow2, "[Motherboard] JRAINBOW2 (5V ARGB Header 2)"),
            new HidZoneOption(ZoneJRgb1, "[Motherboard] JRGB1 (12V RGB Header 1)"),
            new HidZoneOption(ZoneJRgb2, "[Motherboard] JRGB2 (12V RGB Header 2)"),
            new HidZoneOption(ZoneOnboard, "[Motherboard] Onboard LEDs (ON_BOARD_LED)")
        };

        private SafeFileHandle _handle;
        private byte[] _originalReport;

        public string DevicePath { get; private set; }
        public string DevicePidHex { get; private set; }
        public bool IsConnected => _handle != null && !_handle.IsInvalid && !_handle.IsClosed;

        public bool Connect(out string error)
        {
            Disconnect();
            error = null;

            try
            {
                HidD_GetHidGuid(out Guid hidGuid);
                IntPtr devInfo = SetupDiGetClassDevsW(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
                if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
                {
                    error = $"SetupDiGetClassDevsW failed ({Marshal.GetLastWin32Error()})";
                    return false;
                }

                try
                {
                    var candidates = new List<string>();
                    uint index = 0;
                    while (true)
                    {
                        var ifaceData = new SP_DEVICE_INTERFACE_DATA
                        {
                            cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA))
                        };

                        if (!SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, index, ref ifaceData))
                        {
                            break;
                        }
                        index++;

                        uint requiredSize = 0;
                        SetupDiGetDeviceInterfaceDetailW(devInfo, ref ifaceData, IntPtr.Zero, 0, out requiredSize, IntPtr.Zero);
                        if (requiredSize == 0)
                        {
                            continue;
                        }

                        IntPtr detailBuffer = Marshal.AllocHGlobal((int)requiredSize);
                        try
                        {
                            Marshal.WriteInt32(detailBuffer, IntPtr.Size == 8 ? 8 : 6);
                            if (SetupDiGetDeviceInterfaceDetailW(devInfo, ref ifaceData, detailBuffer, requiredSize, out _, IntPtr.Zero))
                            {
                                string path = Marshal.PtrToStringUni(IntPtr.Add(detailBuffer, 4));
                                if (!string.IsNullOrEmpty(path) &&
                                    path.IndexOf("vid_1462", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    if (path.IndexOf("pid_7d25", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        candidates.Insert(0, path);
                                    }
                                    else
                                    {
                                        candidates.Add(path);
                                    }
                                }
                            }
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(detailBuffer);
                        }
                    }

                    if (candidates.Count == 0)
                    {
                        error = "MSI Mystic Light USB HID device (VID_1462) not found.";
                        return false;
                    }

                    foreach (string path in candidates)
                    {
                        SafeFileHandle h = CreateFileW(
                            path,
                            GENERIC_READ | GENERIC_WRITE,
                            FILE_SHARE_READ | FILE_SHARE_WRITE,
                            IntPtr.Zero,
                            OPEN_EXISTING,
                            0,
                            IntPtr.Zero);

                        if (h == null || h.IsInvalid)
                        {
                            h?.Dispose();
                            continue;
                        }

                        byte[] initial = new byte[ReportSize];
                        initial[0] = ReportId;
                        if (HidD_GetFeature(h, initial, ReportSize))
                        {
                            _handle = h;
                            _originalReport = initial;
                            DevicePath = path;
                            DevicePidHex = ExtractPidHex(path);
                            return true;
                        }

                        h.Dispose();
                    }

                    error = $"MSI HID device opened, but failed to read 185-byte Feature Report 0x52 (Win32={Marshal.GetLastWin32Error()}).";
                    return false;
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(devInfo);
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Disconnect();
                return false;
            }
        }

        public bool ReadCurrentReport(byte[] buffer, out int win32Error)
        {
            win32Error = 0;
            if (!IsConnected || buffer == null || buffer.Length < ReportSize)
            {
                return false;
            }

            buffer[0] = ReportId;
            bool ok = HidD_GetFeature(_handle, buffer, ReportSize);
            if (!ok)
            {
                win32Error = Marshal.GetLastWin32Error();
            }
            return ok;
        }

        public byte[] GetOriginalReportCopy()
        {
            if (_originalReport == null) return null;
            var copy = new byte[ReportSize];
            Buffer.BlockCopy(_originalReport, 0, copy, 0, ReportSize);
            return copy;
        }

        public bool ApplyColor(ISet<string> selectedZoneKeys, byte r, byte g, byte b, out int win32Error)
        {
            win32Error = 0;
            if (!IsConnected || _originalReport == null)
            {
                return false;
            }

            byte[] buf = new byte[ReportSize];
            Buffer.BlockCopy(_originalReport, 0, buf, 0, ReportSize);
            buf[0] = ReportId;
            buf[OffSaveData] = 0x00;

            bool allSync = selectedZoneKeys != null && selectedZoneKeys.Contains(ZoneAllSync);
            if (allSync)
            {
                foreach (int offset in AllSyncZoneOffsets)
                {
                    byte flags = (offset == OffOnboardLed) ? (byte)0xA8 : (byte)0x28;
                    byte colorFlags = (offset == OffOnboardLed) ? (byte)0x81 : (byte)0x80;
                    WriteZoneSolid(buf, offset, r, g, b, flags, colorFlags);
                }
            }
            else if (selectedZoneKeys != null && selectedZoneKeys.Count > 0)
            {
                bool onboardSelected = selectedZoneKeys.Contains(ZoneOnboard);
                if (!onboardSelected)
                {
                    // Disable All-Sync flag on ON_BOARD_LED so individual zones control independently
                    buf[OffOnboardLed + 4] = (byte)(buf[OffOnboardLed + 4] & 0x7F);
                    buf[OffOnboardLed + 8] = (byte)(buf[OffOnboardLed + 8] & 0xFE);
                }

                if (selectedZoneKeys.Contains(ZoneJRainbow1))
                {
                    WriteZoneSolid(buf, OffJRainbow1, r, g, b, 0xA8, 0x80);
                }
                if (selectedZoneKeys.Contains(ZoneJRainbow2))
                {
                    WriteZoneSolid(buf, OffJRainbow2, r, g, b, 0xA8, 0x80);
                }
                if (selectedZoneKeys.Contains(ZoneJRgb1))
                {
                    WriteZoneSolid(buf, OffJRgb1, r, g, b, 0xA8, 0x80);
                }
                if (selectedZoneKeys.Contains(ZoneJRgb2))
                {
                    WriteZoneSolid(buf, OffJRgb2, r, g, b, 0xA8, 0x80);
                }
                if (onboardSelected)
                {
                    foreach (int offset in OnboardOffsets)
                    {
                        byte flags = (offset == OffOnboardLed) ? (byte)0xA8 : (byte)0x28;
                        WriteZoneSolid(buf, offset, r, g, b, flags, 0x80);
                    }
                }
            }

            bool ok = HidD_SetFeature(_handle, buf, ReportSize);
            if (!ok)
            {
                win32Error = Marshal.GetLastWin32Error();
            }
            return ok;
        }

        public bool RestoreOriginal(out int win32Error)
        {
            win32Error = 0;
            if (!IsConnected || _originalReport == null)
            {
                return false;
            }

            byte[] buf = new byte[ReportSize];
            Buffer.BlockCopy(_originalReport, 0, buf, 0, ReportSize);
            buf[0] = ReportId;
            buf[OffSaveData] = 0x00;

            bool ok = HidD_SetFeature(_handle, buf, ReportSize);
            if (!ok)
            {
                win32Error = Marshal.GetLastWin32Error();
            }
            return ok;
        }

        private static void WriteZoneSolid(byte[] buf, int offset, byte r, byte g, byte b, byte speedAndBrightnessFlags, byte colorFlags)
        {
            buf[offset + 0] = 0x01; // Steady
            buf[offset + 1] = r;
            buf[offset + 2] = g;
            buf[offset + 3] = b;
            buf[offset + 4] = speedAndBrightnessFlags;
            buf[offset + 5] = r;
            buf[offset + 6] = g;
            buf[offset + 7] = b;
            buf[offset + 8] = colorFlags;
        }

        private static string ExtractPidHex(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            int idx = path.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && idx + 8 <= path.Length)
            {
                return path.Substring(idx + 4, 4).ToUpperInvariant();
            }
            return null;
        }

        public void Disconnect()
        {
            if (_handle != null)
            {
                try { _handle.Dispose(); } catch { }
                _handle = null;
            }
            DevicePath = null;
            DevicePidHex = null;
        }

        public void Dispose()
        {
            Disconnect();
        }

        #region Win32 P/Invoke

        private const uint DIGCF_PRESENT = 0x02;
        private const uint DIGCF_DEVICEINTERFACE = 0x10;
        private const uint GENERIC_READ = 0x80000000;
        private const uint GENERIC_WRITE = 0x40000000;
        private const uint FILE_SHARE_READ = 0x01;
        private const uint FILE_SHARE_WRITE = 0x02;
        private const uint OPEN_EXISTING = 3;

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [DllImport("hid.dll", SetLastError = true)]
        private static extern void HidD_GetHidGuid(out Guid hidGuid);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_GetFeature(SafeFileHandle hidDeviceObject, [In, Out] byte[] reportBuffer, int reportBufferLength);

        [DllImport("hid.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.U1)]
        private static extern bool HidD_SetFeature(SafeFileHandle hidDeviceObject, [In] byte[] reportBuffer, int reportBufferLength);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string enumerator, IntPtr hwndParent, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(
            string lpFileName,
            uint dwDesiredAccess,
            uint dwShareMode,
            IntPtr lpSecurityAttributes,
            uint dwCreationDisposition,
            uint dwFlagsAndAttributes,
            IntPtr hTemplateFile);

        #endregion
    }
}
