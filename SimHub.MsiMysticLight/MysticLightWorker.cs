using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace SimHub.MsiMysticLight
{
    public sealed class DiscoveredZone
    {
        public string Key { get; set; }
        public string DisplayLabel { get; set; }
        public bool IsAllSync { get; set; }
    }

    public sealed class MysticLightWorker : IDisposable
    {
        private readonly MsiMysticLightSettings _settings;
        private readonly object _telemetryLock = new object();
        private readonly object _zonesLock = new object();
        private readonly ManualResetEventSlim _stopEvent = new ManualResetEventSlim(false);
        private readonly Thread _workerThread;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly MsiHid185Controller _hid = new MsiHid185Controller();

        private List<DiscoveredZone> _discoveredZones = new List<DiscoveredZone>();
        private volatile bool _refreshRequested;
        private volatile bool _disposed;

        // Telemetry state (updated from DataUpdate on critical path)
        private bool _gameRunning;
        private double _rawRpm;
        private double _rpmPercent;
        private bool _redlineReached;
        private long _lastActiveRpmMs;

        // Live test mode state
        private bool _testModeEnabled;
        private double _testRpmPercent;

        // Write throttling / control state
        private bool _hasControl;
        private int _lastR = -1;
        private int _lastG = -1;
        private int _lastB = -1;
        private string _lastZonesSignature = string.Empty;
        private bool _lastWasIdle;

        // Status exposed to UI / SimHub properties
        private volatile bool _isConnected;
        private volatile string _statusMessage = "Initializing USB HID connection...";
        private volatile int _currentR;
        private volatile int _currentG;
        private volatile int _currentB;
        private double _activeRpmPercent;

        public bool IsConnected => _isConnected;
        public string StatusMessage => _statusMessage;
        public byte CurrentR => (byte)_currentR;
        public byte CurrentG => (byte)_currentG;
        public byte CurrentB => (byte)_currentB;
        public string CurrentColorHex => $"#{CurrentR:X2}{CurrentG:X2}{CurrentB:X2}";
        public double ActiveRpmPercent
        {
            get { lock (_telemetryLock) return _activeRpmPercent; }
        }

        public bool TestModeEnabled
        {
            get { lock (_telemetryLock) return _testModeEnabled; }
        }

        public double TestRpmPercent
        {
            get { lock (_telemetryLock) return _testRpmPercent; }
        }

        public MysticLightWorker(MsiMysticLightSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _workerThread = new Thread(WorkerLoop)
            {
                Name = "SimHub.MsiMysticLight.HID",
                IsBackground = true
            };
            _workerThread.Start();
        }

        public void UpdateTelemetry(bool gameRunning, double rawRpm, double rpmPercent, bool redlineReached)
        {
            lock (_telemetryLock)
            {
                _gameRunning = gameRunning;
                _rawRpm = rawRpm;
                _rpmPercent = rpmPercent;
                _redlineReached = redlineReached;
                if (gameRunning && rawRpm > 0.5)
                {
                    _lastActiveRpmMs = _clock.ElapsedMilliseconds;
                }
            }
        }

        public void SetTestMode(bool enabled, double testRpmPercent)
        {
            lock (_telemetryLock)
            {
                _testModeEnabled = enabled;
                _testRpmPercent = Math.Max(0.0, Math.Min(100.0, testRpmPercent));
            }
        }

        public void RequestRefresh()
        {
            _refreshRequested = true;
        }

        public List<DiscoveredZone> GetDiscoveredZonesSnapshot()
        {
            lock (_zonesLock)
            {
                return _discoveredZones.ToList();
            }
        }

        private void WorkerLoop()
        {
            try
            {
                TryConnectAndDiscover();

                while (!_stopEvent.IsSet)
                {
                    if (_refreshRequested)
                    {
                        _refreshRequested = false;
                        RestoreIfControlled();
                        _hid.Disconnect();
                        TryConnectAndDiscover();
                    }

                    ProcessTick();

                    int hz = Math.Max(5, Math.Min(60, _settings.UpdateRateHz));
                    int delayMs = Math.Max(15, 1000 / hz);
                    _stopEvent.Wait(delayMs);
                }
            }
            catch (Exception ex)
            {
                _statusMessage = $"Unexpected error: {ex.Message}";
                LogError("WorkerLoop exception", ex);
            }
            finally
            {
                try
                {
                    RestoreIfControlled();
                }
                catch (Exception ex)
                {
                    LogError("Error restoring LEDs on shutdown", ex);
                }
                _hid.Dispose();
            }
        }

        private void TryConnectAndDiscover()
        {
            if (!_hid.Connect(out string err))
            {
                _isConnected = false;
                _statusMessage = $"Connection failed: {err}";
                LogWarn(_statusMessage);
                return;
            }

            var zones = MsiHid185Controller.AllZones
                .Select(z => new DiscoveredZone
                {
                    Key = z.Key,
                    DisplayLabel = z.Label,
                    IsAllSync = z.IsAllSync
                })
                .ToList();

            lock (_zonesLock)
            {
                _discoveredZones = zones;
                var currentKeys = _settings.SelectedZoneKeys ?? new List<string>();
                bool hasHidKey = currentKeys.Any(k => k != null && k.StartsWith("HID:", StringComparison.OrdinalIgnoreCase));
                if (!_settings.HasUserZoneSelection || !hasHidKey)
                {
                    _settings.SelectedZoneKeys = new List<string> { MsiHid185Controller.ZoneAllSync };
                    _settings.HasUserZoneSelection = false;
                }
            }

            ResetWriteTracking();
            _isConnected = true;
            _statusMessage = string.IsNullOrEmpty(_hid.DevicePidHex)
                ? "Connected: MSI Mystic Light (Direct USB HID)"
                : $"Connected: MSI MS-{_hid.DevicePidHex} (Direct USB HID)";
            LogInfo($"{_statusMessage} -> {_hid.DevicePath}");
        }

        private void ProcessTick()
        {
            long nowMs = _clock.ElapsedMilliseconds;
            bool testMode;
            double testRpm;
            bool gameRunning;
            double rawRpm;
            double rpmPercent;
            bool redline;
            long lastActiveMs;

            lock (_telemetryLock)
            {
                testMode = _testModeEnabled;
                testRpm = _testRpmPercent;
                gameRunning = _gameRunning;
                rawRpm = _rawRpm;
                rpmPercent = _rpmPercent;
                redline = _redlineReached;
                lastActiveMs = _lastActiveRpmMs;
            }

            bool isPluginEnabled = _settings.Enabled;
            bool isActivelyDriving = isPluginEnabled && (testMode || (gameRunning && (rawRpm > 0.5 || (nowMs - lastActiveMs) < 2000)));
            double effectiveRpmPercent = testMode ? testRpm : (isActivelyDriving ? rpmPercent : 0.0);

            lock (_telemetryLock)
            {
                _activeRpmPercent = effectiveRpmPercent;
            }

            MappedColor targetColor;
            if (!isPluginEnabled)
            {
                targetColor = new MappedColor(0, 0, 0);
            }
            else if (isActivelyDriving)
            {
                targetColor = RpmColorMapper.Compute(
                    effectiveRpmPercent,
                    !testMode && redline,
                    nowMs,
                    _settings);
            }
            else
            {
                switch (_settings.IdleBehavior)
                {
                    case IdleBehavior.IdleColor:
                        targetColor = RpmColorMapper.ScaleByBrightness(_settings.IdleR, _settings.IdleG, _settings.IdleB, _settings.BrightnessPercent);
                        break;
                    case IdleBehavior.Off:
                        targetColor = new MappedColor(0, 0, 0);
                        break;
                    default:
                        targetColor = new MappedColor(0, 0, 0);
                        break;
                }
            }

            _currentR = targetColor.R;
            _currentG = targetColor.G;
            _currentB = targetColor.B;

            if (!_isConnected || !_hid.IsConnected)
            {
                return;
            }

            HashSet<string> selectedKeys;
            lock (_zonesLock)
            {
                selectedKeys = new HashSet<string>(_settings.SelectedZoneKeys ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            }

            if (!isPluginEnabled || selectedKeys.Count == 0)
            {
                RestoreIfControlled();
                return;
            }

            if (!isActivelyDriving && _settings.IdleBehavior == IdleBehavior.RestoreOriginal)
            {
                RestoreIfControlled();
                _lastWasIdle = true;
                return;
            }

            string zonesSig = string.Join(",", selectedKeys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
            bool zonesChanged = !string.Equals(zonesSig, _lastZonesSignature, StringComparison.OrdinalIgnoreCase);
            bool isTransitionToIdle = !isActivelyDriving && !_lastWasIdle;
            bool isBlack = targetColor.R == 0 && targetColor.G == 0 && targetColor.B == 0;
            bool wasBlack = _lastR == 0 && _lastG == 0 && _lastB == 0;
            int diff = Math.Abs(targetColor.R - _lastR)
                     + Math.Abs(targetColor.G - _lastG)
                     + Math.Abs(targetColor.B - _lastB);

            if (!_hasControl || zonesChanged || isTransitionToIdle || (isBlack != wasBlack) || diff >= 2)
            {
                if (_hid.ApplyColor(selectedKeys, targetColor.R, targetColor.G, targetColor.B, out int win32Error))
                {
                    _hasControl = true;
                    _lastR = targetColor.R;
                    _lastG = targetColor.G;
                    _lastB = targetColor.B;
                    _lastZonesSignature = zonesSig;
                }
                else
                {
                    LogWarn($"USB HID ApplyColor failed (Win32={win32Error})");
                }
            }

            _lastWasIdle = !isActivelyDriving;
        }

        private void RestoreIfControlled()
        {
            if (_hasControl && _hid.IsConnected)
            {
                _hid.RestoreOriginal(out _);
            }
            ResetWriteTracking();
        }

        private void ResetWriteTracking()
        {
            _hasControl = false;
            _lastR = -1;
            _lastG = -1;
            _lastB = -1;
            _lastZonesSignature = string.Empty;
        }

        private static void LogInfo(string msg)
        {
            try { SimHub.Logging.Current.Info($"[MSI Mystic Light] {msg}"); } catch { }
        }

        private static void LogWarn(string msg)
        {
            try { SimHub.Logging.Current.Warn($"[MSI Mystic Light] {msg}"); } catch { }
        }

        private static void LogError(string msg, Exception ex)
        {
            try { SimHub.Logging.Current.Error($"[MSI Mystic Light] {msg}", ex); } catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stopEvent.Set();
            try
            {
                _workerThread.Join(1500);
            }
            catch
            {
                // Ignore join interruption
            }
            _stopEvent.Dispose();
        }
    }
}
