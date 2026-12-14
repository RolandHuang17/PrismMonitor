# PrismMonitor

A lightweight, native **Windows 11** system monitor built with **C# (.NET 8) + WPF** (Fluent Glass UI), designed for low memory footprint (~43 MB WorkingSet) and rich per-process telemetry.

## Features

- **Per-Process Network Split (Direct vs. Proxy)**
  - Integrates natively with **Clash Verge / Mihomo** (`\\.\pipe\verge-mihomo-*`) + Windows `GetExtendedTcpTable`/`GetExtendedUdpTable` port-to-PID mapping + Windows Kernel ETW (`NetworkTCPIP`).
  - Works in both **System Proxy** and **TUN** modes without double-counting the proxy core (`verge-mihomo`).
  - Splits every application's upload/download speed and session total into **Direct (普通直连)** and **Proxy (梯子流量)**, with live connection drill-down (host, rule, outbound node).
- **Per-Process CPU, RAM, GPU & VRAM**
  - Per-process CPU%, Working Set & Private Memory.
  - Per-process GPU% (3D / Copy / VideoDecode) and Dedicated/Shared VRAM via native Windows PDH (`PdhAddEnglishCounterW`, locale-independent) across both dedicated NVIDIA GPUs and integrated GPUs.
  - Real-time NVIDIA GPU temperature, load, VRAM, power draw, and core clock via `nvml.dll`.
- **Zero-Injection Real-Time FPS**
  - Measures foreground app **FPS**, **1% Low FPS**, and **frametime (ms)** via Windows ETW (`Microsoft-Windows-DXGI` / `D3D9`) without DLL injection.
- **CPU, GPU & NVMe SSD Temperatures**
  - Integrates `LibreHardwareMonitorLib` (with modern signed `PawnIO` driver support) for AMD/Intel CPU package temperatures and NVMe SSD temperatures.
- **Three Display Modes (Independently Toggleable)**
  1. **Floating Desktop Pill**: Compact frosted-glass capsule with edge snapping, position lock, and click-through mode.
  2. **Windows 11 Taskbar Embedded Bar**: Docks cleanly next to the system tray (or taskbar left), adapts to light/dark taskbar themes, and auto-hides in fullscreen apps.
  3. **Bento Dashboard Flyout**: 60s dual-series sparklines, Network & Proxy split inspector, Compute & RAM manager, and Hardware Sensors & Settings.

## Project Structure

```text
PrismMonitor/
├── PrismMonitor.sln
├── src/
│   ├── PrismMonitor.Core/        # Snapshot models, SettingsStore, RingBuffer, Formatters
│   ├── PrismMonitor.Telemetry/   # Mihomo pipe, ETW Net/FPS, TrafficFusionEngine, PDH/NVML, LHM
│   └── PrismMonitor.App/         # Native WPF Fluent Glass UI, TaskbarEmbedder, Tray & CLI --self-test
└── tests/
    └── PrismMonitor.Tests/       # xUnit tests (TrafficFusionEngine, MihomoParser, FPS, Formatters)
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
