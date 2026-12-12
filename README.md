# SimHub.MsiMysticLight

[![SimHub RPM MSI Mystic Light — Watch Demo on YouTube](assets/thumbnail.png)](https://www.youtube.com/watch?v=ExA-XgvXSPY)

A native C# **SimHub** plugin that drives **MSI Mystic Light** motherboard RGB/ARGB lighting directly from live engine **RPM telemetry** via **USB HID** — **without requiring Administrator privileges or MSI's Mystic Light SDK**.

Tested on **MSI PRO Z690-A (`MS-7D25`, USB `VID_1462&PID_7D25`)** with **SimHub 9.x** and **MSI Center / Mystic Light 3.0.38.6**.

## Demo

- [Watch Demo on YouTube](https://www.youtube.com/watch?v=ExA-XgvXSPY)
- [Direct MP4 Download (`assets/demo.mp4`)](https://github.com/MementoMori460/SimHub-MsiMysticLight/raw/main/assets/demo.mp4)

## Screenshots

![Connection, Live Test, and Target LED Zones](assets/screenshot-connection-zones.png)

![RPM Gradient and Shift Light Settings](assets/screenshot-rpm-settings.png)

---

## Features

- **Direct USB HID Control (No Admin, No SDK Overhead):** Talks directly to the motherboard RGB MCU over Windows `SetupAPI` + `hid.dll` (`HidD_SetFeature` / `HidD_GetFeature`). Sub-millisecond writes in normal user mode.
- **Smooth RPM Color Gradient:** Linear RGB interpolation across configurable thresholds:
  - `0%` → `StartPercent` (default `40%`): **Green** `(0, 255, 0)`
  - `StartPercent` → `MidPercent` (default `72%`): **Green → Yellow** `(255, 220, 0)`
  - `MidPercent` → `RedlinePercent` (default `92%`): **Yellow → Red** `(255, 0, 0)`
- **Shift Light Redline Flash:** Flashes at configurable interval (`FlashIntervalMs`, default `100 ms`) when `RPM% >= RedlinePercent` or SimHub's `CarSettings_RPMRedLineReached` triggers.
- **Per-Zone Selection:** Supports **All Sync** (entire motherboard + headers) or individual zones (`JRAINBOW1`, `JRAINBOW2`, `JRGB1`, `JRGB2`, `ON_BOARD_LED`).
- **In-SimHub Live Test Mode:** Test slider (`0–100%` RPM) with real-time RGB preview swatch directly inside SimHub settings without launching a sim.
- **Automatic Restore & Zero Flash Wear:** Keeps `save_data = 0x00` during live updates (RAM-only MCU updates) and restores the original MCU lighting state when the game stops or SimHub exits.

---

## Why Direct USB HID Instead of `MysticLight_SDK.dll`?

During initial development against **MSI Center / Mystic Light 3.0.38.6**, MSI's legacy `MysticLight_SDK.dll` (`MLAPI v1.0.0.08`) exhibited two major issues:

1. **HKLM IPC Permission Wall:** `MysticLight_SDK.dll` communicates with `LEDKeeper2.exe` by writing commands to `HKLM\SOFTWARE\WOW6432Node\MSI\Mystic_Light_SDK` (`SettingInfo` / `SettingFlag`), which `LEDKeeper2.exe` monitors via WMI (`RegEvent_SDKWatcher`). Because `BUILTIN\Users` only has `ReadKey` on that key, non-elevated applications immediately fail.
2. **7.5-Second Timeouts (`MLAPI_TIMEOUT = -2`):** Even when elevated, `MLAPI_SetLedStyle` and `MLAPI_SetLedColor` timed out with `MLAPI_TIMEOUT (-2)` under Mystic Light 3.0.38.6.

By contrast, the motherboard exposes a standard **USB HID** interface (`\\?\hid#vid_1462&pid_7d25#...`) with **Feature Report `0x52` (185 bytes)** that allows `GENERIC_READ | GENERIC_WRITE` access in standard user mode and supports 30–60 Hz updates with `< 1 ms` latency.

---

## Architecture & Threading

- **`MsiMysticLightPlugin`** (`SimHub.MsiMysticLight/MsiMysticLightPlugin.cs`): Implements `IPlugin`, `IDataPlugin`, and `IWPFSettingsV2`. `DataUpdate()` is kept strictly lock-free/lightweight — it only extracts `CarSettings_CurrentDisplayedRPMPercent` (falling back to `Rpms / MaxRpm * 100`) and `CarSettings_RPMRedLineReached` into the worker snapshot.
- **`MysticLightWorker`** (`SimHub.MsiMysticLight/MysticLightWorker.cs`): Runs a dedicated background thread (`SimHub.MsiMysticLight.HID`) at configurable `UpdateRateHz` (default `30 Hz`). Performs RGB delta throttling (skips HID writes when RGB changes `< 2` across channels unless transitioning state/black) and handles idle behavior (`RestoreOriginal`, `IdleColor`, or `Off`).
- **`RpmColorMapper`** (`SimHub.MsiMysticLight/RpmColorMapper.cs`): Pure, side-effect-free RPM-to-RGB mapper with brightness scaling and redline flash timing.
- **`MsiHid185Controller`** (`SimHub.MsiMysticLight/MsiHid185Controller.cs`): Win32 P/Invoke (`setupapi.dll`, `hid.dll`, `kernel32.dll`) using `SafeFileHandle` and architecture-aware `SP_DEVICE_INTERFACE_DETAIL_DATA.cbSize` (`IntPtr.Size == 8 ? 8 : 6`), compatible with both 32-bit (`SimHubWPF.exe`) and 64-bit processes.
- **`SettingsControl`** (`SimHub.MsiMysticLight/SettingsControl.xaml` & `.cs`): Native SimHub WPF settings UI using `SHSection`, `SHToggleCheckbox`, and `TitledSlider`, with a `DispatcherTimer` cleanly stopped on `Unloaded`.

---

## USB HID 185-Byte Feature Report (`0x52`) Protocol

`MsiHid185Controller` reads the initial 185-byte report on connect (`HidD_GetFeature`) as the baseline/restore snapshot and writes updated RAM-only frames via `HidD_SetFeature`.

### Zone Offset Map (`MS-7D25`)

| Byte Offset | Length | Zone | Notes |
| --- | --- | --- | --- |
| `0` | 1 | Report ID | Always `0x52` |
| `1` | 10 | `JRGB1` | 12V 4-pin RGB header 1 |
| `11` | 10 | `JPIPE1` | — |
| `21` | 10 | `JPIPE2` | — |
| `31` | 11 | `JRAINBOW1` | 5V 3-pin ARGB header 1 (`+10` = LED count) |
| `42` | 11 | `JRAINBOW2` | 5V 3-pin ARGB header 2 (`+10` = LED count) |
| `53` | 11 | `JCORSAIR` | — |
| `64` | 10 | `JCORSAIR_OUTER` | — |
| `74` | 10 | `ON_BOARD_LED` | Onboard LEDs / All-Sync master (`colorFlags = 0x81` in All-Sync) |
| `84..124` | 5 × 10 | `ON_BOARD_LED_1..5` | Onboard sub-zones |
| `134` | 10 | `JRGB2` | 12V 4-pin RGB header 2 |
| `144..174` | 4 × 10 | `ON_BOARD_LED_6..9` | Onboard sub-zones |
| `184` | 1 | `save_data` | Kept `0x00` to avoid EEPROM/flash wear |

### Per-Zone Payload Layout (10 or 11 bytes)

| Relative Offset | Field | Value Used |
| --- | --- | --- |
| `+0` | `effect` | `0x01` (Steady / Static) |
| `+1..+3` | `R, G, B` | Primary color |
| `+4` | `speedAndBrightnessFlags` | `0xA8` (Bit 7 `0x80` active enable + max brightness `0x28`), or `0x28` on child zones in All-Sync |
| `+5..+7` | `R2, G2, B2` | Secondary color (mirrored to `R, G, B`) |
| `+8` | `colorFlags` | `0x81` on `ON_BOARD_LED` during All-Sync; `0x80` otherwise |
| `+9` | padding | Preserved from initial MCU report |
| `+10` | `cycle_or_led_num` | Preserved on 11-byte zones (`JRAINBOW1/2`, `JCORSAIR`) |

---

## Exposed SimHub Properties

Available inside SimHub Dash Studio / NCalc / Available Properties under `MsiMysticLightPlugin`:

- `MsiMysticLightPlugin.Connected` (`bool`)
- `MsiMysticLightPlugin.ActiveRpmPercent` (`double`)
- `MsiMysticLightPlugin.CurrentColorHex` (`string`, e.g. `#00FF00`)
- `MsiMysticLightPlugin.StatusMessage` (`string`)

---

## Quick Install (Pre-built Release)

1. Download the latest `SimHub.MsiMysticLight-vX.Y.Z.zip` from **[GitHub Releases](https://github.com/MementoMori460/SimHub-MsiMysticLight/releases/latest)**.
2. Close **SimHub** completely (including the system tray icon).
3. Copy `SimHub.MsiMysticLight.dll` into your SimHub installation directory (default: `C:\Program Files (x86)\SimHub\`).
4. Launch SimHub normally (no Administrator elevation required) and enable **MSI Mystic Light RPM** when prompted.
5. Open **Additional plugins → MSI Mystic Light RPM** and test immediately with **Test Mode** + **Test RPM (%)**.

---

## Build, Test & Installation

### Prerequisites

- Windows 10 / 11
- **SimHub** installed (default path: `C:\Program Files (x86)\SimHub\`)
- **.NET SDK** (6.0+ or 7.0+) with **.NET Framework 4.8** targeting pack

### 1. Build

```powershell
dotnet build .\SimHub.MsiMysticLight\SimHub.MsiMysticLight.csproj -c Release
dotnet build .\MysticLightProbe\MysticLightProbe.csproj -c Release
```

If SimHub is installed in a custom directory:

```powershell
dotnet build .\SimHub.MsiMysticLight\SimHub.MsiMysticLight.csproj -c Release -p:SimHubInstallPath="D:\Games\SimHub\"
```

### 2. Test Without SimHub

Run unit assertions for the RPM-to-RGB gradient and shift-light mapper:

```powershell
.\MysticLightProbe\bin\Release\net48\MysticLightProbe.exe --test-mapper
```

Run a live USB HID hardware cycle (`Green → Yellow → Blue → Red → Restore`):

```powershell
.\MysticLightProbe\bin\Release\net48\MysticLightProbe.exe
```

*(Or double-click `test-hardware.bat`.)*

### 3. Deploy to SimHub

1. Close SimHub completely (including the system tray icon).
2. Run `deploy.bat` (or `powershell -ExecutionPolicy Bypass -File .\deploy.ps1`) to copy `SimHub.MsiMysticLight.dll` into `C:\Program Files (x86)\SimHub\`.
3. Launch SimHub normally (no Administrator elevation required).
4. Enable **MSI Mystic Light RPM** when SimHub detects the new plugin, then open **Additional plugins → MSI Mystic Light RPM** and verify with **Test Mode** + **Test RPM (%)**.

> **Note on MSI Center:** If you have an animated effect (e.g., Rainbow) actively running in MSI Center → Mystic Light, set Mystic Light to Off or Steady to prevent MSI's background service from overwriting frames.

---

## License

[MIT](LICENSE)
