# Caudalio

[![CI](https://github.com/jmarc9901/caudalio/actions/workflows/ci.yml/badge.svg)](https://github.com/jmarc9901/caudalio/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/jmarc9901/caudalio)](https://github.com/jmarc9901/caudalio/releases/latest)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-blue.svg)](LICENSE)

*[Leer en español](README.md)*

**Caudalio** (from Spanish *caudal*, flow rate, + I/O) is a Windows desktop
bandwidth monitor that answers five questions:

1. How fast does this PC's connection go up and down?
2. How is that bandwidth shared across devices on the local network?
3. How much bandwidth does each application consume?
4. Which exact software is using it (name, path, publisher, signature)?
5. Can a specific application's traffic be limited or redirected?

**Status: v1.0 final product.** A complete WPF application with a
self-contained executable, installer, unit tests, CI and automated GitHub
releases. The user interface and the primary documentation are in Spanish.

**Developer:** Juan Marcos Bravo Medina - JMarc · Santiago de Cuba, Cuba ·
<https://github.com/jmarc9901/caudalio>

## Download

Latest release: <https://github.com/jmarc9901/caudalio/releases/latest>

| Asset | Purpose |
|---|---|
| `Caudalio-Setup-1.0.1.exe` | Installer (Inno Setup): copies the app to Program Files, creates shortcuts, optional elevated logon task |
| `Caudalio.exe` | Portable, self-contained win-x64 executable (.NET 8 bundled) |
| `Caudalio-1.0.1-win-x64.zip` | Portable folder with `Caudalio.exe`, Spanish quick guide and license |
| `SHA256SUMS.txt` | SHA-256 checksums |

The app requests elevation (UAC) at startup because the ETW kernel session
requires administrator rights. The current executable is not signed with a
commercial certificate, so SmartScreen may warn on first run.

## Features

- **Live**: real NIC throughput, 3-minute chart, per-process usage with
  publisher and digital signature (embedded Authenticode or Windows catalog),
  pause/resume and clear.
- **History**: SQLite storage with configurable retention (3 to 365 days),
  6 h / 24 h / 7 d / 30 d ranges, timeline, per-application ranking and CSV
  export.
- **Local network**: subnet ping sweep, ARP table, OUI vendor lookup, reverse
  DNS / NetBIOS name resolution and device type heuristics.
- **Speed test**: latency, jitter, download and upload against Cloudflare
  (configurable URLs) with result history.
- **Limits**: per-application **upload** cap using Windows QoS
  (`New-NetQosPolicy` + `ThrottleRate`), persisted and reapplied at startup.
- **Settings**: tray behaviour, close-to-tray while capture keeps running,
  start with Windows (elevated scheduled task), update check against GitHub
  Releases and an About card.
- **Diagnostics**: `--smoke`, `--smoke-ui`, `--smoke-lan`, `--smoke-speed`,
  `--smoke-qos`, `--smoke-history`, `--smoke-startup`, `--smoke-update`.

## Known limitations

- **Upload-only throttling.** Windows offers no per-process download cap
  without a kernel driver. Guaranteed shaping and traffic redirection require
  a signed WFP driver (not included; needs an EV certificate and Microsoft
  attestation).
- **Per-device LAN traffic** cannot be observed from this PC; it requires
  router access (SNMP/API) or an agent on each device.
- **ETW coverage** measures IP payload, so it is slightly below NIC counters
  (headers are excluded). Coverage is shown in the status bar.
- **Capture runs while the app is running** (including when closed to tray).
  A Windows service for capture across user sessions is planned.
- **Unsigned binary.** The release workflow supports Authenticode signing via
  secrets (`SIGNING_PFX_BASE64`, `SIGNING_PFX_PASSWORD`); no certificate is
  bundled.

## Build, test and package

Requirements: Windows 10/11 x64, .NET 8 SDK and Inno Setup 6 (for the installer).

```powershell
./scripts/build.ps1 -Installer
dotnet test tests\Caudalio.Core.Tests\Caudalio.Core.Tests.csproj -c Release
```

`scripts/build.ps1` runs the 95 xUnit tests, publishes `dist\Caudalio.exe`,
creates the portable ZIP, builds `dist\Caudalio-Setup-<version>.exe` with Inno
Setup, optionally signs with `scripts\sign.ps1` (`-Sign`) and writes
`dist\SHA256SUMS.txt`.

## Architecture

- `src/Caudalio.Core`: UI-free engine (ETW capture, process identity and
  signatures, NIC counters, SQLite history, LAN discovery, speed test, QoS
  limiter, startup task, update checker, settings).
- `src/Caudalio.App`: WPF UI (dark theme, six sections, tray icon, smoke
  modes).
- `tests/Caudalio.Core.Tests`: unit tests for the engine.
- `Directory.Build.props`: single source of the product version.
- `installer/`, `scripts/`, `.github/workflows/`: packaging, CI and release
  automation.

## License

GNU Affero General Public License v3.0 (AGPL-3.0). See [`LICENSE`](LICENSE).
For proprietary use under a commercial license, contact the author.

Copyright (c) 2026 Juan Marcos Bravo Medina (JMarc) - Santiago de Cuba.
