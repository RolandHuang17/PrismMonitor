# Changelog

## [v2.0.0] - 2026-12-15
### Ultra-Light Zero-Dependency Architecture (Zero Feature Loss)
- **Removed `Microsoft.Diagnostics.Tracing.TraceEvent` (`NativeEtwSession`)**: Replaced the ~5 MB third-party `TraceEvent` / `msdia140.dll` / `KernelTraceControl.dll` dependency graph with a zero-dependency native Win32 `advapi32.dll` (`StartTraceW`, `ControlTraceW`, `EnableTraceEx2`, `OpenTraceW`, `ProcessTrace`, `CloseTrace`) ETW wrapper in `PrismMonitor.Telemetry` — preserving kernel TCP/IP network tracing and zero-injection DXGI/D3D9 FPS + 1%/0.1% Low collection with zero allocations per event.
- **Eliminated GPU Driver & Shader Memory Bloat**: Enabled `RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly` at startup and replaced GPU pixel-shader `DropShadowEffect` elements with crisp zero-shader border halos, unloading ~157 MB of virtual address space (`nvgpucomp64.dll`, `nvd3dumx.dll`, `D3DCompiler_47_cor3.dll`) without hurting CPU.
- **Tuned .NET 8 GC & Working Set Trimming**: Enabled `System.GC.ConserveMemory=9` alongside `ServerGarbageCollection=false` and LOH-compacting idle trims.
- **Lazy Window & Idle Telemetry Gating**: Deferred construction of `DashboardFlyoutWindow`, `TrayMenuWindow`, `FloatingPillWindow`, and `GameHudWindow` until displayed; clears `DataGrid` references and trims icon cache when hidden; defers PDH GPU wildcard initialization until `HighFrequencyDetailMode` (or non-NVML fallback); uses fast `OpenProcess` + `QueryFullProcessImageNameW` in `ProcessResourceCollector.ResolvePid`; and skips full 300-process / 16-core enumeration while sitting idle in the tray/taskbar on NVML systems.
- **Sub-1 MB Framework-Dependent Single-File Build**: Updated `scripts/deploy-local.ps1` to publish a sub-1 MB single-file binary by default (automatically configuring User `DOTNET_ROOT` + `WM_SETTINGCHANGE` when .NET 8 Desktop Runtime lives in user-local installation) with `-SelfContained` available for standalone portable distribution.
- **Tests**: Added unit tests (`NativeEtwParserTests`) verifying IPv4/IPv6 kernel ETW TCP/UDP packet payload parsing and allocation-free IP exclusion rules.

## [v1.9.0] - 2026-12-15
### Fixed & Refined (Visual QA Polish Pass)
- **Tray Menu Header Anti-Clipping (`TrayMenuWindow`)**: Widened the tray popup from `264px` to `296px` with separated telemetry columns (`Auto` / `10px` / `*`) so live speeds (`↓ / ↑`) and `CPU / GPU / RAM` metrics never clip or collide in both dark and light themes.
- **Taskbar Arrow-to-Number Grouping & Micro-Bar Breathing (`TaskbarWidgetWindow`)**: Paired each `↓` / `↑` glyph tightly beside its own speed value while keeping a clean horizontal gap between download and upload pairs inside fixed-width columns (preserving `0px` jitter), and gave the 2px CPU/GPU/RAM micro-bars vertical breathing room below baselines.
- **DataGrid Star-Column Resilience (`DashboardFlyoutWindow` & Preview Pipeline)**: Added `MinWidth` guards across all star-sized DataGrid columns (`NetProcessGrid`, `ProxyConnGrid`, `ComputeProcessGrid`) so columns never collapse during tab transitions, plus a `ContextIdle` WPF dispatcher pump in `--preview`.
- **Overview Footer Readability**: Tightened the Overview network session/today summary and limited bottom top-process highlights to crisp non-truncated pairs (`Take(2)`).
- **Tests**: Added unit tests verifying `TaskbarVisualStyle` defaults and `SettingsStore` round-trip persistence.

