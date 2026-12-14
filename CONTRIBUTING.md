# Contributing to PrismMonitor

Thank you for your interest in contributing to **PrismMonitor**! We aim to keep PrismMonitor exceptionally fast, zero-driver, minimal in dependencies, and visually cohesive.

## Project Layout

- `src/PrismMonitor.Core` — Domain models, persistent settings (`SettingsStore`), 14-day traffic ledger (`TrafficLedgerStore`), hysteresis alert engine (`AlertMonitorService`), and formatting helpers.
- `src/PrismMonitor.Telemetry` — Native Win32/ETW telemetry (`NativeEtwSession`), Mihomo named-pipe client, physical NIC counters, NVML + lazy PDH GPU collectors, per-core CPU (`NtQuerySystemInformation`), and battery telemetry. **Keep zero third-party NuGet dependencies here.**
- `src/PrismMonitor.App` — WPF Fluent Glass views (`TaskbarWidgetWindow`, `FloatingPillWindow`, `DashboardFlyoutWindow`, `TrayMenuWindow`, `GameHudWindow`), pure Win32 tray host (`NativeTrayIconService`), and themes. **Do not reintroduce WinForms/`System.Drawing` or kernel drivers.**
- `tests/PrismMonitor.Tests` — xUnit test suite covering ETW packet parsers, fusion logic, alerts, formatting, and settings serialization.

## Local Development Workflow

```powershell
# Run all tests
dotnet test PrismMonitor.sln -c Release

# Build, test, publish (< 1 MB), and launch locally
./scripts/deploy-local.ps1

# Headless telemetry self-check
./publish/PrismMonitor.App.exe --self-test

# Render 1.5x DPI visual verification screenshots (taskbar, tray, pill, dashboard)
./publish/PrismMonitor.App.exe --preview ./preview_out
```

## Pull Request Guidelines

1. Keep PRs focused, clean, and well-scoped.
2. Preserve PrismMonitor's **zero-jitter taskbar invariant** (`SizeToContent="Manual"` + fixed pixel column widths).
3. Ensure `dotnet test PrismMonitor.sln -c Release` passes with zero warnings/failures, and include unit tests for any new parser or core logic.
4. For UI changes, attach `--preview` screenshots showing both DarkGlass and LightGlass where applicable.
