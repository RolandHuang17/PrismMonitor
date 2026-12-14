# PrismMonitor

A lightweight, native **Windows 11** system monitor built with **C# (.NET 8) + WPF** (Fluent Glass UI), designed for low background CPU/memory overhead (~47 MB WorkingSet) and rich per-process telemetry.

## Features (v1.5.0)

- **Per-Process Network Split (Direct vs. Proxy), Node Analytics & Live Connection Control**
  - Integrates natively with **Clash Verge / Mihomo** (`\\.\pipe\verge-mihomo-*`) + Windows `GetExtendedTcpTable`/`GetExtendedUdpTable` port-to-PID mapping + Windows Kernel ETW (`NetworkTCPIP`).
  - Baseline connection seeding + `start` timestamp filtering eliminates first-poll spikes when connecting or reconnecting to Mihomo.
  - Splits every application's upload/download speed and cumulative traffic into **Direct (普通直连)** and **Proxy (梯子流量)**, with live connection drill-down (host, rule, outbound node), right-click connection termination (`DELETE /connections/{id}`), 7-day stacked traffic bar chart, outbound node share breakdown, UTF-8 BOM CSV export, and gentle Direct/Proxy latency probing.
- **Per-Process CPU, RAM, GPU, VRAM & Disk I/O**
  - Task-Manager-accurate system CPU% via Win32 `GetSystemTimes` + zero-PDH per-core CPU bars (`NtQuerySystemInformation`) + per-process CPU%, Working Set, Private Memory, and real-time Disk Read/Write I/O (`GetProcessIoCounters`), with **Group by App** (default) or **Expand by PID** toggle.
  - Per-process GPU% (3D / Copy / VideoDecode) and Dedicated/Shared VRAM via native Windows PDH (`PdhAddEnglishCounterW`, locale-independent) across both dedicated NVIDIA GPUs and integrated GPUs.
  - Real-time NVIDIA GPU temperature, load, VRAM, power draw, and core clock via `nvml.dll` (`0.03 ms` NVML-only fast path in background mode; full PDH per-PID GPU runs every 4s when minimized and 1s when open).
- **Zero-Injection Real-Time FPS & Pro Game HUD v2**
  - Measures foreground app **FPS**, **1% Low FPS**, **0.1% Low FPS**, and **frametime (ms)** via Windows ETW (`Microsoft-Windows-DXGI` / `D3D9`) without DLL injection, ignoring unrelated background tray/shell apps and sub-0.5ms duplicate bursts.
  - Optional click-through **Game HUD v2** overlay toggled globally with **`Alt+F12`**, featuring a live frametime sparkline, 4-corner presets, opacity slider, and temporary drag-unlock positioning.
- **CPU, GPU, NVMe Temperatures, Disk Throughput & Laptop Battery**
  - Integrates `LibreHardwareMonitorLib` (with modern signed `PawnIO` driver support) for AMD/Intel CPU package temperatures, NVMe SSD temperatures, and laptop battery power/health (`W` charge/discharge rate, health %, remaining time), plus real-time disk read/write throughput (MB/s), NIC adapter selector, and 3-color temperature alerts (`75°C` / `88°C`).
- **Three Desktop Display Modes & 4+1 Themes (`DarkGlass`, `LightGlass`, `NordFrost`, `CyberMidnight`, `System`)**
  1. **Floating Desktop Pill**: Compact frosted-glass capsule with edge snapping, screen-edge auto-hide, compact mode, opacity slider, 3-level load/temp alert coloring, position lock, and click-through mode.
  2. **Windows 11 Taskbar Embedded Bar**: Zero-jitter fixed-grid layout (`SizeToContent="Manual"` + cached physical pixel `SetWindowPos`), customizable visible metrics, horizontal pixel offset slider, light/dark taskbar auto-contrast, hover highlight, and fullscreen auto-hide.
  3. **Bento Dashboard Flyout**: Multi-theme Fluent Glass UI with live Windows `System` theme tracking, version badge, pin/auto-hide toggle, scroll-preserving 1 Hz DataGrids, safe background memory trimmer (`清理内存`), 60s dual-series sparklines + peak readouts, Network & Proxy split ledger + 7-day stacked bar chart, Compute & RAM app manager, and Hardware Sensors & Settings.

## Project Structure

```text
PrismMonitor/
├── PrismMonitor.sln
├── src/
│   ├── PrismMonitor.Core/        # Snapshot models, TrafficLedgerStore, ProcessAggregator, SettingsStore
│   ├── PrismMonitor.Telemetry/   # Mihomo pipe, ETW Net/FPS, TrafficFusionEngine, PDH/NVML, LHM
│   └── PrismMonitor.App/         # Native WPF Fluent Glass UI, TaskbarEmbedder, GameHUD, IPC & --self-test
└── tests/
    └── PrismMonitor.Tests/       # xUnit tests (TrafficFusionEngine, MihomoParser, Ledger, Aggregator, FPS)
```

## Build, Test & Publish

Requires **.NET 8 SDK** (`net8.0-windows`, `x64`):

```powershell
# Run unit tests
dotnet test PrismMonitor.sln -c Release

# Build
dotnet build PrismMonitor.sln -c Release

# Publish standalone self-contained x64 binary
dotnet publish src/PrismMonitor.App/PrismMonitor.App.csproj -c Release -r win-x64 --self-contained true -o publish
```

## Permissions & Hardware Sensors

- Running as a standard user already provides **NVIDIA GPU temperature/VRAM/load**, **per-process CPU/RAM/GPU/VRAM**, **Clash Verge proxy traffic attribution**, and **ETW FPS** (on Windows 11).
- Running as **Administrator** (with the signed [PawnIO](https://github.com/namazso/PawnIO) driver installed) unlocks **CPU package temperatures**, **NVMe SSD temperatures**, and **full-system ETW per-process direct network traffic** for apps that bypass the proxy.
- The app includes a one-click **UAC-free elevated autostart** setup via Windows Task Scheduler (`schtasks`).

## License

[MIT](LICENSE)
