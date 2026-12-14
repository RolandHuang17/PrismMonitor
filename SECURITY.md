# Security Policy

## Architectural Safety Principles

PrismMonitor is built strictly around user-space safety and local transparency:

- **Zero Kernel Drivers**: PrismMonitor never installs, embeds, or loads third-party kernel drivers (`WinRing0`, `PawnIO`, `Npcap`, etc.).
- **Zero DLL Injection**: Game FPS / frametime monitoring uses passive Windows Event Tracing (`DXGI` / `D3D9`) out-of-process via `advapi32.dll`.
- **100% Local Telemetry**: Traffic logs (`traffic_ledger.json`) and preferences (`settings.json`) stay locally under `%LOCALAPPDATA%\PrismMonitor`. No telemetry, analytics, or usage data is ever transmitted to external servers.
- **IPC Hardening**: The single-instance named pipe (`PrismMonitor_Control`) applies explicit ACL scoping (`AuthenticatedUserSid`) and lowers pipe integrity to `Medium`.
- **Privilege Boundaries**: Standard-user execution covers almost all telemetry, proxy traffic attribution, and controls. Administrative privileges are optional and strictly used for kernel `NetworkTCPIP` direct-traffic ETW tracing or configuring scheduled autostart (`schtasks`).

## Reporting a Vulnerability

If you discover a security issue (such as named-pipe privilege escalation, unsafe P/Invoke memory handling, or arbitrary process termination outside intended controls):

1. Please **do not** open a public issue with exploit details.
2. Use GitHub's **Private Vulnerability Reporting** ("Report a vulnerability" under the repository **Security** tab) or contact the maintainer (`@RolandHuang17`) with reproduction steps and affected versions.
3. We aim to acknowledge reports within 48 hours and publish a patched release promptly.
