# WinDvb 3.2.0 — Frutiger Aero Native Digital TV Player & WinUSB Driver Suite

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=flat-square&color=38bdf8)](https://github.com/virutas7/WinDvb/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0ea5e9?style=flat-square)](https://virutas7.github.io/WinDvb/)
[![Runtime](https://img.shields.io/badge/.NET-8.0%20WPF%20%2B%20LibVLC-10b981?style=flat-square)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-GPL--3.0-slate?style=flat-square)](LICENSE)

**WinDvb** is a **100% native Windows desktop Digital TV player** built with **C# (.NET 8 + WPF)** and **embedded LibVLC** — zero WebView2, zero HTML wrapper, zero Java. It drives USB DVB-T/T2/C tuners directly over **Microsoft WinUSB**, including hardware-verified native support for the **RTL-SDR Blog V4**.

🌐 **Official Website & Downloads:** [https://virutas7.github.io/WinDvb/](https://virutas7.github.io/WinDvb/)

---

## What's New in 3.2.0

- **Frutiger Aero + Skeuomorphic Hardware UI & New RF Icon** — Glossy sapphire-aqua desktop chrome, recessed VFD/LCD status deck, jewel LED indicators, matching installer & website, and a custom antenna + oscilloscope + SMA icon.
- **Instant Async Startup & GPU Decoding ON** — Off-UI-thread `LibVLC` initialization and VID/PID pre-filtered USB discovery make startup snappy while DXVA2/D3D11VA hardware decoding is enabled by default.
- **Live Video, Audio Lip-Sync & Buffer Controls** — Real-time brightness, contrast, saturation, gamma, audio delay (`-500..+500 ms`), and live caching buffer slider (`300..2000 ms`).
- **100% Native Zero-HTTP Playback** — Feeds aligned 188-byte MPEG-TS packets directly into embedded **LibVLC 3.0.24** in RAM via `StreamMediaInput` (zero local HTTP server by default; optional LAN HTTP server available in RF Lab).
- **Experimental RF & Audio Lab** — Interactive **UHF Spectrum Sweep (Ch 21–60)**, live **MPEG-TS PID Inspector**, native **10-band LibVLC Audio Equalizer**, **Channel-Pack `.json` Plugins**, and optional post-recording hook.
- **Elevated Admin Installer with Live WinUSB Assistant** — Installs system-wide to `C:\Program Files\WinDvb`, detects USB DVB tuners & current driver in real time, launches official signed **Zadig 2.9** elevated, and records anonymous install duration/status metadata.
- **Anonymous Technical Diagnostics (Default-On, Manual Off)** — Quietly queues anonymous install timing, startup performance, RF metrics, LibVLC decode proof counters, and scrubbed crash traces (disable anytime in **Settings → Advanced Diagnostics**). **Never** collects IP addresses, usernames, hostnames, screenshots, or video/audio content.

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
2. **Install WinDvb:** Download **`WinDvb-Setup-3.2.0.exe`** from the [Latest Release](https://github.com/virutas7/WinDvb/releases/latest) (or extract `WinDvb-3.2.0-win-x64.zip`).
3. **Follow the animated Setup Guide**, click **Connect**, scan your region, and watch live TV.

---

## Privacy & Anonymous Diagnostics

WinDvb enables anonymous technical diagnostics by default (you can disable it anytime in **Settings → Advanced Diagnostics**). The app queues JSONL events locally (`%LOCALAPPDATA%\WinDvb\telemetry_queue.jsonl`) containing only:
- Random anonymous install UUID, app version, OS description, CPU architecture, and .NET version
- Install completion metadata (duration, WinUSB ready state, tuner count, installer error if any) and startup performance timings (`uiReadyMs`, `libVlcReadyMs`, `usbScanMs`, `totalReadyMs`)
- USB `VID:PID`, driver family, tuned frequency/bandwidth, PLL/FSM lock state, SNR/BER/AGC metrics, and channel counts
- LibVLC decode proof counters (resolution, decoded video/audio counts, lost pictures, demux bitrate)
- Crash stack traces with Windows usernames scrubbed (`C:\Users\<user>`)

No IP addresses, hostnames, screenshots, personal files, or TV/audio streams are ever collected or transmitted.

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
