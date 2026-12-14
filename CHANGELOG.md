# Changelog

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