## [v1.8.0] - 2026-12-15
### Redesigned & Optimized (Zero-WinForms Fluent Overhaul)
- **Removed WinForms & `System.Drawing` (`NativeTrayIconService` + `TrayMenuWindow`)**: Replaced `System.Windows.Forms.NotifyIcon`, WinForms `ContextMenuStrip`, and `System.Drawing` process icon extraction with pure Win32 `Shell_NotifyIconW` (`NOTIFYICON_VERSION_4`, `TaskbarCreated` auto-recovery), `SHGetFileInfoW`, and a custom WPF Fluent Glass `TrayMenuWindow` (`Width="264"`).
- **Bespoke Multi-Resolution Crystal Prism Icon (`Assets\PrismMonitor.ico`)**: Replaced runtime GDI icon drawing with a 4x-supersampled multi-resolution (`16..256px`) squircle prism icon with an Obsidian backdrop and glowing 4-facet cyan/violet crystal geometry.
- **Redesigned Taskbar Bar (`TaskbarVisualStyle`)**: Added three selectable taskbar visual modes (`ModernBars` default with 2px CPU/GPU/RAM micro-progress bars, `CompactMinimal`, and `NetFocus`), glowing Direct/Proxy status dots, rich glass hover card tooltip with Direct/Proxy ratio bar, and calm monochrome + alert typography.
- **Fluent Glass UI Polish Across Pill, Dashboard & Sparklines**: Added `FluentToggleSwitchStyle`, `IconButtonStyle`, custom glass tooltips, recessed `SegmentedBgBrush` navigation dock, smoother Catmull-Rom Bezier splines (`SparklineCanvas`), crisp vector Prism emblems in headers, and `--preview <dir>` headless visual rendering harness.

## [v1.7.0] - 2026-12-15
### Removed & Simplified
- **Zero-Driver Lean Edition (Temperature & Sensor Stack Removed)**: Completely removed all CPU/GPU/SSD temperature telemetry, temperature alert rules, temperature UI readouts across Taskbar/Pill/GameHUD/Dashboard, the `SensorsGrid` hardware sensor table, and the `LibreHardwareMonitorLib` / `PawnIO` kernel driver dependency.
- **Taskbar & Settings Redesign**: Narrowed the fixed zero-jitter taskbar widget from `344px` to `308px` (replacing SSD temp with real-time Disk R/W throughput `DSK` when FPS is inactive), and redesigned Tab 4 (`系统设置`) into a clean two-column settings layout.

## [v1.6.0] - 2026-12-15
### Added
- **Smart Threshold Alert Engine (`AlertMonitorService`)**: Evaluates CPU temp, GPU temp, RAM %, and optional daily Proxy traffic quota with 5-minute per-rule cooldown and hysteresis (`>= 3` units below threshold to re-arm), emitting non-intrusive tray balloon tips and maintaining a 25-item alert history in Settings.
- **Taskbar Multi-Monitor Resilience & Load Coloring**: Subscribed `TaskbarEmbedder` to `SystemEvents.DisplaySettingsChanged` for automatic monitor/DPI repositioning, and applied 3-level warning/critical colors to taskbar CPU/GPU/RAM percentages.
- **Dashboard Keyboard Shortcuts**: Added `Ctrl+1..4` (switch tabs), `Ctrl+F` (focus search box), `Ctrl+P` (toggle pin/auto-hide), alongside `Esc` (hide).
- **Benchmark & Architecture Docs**: Added [GITHUB_BENCHMARK.md](docs/GITHUB_BENCHMARK.md) and upgraded `README.md` with architecture diagram and comparison matrix.

