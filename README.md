# WinDvb 3.0.0 — Native Digital TV Player & WinUSB Driver Suite for Windows

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=flat-square&color=38bdf8)](https://github.com/virutas7/WinDvb/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0ea5e9?style=flat-square)](https://virutas7.github.io/WinDvb/)
[![Runtime](https://img.shields.io/badge/.NET-8.0%20WPF%20%2B%20LibVLC-10b981?style=flat-square)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-GPL--3.0-slate?style=flat-square)](LICENSE)

**WinDvb** is a **100% native Windows desktop Digital TV player** built with **C# (.NET 8 + WPF)** and **embedded LibVLC** — zero WebView2, zero HTML wrapper, zero Java. It drives USB DVB-T/T2/C tuners directly over **Microsoft WinUSB**, including hardware-verified native support for the **RTL-SDR Blog V4**.

🌐 **Official Website & Downloads:** [https://virutas7.github.io/WinDvb/](https://virutas7.github.io/WinDvb/)

---

## What's New in 3.0.0

- **100% Native WPF + Embedded LibVLC Playback** — Native H.264, MPEG-2, HEVC, MP2, AAC, AC-3, and **E-AC-3 (Dolby Digital Plus)** decoding directly inside the app with audio track switching, hardware decoding (DXVA2/D3D11VA), and deinterlacing — no external player required.
- **Glossy Dark Media-Center Redesign + Animated Setup Guide** — Custom dark WPF theme, smooth transitions, keyboard shortcuts (`Space`, `M`, `F`/`F11`, `R`, `PgUp`/`PgDn`, `Ctrl+1..5`), and a 5-step animated first-run wizard with live WinUSB tuner detection.
- **Critical Hardware Fixes** — Fixed RTL-SDR Blog V4 cold-boot 24C02 EEPROM misdetection (preventing 28.8 MHz → 16 MHz fallback), fixed R828D PLL VCO current retry & shadow-register cache desync, replaced blocking HTTP socket writes with non-blocking `Channel<byte[]>` queues, eliminated per-chunk GC allocations, and added **EIT Now/Next** program titles.
- **DVR Library with In-App Playback** — Record lossless `.ts` multiplexes to `%USERPROFILE%\Videos\WinDvb` and play them right inside WinDvb.
- **Auto-Updater (GitHub Releases)** — Quiet background update checker with 1-click download & install.
- **Optional Opt-In Anonymous RF Diagnostics** — **Strictly OFF by default.** When explicitly enabled by the user, queues offline JSONL telemetry (OS version, USB `VID:PID`, tuned frequency, SNR/BER, and scrubbed error traces — **never** IP addresses, usernames, or video/audio content). See [tools/telemetry-worker](tools/telemetry-worker/README.md).
- **International Broadcast Scanner** — Europe UHF (Ch 21–60, 8 MHz), UK Freeview, Germany DVB-T2, France TNT, Spain TDT, Italy DTT, Australia (7 MHz VHF+UHF), Taiwan (6 MHz), and Europe Cable (DVB-C).

---

## Supported USB Hardware

| Device Family | Chipsets / Tuners | Standards | Status |
| :--- | :--- | :--- | :--- |
| **RTL-SDR Blog V4** | RTL2832U + R828D (28.8 MHz TCXO, Bias-T 0V safe) | DVB-T | **Hardware-verified** |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D, FC0012/13, E4000 | DVB-T | **Supported (WinUSB)** |
| **Astrometa** | RTL2832P + MN88473 / CXD2837ER | DVB-T / T2 / C | Experimental (firmwares bundled) |
| **MyGica / Geniatech** | T230, T230C, T230C2, PT362 (Si2168 + Si2157) | DVB-T / T2 / C | Experimental (full tune WIP) |
| **AF9035 / IT9135 / IT9303** | Afatech / ITE USB DVB-T | DVB-T | Experimental (full tune WIP) |

---

## Quick Start

1. **Bind WinUSB once per dongle:** Run [Zadig](https://zadig.akeo.ie/) → `Options` → `List All Devices` → select your tuner (`Bulk-In, Interface (Interface 0)`) → select **WinUSB** → **Replace Driver**.
2. **Install WinDvb:** Download **`WinDvb-Setup-3.0.0.exe`** from the [Latest Release](https://github.com/virutas7/WinDvb/releases/latest) (or extract `WinDvb-3.0.0-win-x64.zip`).
3. **Follow the animated Setup Guide**, click **Connect**, scan your region, and watch live TV.

---

## Privacy & Optional Telemetry

WinDvb collects **zero data by default**. If you opt in during setup or in **Settings → Anonymous RF Diagnostics**, the app queues anonymous JSONL events locally (`%LOCALAPPDATA%\WinDvb\telemetry_queue.jsonl`) containing only:
- Random anonymous install UUID, app version, OS description, CPU architecture, and .NET version
- USB `VID:PID`, driver family, tuned frequency/bandwidth, PLL/FSM lock state, SNR/BER/AGC metrics, and channel counts
- Crash stack traces with Windows usernames scrubbed (`C:\Users\<user>`)

No IP addresses, hostnames, personal files, or TV/audio streams are ever collected or transmitted.

---

## Building from Source

```powershell
git clone https://github.com/virutas7/WinDvb.git
cd WinDvb
dotnet publish src\WinDvb.App\WinDvb.App.csproj -c Release -r win-x64 --self-contained false -o dist\app-win-x64
Remove-Item -Recurse -Force dist\app-win-x64\libvlc\win-x86 -ErrorAction SilentlyContinue
Compress-Archive -Path dist\app-win-x64\* -DestinationPath src\WinDvb.Installer\payload.zip -Force
dotnet publish src\WinDvb.Installer\WinDvb.Installer.csproj -c Release -r win-x64 --self-contained false -o dist\installer-out
```

## License

Licensed under **GNU General Public License v3.0** ([LICENSE](LICENSE)). Driver architecture and firmwares inspired by Martin Marinov's [AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver).
