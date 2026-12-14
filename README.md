<div align="center">

<img src="docs/assets/logo.png" alt="PrismMonitor Logo" width="104" height="104" />

# PrismMonitor

**Ultra-Light Windows 11 System Telemetry, Clash/Mihomo Proxy Split & Zero-Injection FPS Monitor**

*`0.72 MB` compressed single-file binary · Zero external NuGet dependencies · Zero kernel drivers · True `0 px` taskbar jitter*

**English** · [简体中文](./README.zh-CN.md)

<p>
  <a href="https://github.com/RolandHuang17/PrismMonitor/releases">
    <img src="https://img.shields.io/github/v/release/RolandHuang17/PrismMonitor?style=for-the-badge&color=38BDF8&label=Release" alt="Release" />
  </a>
  <a href="https://github.com/RolandHuang17/PrismMonitor/actions/workflows/ci.yml">
    <img src="https://img.shields.io/github/actions/workflow/status/RolandHuang17/PrismMonitor/ci.yml?branch=main&style=for-the-badge&logo=githubactions&logoColor=white&label=CI" alt="CI" />
  </a>
  <img src="https://img.shields.io/badge/Windows_11-x64-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/.NET-8.0_WPF-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8 WPF" />
  <img src="https://img.shields.io/badge/Binary-0.72_MB-38BDF8?style=for-the-badge" alt="0.72 MB Binary" />
  <img src="https://img.shields.io/badge/NuGet_Deps-Zero-A78BFA?style=for-the-badge" alt="Zero NuGet" />
  <img src="https://img.shields.io/badge/Kernel_Drivers-Zero-34D399?style=for-the-badge" alt="Zero Kernel Drivers" />
  <img src="https://img.shields.io/badge/Tests-50%2F50_Passing-10B981?style=for-the-badge" alt="50/50 Passing" />
  <a href="LICENSE">
    <img src="https://img.shields.io/github/license/RolandHuang17/PrismMonitor?style=for-the-badge&color=64748B" alt="License" />
  </a>
  <a href="https://github.com/RolandHuang17/PrismMonitor/stargazers">
    <img src="https://img.shields.io/github/stars/RolandHuang17/PrismMonitor?style=for-the-badge&color=FBBF24" alt="Stars" />
  </a>
</p>