## [v1.5.0] - 2026-12-15
### Added
- **Multi-Theme Engine & Live System Follow**: Added `NordFrost` and `CyberMidnight` themes alongside `DarkGlass` and `LightGlass`, plus real-time `System` theme tracking via `AppsUseLightTheme` and `UserPreferenceChanged`.
- **Floating Pill Enhancements (LiteMonitor Style)**: Added screen-edge auto-hide (collapses to a subtle glowing edge handle after 1.2s when docked to top/left/right edge), compact mode, opacity slider (`35%–100%`), and 3-level color alerts for CPU/GPU/RAM/Temps.
- **Pro Game HUD v2 (CapFrameX / MiniHUD Style)**: Added `0.1% Low FPS`, 60s frametime sparkline inside `GameHudWindow`, 4-corner presets (`TopLeft`, `TopRight`, `BottomLeft`, `BottomRight`, `Custom`), HUD opacity slider, and temporary drag-unlock toggle.
- **Safe On-Demand Memory Optimizer**: Added `MemoryCleanerService` (`EmptyWorkingSet` excluding foreground app, self, and protected OS processes) accessible via Overview `清理内存` button and tray context menu.

## [v1.4.0] - 2026-12-15
### Added
- **Live Mihomo Connection Control**: Added right-click context menu on the active connections table to terminate a single connection (`DELETE /connections/{id}`), close all proxy connections for an app, or copy destination host / rule & node.
- **7-Day Stacked Traffic Chart & Outbound Node Breakdown**: Extended `TrafficLedgerStore` with per-node byte tracking (`NodeBytes`), `GetDailySeries`, and `GetNodeBreakdown`, rendered in the Network tab via native `DailyTrafficChartCanvas`.
- **UTF-8 BOM CSV Export**: Added one-click `导出 CSV` in the Network tab (`TrafficLedgerStore.ExportCsv` with RFC 4180 escaping) for Today or Last 7 Days reports.
- **Gentle Direct & Proxy Latency Probe**: Added `LatencyProbeCollector` (non-blocking TCP RTT probe to `223.5.5.5:443` + on-demand/low-rate Mihomo `/proxies/{node}/delay` probe) with `测延迟` button and Overview readout.

## [v1.3.0] - 2026-12-15
### Added
- **Per-Process Disk I/O**: Added real-time per-process read/write throughput via `GetProcessIoCounters` (`ProcessResourceCollector`), aggregated in `ProcessAggregator`, shown as a new `磁盘 I/O` column + `按磁盘 I/O` sort mode in the Compute tab.
- **Per-Core CPU Bars (Zero-PDH)**: Added `PerCoreCpuCollector` using `ntdll.dll!NtQuerySystemInformation` (`SystemProcessorPerformanceInformation`, ~0.02 ms) and a custom native `CoreBarsCanvas` mini-bar visualization inside the Overview CPU card.
- **Laptop Battery & Power Telemetry**: Added `BatteryCollector` combining `GetSystemPowerStatus` with `LibreHardwareMonitorLib` (`IsBatteryEnabled = true`) to report charge %, AC/charging state, signed charge/discharge rate (W), remaining time, and battery health % in Overview Card 4 and the taskbar hover tooltip.
- **Network Adapter Selector**: Added `PreferredNetworkAdapter` setting and dropdown in Settings (`自动聚合全部物理网卡` or specific physical NIC) inspired by `TrafficMonitor`.
- **Self-Test Telemetry**: Extended `--self-test` JSON report with `perCoreCount`, `battery`, and per-process `DiskReadBps`/`DiskWriteBps`.

## [v1.2.0] - 2026-12-15
- True zero-jitter Windows 11 taskbar widget, version badge, NVML-only background GPU polling, foreground-only FPS filtering, DataGrid scroll preservation, and Fluent context menus.

## [v1.1.0] - 2026-12-15
- Adaptive background sampling, `GetSystemTimes` CPU%, Mihomo baseline seeding, 14-day persistent traffic ledger, Fluent Glass UI, and `Alt+F12` Game HUD.
