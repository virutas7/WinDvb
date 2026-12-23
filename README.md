# WinDvb 3.3.1 — Native Windows DVB-T TV, FM Stereo RDS & DAB/DAB+ Radio Studio

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=flat-square&color=38bdf8)](https://github.com/virutas7/WinDvb/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0ea5e9?style=flat-square)](https://virutas7.github.io/WinDvb/)
[![Runtime](https://img.shields.io/badge/.NET-8.0%20WPF%20%2B%20LibVLC-10b981?style=flat-square)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-GPL--3.0-slate?style=flat-square)](LICENSE)

**WinDvb** is a **100% native Windows desktop Digital TV player** built with **C# (.NET 8 + WPF)** and **embedded LibVLC** — zero WebView2, zero HTML wrapper, zero Java. It drives USB DVB-T/T2/C tuners directly over **Microsoft WinUSB**, including hardware-verified native support for the **RTL-SDR Blog V4**.

🌐 **Official Website & Downloads:** [https://virutas7.github.io/WinDvb/](https://virutas7.github.io/WinDvb/)

---

## What's New in 3.3.1

- **New Dedicated Radio Studio (FM Stereo RDS + DAB/DAB+)** — Seamless hardware mode switching between RTL2832U native DVB-T demodulation and SDR IQ baseband over the exact same WinUSB driver (zero extra drivers, Bias-T kept strictly 0V OFF).
- **WBFM Stereo + Full IEC 62106 RDS Decoder** — Exact 960 kHz IQ baseband (zero drift on 28.8 MHz XTAL), 19 kHz stereo pilot PLL, 50/75 µs de-emphasis, linear-phase 57 kHz Manchester matched-filter RDS decoder (PI, PS, RadioText 2A/2B, PTY, TP/TA, MS, CT, AF), Smart Software AGC + manual RF gain (`0.0–49.6 dB`), FM band auto-scanner (`87.5–108.0 MHz`), native WinMM stereo PCM audio, and persistent saved stations (`radio_stations.json`).
- **Band III DAB / DAB+ Engine (Modeled on `welle.io`)** — Complete 38-channel Band III plan (`5A–13F`, `174.928–239.200 MHz`), `2.048 MS/s` Mode I OFDM (`2048`-FFT, NULL-symbol sync & SNR, cyclic-prefix fine frequency offset), 64-state Rate-1/4 Viterbi FIC decoder, CRC-16-CCITT, FIG `0/1`/`0/2`/`1/0`/`1/1` ensemble & service parser, persistent DAB service store, and built-in deterministic self-test.
- **Clean "Modern RF Studio" Redesign** — Replaces the v3.2 Frutiger Aero theme with a crisp, high-contrast obsidian & cyan/emerald/amber instrument layout with live 64-bin baseband spectrum and stereo VU meters.
- **Zero-HTTP RAM TV Playback & GPU Decoding** — Direct 188-byte MPEG-TS to embedded LibVLC 3.0.24 in memory with DXVA2/D3D11VA hardware decoding enabled by default.

---

## Supported USB Hardware

| Device Family | Chipsets / Tuners | Standards | Status |
| :--- | :--- | :--- | :--- |
| **RTL-SDR Blog V4** | RTL2832U + R828D (28.8 MHz TCXO, Bias-T 0V safe) | DVB-T · FM RDS · DAB/DAB+ | **Hardware-verified** |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D, FC0012/13, E4000 | DVB-T · FM RDS · DAB/DAB+ | **Supported (WinUSB)** |
| **Astrometa** | RTL2832P + MN88473 / CXD2837ER | DVB-T / T2 / C | Experimental (firmwares bundled) |
| **MyGica / Geniatech** | T230, T230C, T230C2, PT362 (Si2168 + Si2157) | DVB-T / T2 / C | Experimental (full tune WIP) |
| **AF9035 / IT9135 / IT9303** | Afatech / ITE USB DVB-T | DVB-T | Experimental (full tune WIP) |

---

## Quick Start

1. **Bind WinUSB once per dongle:** Run [Zadig](https://zadig.akeo.ie/) → `Options` → `List All Devices` → select your tuner (`Bulk-In, Interface (Interface 0)`) → select **WinUSB** → **Replace Driver**.
2. **Install WinDvb:** Download **`WinDvb-Setup-3.3.1.exe`** from the [Latest Release](https://github.com/virutas7/WinDvb/releases/latest) (or extract `WinDvb-3.3.1-win-x64.zip`).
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