[Highlights](#-why-prismmonitor) ·
[Visual Showcase](#-visual-showcase) ·
[Benchmarks](#-verified-v200-benchmarks) ·
[Comparison](#-comparison-with-popular-open-source-monitors) ·
[Architecture](#-architecture) ·
[Quick Start](#-quick-start--cli) ·
[FAQ](#-faq)

<br />

<img src="docs/assets/hero-banner.png" alt="PrismMonitor v2.0.0 Studio Showcase" width="100%" />

</div>

---

## ✨ Why PrismMonitor?

Most Windows system monitors either miss **per-process proxy attribution** (`Direct` vs `Proxy`), ship bloated Electron/driver stacks (`PawnIO` / `Npcap` / `LibreHardwareMonitor`), or cause layout jitter on the Windows 11 taskbar. **PrismMonitor v2.0** fuses native Win32 telemetry, named-pipe Clash Verge / Mihomo inspection, and a Fluent Glass WPF interface inside a **0.72 MB zero-dependency executable**.

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>🌐 Per-Process Direct vs. Proxy Split</h3>
      Native integration with <b>Clash Verge / Mihomo</b> (<code>\\.\pipe\verge-mihomo-*</code>) + Windows TCP/UDP port tables + raw Win32 kernel ETW (<code>NetworkTCPIP</code>). Attributes upload/download speed and cumulative traffic per app into <b>Direct</b> vs <b>Proxy</b> without double-counting the TUN core, paired with live connection termination, 7-day stacked charts, node breakdown, CSV export, and non-blocking latency probes.
    </td>
    <td width="50%" valign="top">
      <h3>📌 Zero-Jitter Taskbar &amp; Fluent Tray</h3>
      Fixed pixel-grid Windows 11 taskbar embedding (<code>SizeToContent="Manual"</code> + cached physical pixel <code>SetWindowPos</code>) guarantees <b>0 px drift</b>, auto light/dark contrast, 3 visual presets (<code>ModernBars</code>, <code>CompactMinimal</code>, <code>NetFocus</code>), and Explorer-restart recovery. Powered by pure Win32 <code>Shell_NotifyIconW</code> and a crisp dual-theme WPF tray menu with zero WinForms overhead.
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <h3>🪶 0.72 MB · Zero NuGet · Zero Drivers</h3>
      v2.0.0 removes <code>TraceEvent</code> (~5 MB DIA/native stack) in favor of an in-house <code>advapi32.dll</code> ETW engine (<code>NativeEtwSession</code>), uses WPF <code>RenderOptions.ProcessRenderMode = SoftwareOnly</code>, lazily instantiates flyouts/overlays, and skips 300-process snapshots while idle on NVML systems—leaving <b>0 third-party NuGet dependencies</b> in app/telemetry assemblies and <b>0 kernel drivers</b>.
    </td>
    <td width="50%" valign="top">
      <h3>🎮 Zero-Injection FPS &amp; Deep Telemetry</h3>
      Measures foreground <b>FPS</b>, <b>1% Low</b>, <b>0.1% Low</b>, and frametime curves via pure ETW (<code>DXGI</code> / <code>D3D9</code>) with zero DLL injection, displayed in a toggleable <code>Alt+F12</code> click-through Game HUD. Also tracks NVIDIA GPU load/VRAM/power/clocks via <code>nvml.dll</code> (0.03 ms fast path), zero-PDH per-core CPU bars (<code>NtQuerySystemInformation</code>), per-process Disk I/O, battery health, and safe working-set trimming.
    </td>
  </tr>
</table>

---

## 🎨 Visual Showcase

<div align="center">

<img src="docs/assets/tray-taskbar-showcase.png" alt="PrismMonitor Tray Menu, Zero-Jitter Taskbar & Floating Pill" width="100%" />

<br /><br />

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/dashboard_overview.png" alt="Bento Overview Dashboard" />
      <br /><sub><b>Overview Bento</b> — Smooth Catmull-Rom Sparklines, 16-Core Load Bars &amp; GPU/RAM/FPS/Battery</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/dashboard_network.png" alt="Network Split & Connections Control" />
      <br /><sub><b>Network &amp; Proxy Split</b> — 7-Day Stacked Bar Chart, Node Share, Per-App Split &amp; Connection Close</sub>
    </td>
  </tr>
  <tr>
    <td width="50%" align="center">
      <img src="docs/assets/dashboard_compute.png" alt="Compute Resources Table" />
      <br /><sub><b>CPU / GPU / Memory / Disk I/O</b> — Group by App or Expand by PID with Scroll-Preserving 1 Hz Grid</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/assets/dashboard_settings.png" alt="Two-Column Settings" />
      <br /><sub><b>Streamlined Settings</b> — 5 Themes (incl. Windows System Follow), Taskbar Styles, NIC Picker &amp; Alerts</sub>
    </td>
  </tr>
</table>

</div>

> **5 Built-in Theme Modes**: `DarkGlass` (default) · `LightGlass` · `NordFrost` · `CyberMidnight` · `System` (real-time Windows light/dark tracking).

---

## 📊 Verified `v2.0.0` Benchmarks

Measured directly on **Windows 11 x64** (`v2.0.0.0`, live taskbar-embedded tray idle state with Taskbar bar active, `NVML` + `Mihomo` connected):

| Metric | `v1.9.0` (Self-Contained) | `v2.0.0` (Ultra-Light) | Delta |
| :--- | :---: | :---: | :---: |
| **Single-File Binary (`PrismMonitor.App.exe`)** | `65.63 MB` | **`0.721 MB`** (`756,395 B`) | **-98.9%** |
| **Repository Working Tree (excl. `.git`)** | `78.27 MB` | **`13.25 MB`** | **-83.1%** |
| **Idle Physical Memory (`WorkingSet64`)** | `73.59 MB` | **`57.89 MB`** | **-21.3%** |
| **Idle Private Commit (`PrivateMemorySize64`)** | `100.38 MB` – `204.46 MB` | **`79.77 MB`** | **Up to -61.0%** |
| **OS Kernel Handles** | `807` – `909` | **`673`** | **-16.6% to -25.8%** |
| **5-Second Idle CPU Usage** | `0.059%` | **`0.098%` – `0.215%`** | Near-zero idle |
| **Taskbar Position Stability (7 samples / 3 s)** | `0 px` drift | **`0 px` drift** (`UNIQUE_RECTS=1`) | Zero jitter |
| **External NuGet / Kernel Drivers** | `TraceEvent` (`1`) / `0` | **`0` / `0`** | **100% Pure Win32** |
| **Unit Test Suite (`PrismMonitor.Tests`)** | `35 / 35` | **`50 / 50`** (`85 ms`) | +15 Native ETW tests |

---

## 🏆 Comparison with Popular Open-Source Monitors

| Capability | PrismMonitor `v2.0` | TrafficMonitor | LiteMonitor | Sniffnet |
| :--- | :---: | :---: | :---: | :---: |
| **Windows 11 Zero-Jitter Taskbar** | ✅ Fixed Grid + Cached `SetWindowPos` | ⚠️ Can shift/overlap | ✅ | ❌ |
| **Per-Process Direct vs Proxy Split** | ✅ Native Mihomo Pipe + Kernel ETW | ❌ | ❌ | ❌ (No proxy split) |
| **Live Connection Close & Node Share** | ✅ Right-click `DELETE` + 7d Chart + CSV | ❌ | ❌ | ⚠️ Packet/Geo only |
| **Per-Core CPU + Disk I/O + GPU/VRAM** | ✅ Zero-PDH + `GetProcessIoCounters` + PDH | ❌ | ⚠️ Aggregate focus | ❌ |
| **Zero-Injection FPS + 1%/0.1% Low + HUD** | ✅ Pure `advapi32` ETW + Frametime Curve | ❌ | ⚠️ Basic FPS | ❌ |
| **Zero Third-Party Deps & Zero Drivers** | ✅ `0` NuGet (`App`/`Telemetry`) · `0` Drivers | ✅ | ❌ (`PawnIO`/`LHM`) | ❌ (`Npcap`) |
| **Distributable Size** | ✅ **`0.72 MB`** (or portable mode) | ~`3 MB` | ~`15 MB` | ~`20 MB` |

See [docs/GITHUB_BENCHMARK.md](docs/GITHUB_BENCHMARK.md) for the architectural notes across surveyed benchmark repositories.

---

## 🏗 Architecture

```mermaid
flowchart LR
    subgraph Telemetry["PrismMonitor.Telemetry (Zero External NuGet)"]
        ETW["NativeEtwSession<br/>(advapi32 StartTraceW + ProcessTrace)"]
        M["MihomoPipeClient<br/>(Named Pipe + DELETE + Delay)"]
        NIC["NicThroughputCollector<br/>(Physical NIC Selector)"]
        PR["ProcessResourceCollector<br/>(GetSystemTimes + Process IO)"]
        PC["PerCoreCpuCollector<br/>(NtQuerySystemInformation ~0.02ms)"]
        GP["GpuProcessCollector<br/>(NVML 0.03ms + Lazy PDH)"]
        FPS["EtwFpsCollector<br/>(DXGI / D3D9 + 0.1% Low)"]
    end

    subgraph Core["PrismMonitor.Core"]
        FUS["TrafficFusionEngine"]
        LED["TrafficLedgerStore<br/>(14-Day JSON + CSV + Node Share)"]
        ALT["AlertMonitorService<br/>(Cooldown + Hysteresis)"]
    end

    subgraph UI["PrismMonitor.App (Lazy WPF Fluent + Win32 Tray)"]
        TRAY["NativeTrayIconService<br/>(Shell_NotifyIconW) + TrayMenuWindow"]
        TB["TaskbarWidgetWindow<br/>(Zero-Jitter 3 Visual Styles)"]
        PL["FloatingPillWindow<br/>(Edge Auto-Hide / Click-Through)"]
        HUD["GameHudWindow<br/>(Alt+F12 Overlay)"]
        DB["DashboardFlyoutWindow<br/>(Lazy Bento + Unloaded Grids on Hide)"]
    end

    ETW --> FUS
    M --> FUS
    NIC --> FUS
    FUS --> LED
    FUS & PR & PC & GP & FPS --> TRAY & TB & PL & HUD & DB
    LED & ALT --> DB
```

---

## 🚀 Quick Start & CLI

### Prerequisites
- **Windows 11 x64** (`10.0.22000+`)
- **.NET 8 Desktop Runtime (`x64`)** for the default `0.72 MB` ultra-light build *(not required if built with `-SelfContained`)*
- Optional: **Clash Verge / Mihomo** running for Direct vs Proxy traffic split & connection control

### Build, Test & Deploy

```powershell
# Run the full unit test suite (50 tests, zero external runtime dependencies in app/telemetry)
dotnet test PrismMonitor.sln -c Release

# Deploy the default < 1 MB framework-dependent single-file build + refresh shortcut
./scripts/deploy-local.ps1

# Or deploy a standalone zero-runtime portable single-file binary
./scripts/deploy-local.ps1 -SelfContained
```

### Diagnostic & Automation CLI Flags

```powershell
# Run headless 3-second telemetry & Mihomo integration audit (JSON output)
PrismMonitor.App.exe --self-test

# Render all UI surfaces (Dark/Light tray, taskbar, pill, 4 dashboard tabs) at 1.5x DPI to PNG
PrismMonitor.App.exe --preview ./screenshots

# Gracefully stop the running background instance over named-pipe IPC
PrismMonitor.App.exe --quit
```

### Keyboard Shortcuts
| Shortcut | Scope | Action |
| :--- | :--- | :--- |
| **`Alt + F12`** | Global | Toggle click-through Game HUD overlay |
| **`Ctrl + 1` .. `Ctrl + 4`** | Dashboard | Switch between Overview, Network, Compute, Settings tabs |
| **`Ctrl + F`** | Dashboard | Focus process search box |
| **`Ctrl + P`** | Dashboard | Toggle window pin / auto-hide |
| **`Esc`** | Dashboard / Tray Menu | Hide window cleanly |

### Permissions & UAC-Free Autostart
- **Standard User**: Unlocks NVIDIA GPU load/VRAM/power/clocks (`NVML`), per-process CPU/RAM/GPU/VRAM/Disk I/O, 16-core CPU bars, laptop battery %, Clash Verge proxy attribution & live connection termination, and Win11 ETW FPS.
- **Administrator**: Additionally unlocks system-wide kernel ETW (`NetworkTCPIP`) attribution for direct traffic bypassing the proxy.
- **One-Click Autostart**: Settings includes a Windows Task Scheduler (`schtasks`) setup for silent UAC-free elevated startup on logon.

---

## ❓ FAQ

<details>
<summary><b>1. How is the binary only 0.72 MB while the portable mode is ~65 MB?</b></summary>
<br />
PrismMonitor defaults to <b>framework-dependent single-file</b> deployment (using the system's shared .NET 8 Desktop Runtime). Because we eliminated heavy third-party packages like <code>TraceEvent</code> (~5 MB) and WinForms/<code>System.Drawing</code>, the entire application, telemetry collectors, and vector Fluent assets pack into <code>756,395</code> bytes. If you want zero prerequisites on a fresh Windows PC, pass <code>-SelfContained</code>.
</details>

<details>
<summary><b>2. Is the Game FPS / Frametime monitor safe with anti-cheat systems?</b></summary>
<br />
Yes. <code>EtwFpsCollector</code> passively listens to Windows ETW kernel/graphics present events (<code>DXGI</code> &amp; <code>D3D9</code>) out-of-process using native <code>advapi32.dll</code> APIs. It never injects DLLs, hooks game memory, or installs kernel drivers.
</details>

<details>
<summary><b>3. Why are CPU/SSD temperature sensors intentionally omitted?</b></summary>
<br />
Reading motherboard EC / thermal sensors on Windows typically requires loading kernel drivers like <code>WinRing0</code> or <code>PawnIO</code> (often flagged by anti-cheat / Windows Defender Smart App Control). PrismMonitor stays strictly <b>zero-driver</b>, relying exclusively on official Windows user-mode APIs and NVIDIA NVML.
</details>

<details>
<summary><b>4. How does PrismMonitor avoid double-counting traffic in Clash TUN mode?</b></summary>
<br />
<code>EtwNetworkCollector</code> explicitly filters loopback, link-local, and Mihomo TUN Fake-IP ranges (<code>198.18.0.0/15</code>), while <code>TrafficFusionEngine</code> correlates physical NIC ground truth with Mihomo active connection deltas and marks the proxy core process separately.
</details>

---

## 🗺 Roadmap

- [x] **v1.2–v1.4**: Zero-jitter Win11 taskbar, per-core CPU bars, Disk I/O, Mihomo pipe control & 7-day charts
- [x] **v1.5–v1.7**: 5 theme modes, Game HUD v2 (`0.1% Low` + frametime graph), smart hysteresis alerts, zero-driver slimming
- [x] **v1.8–v1.9**: Zero-WinForms native Win32 tray, custom Fluent tray popup, 3 taskbar styles, crystal icon & visual QA fixes
- [x] **v2.0**: Zero external NuGet packages (`NativeEtwSession`), `0.72 MB` binary, lazy UI lifecycle & `SoftwareOnly` memory optimization
- [ ] **Next**: Multi-language UI localization (English UI toggle), customizable taskbar metric templates, signed GitHub Releases via tag CI

---

## 🤝 Contributing

Contributions, issues, and feature requests are welcome! Read the [Contributing Guide](CONTRIBUTING.md), [Security Policy](SECURITY.md), and [Code of Conduct](CODE_OF_CONDUCT.md) before opening a PR.

## 📈 Star History

<div align="center">
  <a href="https://www.star-history.com/#RolandHuang17/PrismMonitor&Date">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=RolandHuang17/PrismMonitor&type=Date&theme=dark" />
      <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/svg?repos=RolandHuang17/PrismMonitor&type=Date" />
      <img alt="Star History Chart" src="https://api.star-history.com/svg?repos=RolandHuang17/PrismMonitor&type=Date" width="760" />
    </picture>
  </a>
</div>

## 📄 License

Distributed under the **MIT License**. See [LICENSE](LICENSE) for full details.
