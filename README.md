<div align="center">

<img src="docs/icon.png" alt="WinDvb Icon" width="96" height="96" />

# WinDvb

**Native Windows DVB-T TV, FM Stereo RDS & DAB/DAB+ Radio Studio**  
*Direct Microsoft WinUSB drivers · Zero WebView · Zero Java · Hardware-verified RTL-SDR Blog V4 support*

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=for-the-badge&color=22d3ee&labelColor=0f172a)](https://github.com/virutas7/WinDvb/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/virutas7/WinDvb/total?style=for-the-badge&color=10b981&labelColor=0f172a)](https://github.com/virutas7/WinDvb/releases)
[![Platform](https://img.shields.io/badge/Windows%2010%2F11-x64-0ea5e9?style=for-the-badge&labelColor=0f172a)](https://virutas7.github.io/WinDvb/)
[![License](https://img.shields.io/badge/License-GPL--3.0-f59e0b?style=for-the-badge&labelColor=0f172a)](LICENSE)

[**Download Installer (v3.3.1)**](https://github.com/virutas7/WinDvb/releases/download/v3.3.1/WinDvb-Setup-3.3.1.exe) · [**Portable ZIP**](https://github.com/virutas7/WinDvb/releases/download/v3.3.1/WinDvb-3.3.1-win-x64.zip) · [**Official Website**](https://virutas7.github.io/WinDvb/) · [**Android PR #84**](https://github.com/signalwareltd/AndroidDvbDriver/pull/84)

</div>

---

## Built for Fun (Vibecoded & Open to Experimentation)

> **Full transparency:** WinDvb is a hobby project built **purely for fun, curiosity, and RF tinkering** — **vibecoded** using AI coding agents and tested hands-on against real hardware (an RTL-SDR Blog V4 on a balcony dipole and indoors).
>
> It's not trying to be commercial enterprise software. You're warmly invited to **download it, break it, fork it, poke at the registers, or throw your own AI agent at it** to add new features or support other dongles! Check out [**`AGENTS.md`**](AGENTS.md) for the full architecture, hardware safety rules (like keeping Bias-T strictly off), build commands, and fun ideas to hack on.

---

## Screenshots

### Live TV & Channel Guide (DVB-T Hardware Demodulator)
![WinDvb 3.3.1 Live TV and Channel Guide](docs/screenshots/live-tv.png)

### Radio Studio — WBFM Stereo + IEC 62106 RDS
![WinDvb 3.3.1 Radio Studio FM Stereo RDS](docs/screenshots/radio-fm.png)

### Radio Studio — Band III DAB / DAB+ (Mode I OFDM · `welle.io` Architecture)
![WinDvb 3.3.1 Radio Studio DAB/DAB+](docs/screenshots/radio-dab.png)

---

## Why WinDvb?

Most RTL-SDR owners — especially **RTL-SDR Blog V4** users — are told their dongle cannot receive native DVB-T television because standard Windows BDA drivers don't support the V4's custom R828D wiring (`28.8 MHz` shared TCXO, `GPIO5` RF switch, notch filter, and Bias-T safety).

**WinDvb** talks directly to your USB tuner over **Microsoft WinUSB** in pure **C# (.NET 8 + WPF)** and switches seamlessly between **hardware DVB-T demodulation** and **SDR IQ baseband** for **FM Stereo RDS** and **DAB/DAB+** — all inside one lightweight native desktop app with **embedded LibVLC 3.0.24** (zero local HTTP server by default, zero WebView2, zero Java).

---

## Key Features (`v3.3.1`)

| Module | Capabilities |
| :--- | :--- |
| **Live Digital TV (DVB-T)** | Hardware RTL2832U demodulator, zero-HTTP RAM MPEG-TS streaming to embedded LibVLC, DXVA2/D3D11VA GPU hardware decoding ON by default, multi-audio & subtitle tracks, lossless `.TS` DVR recording, Channel Guide & favorites. |
| **FM Radio + Full RDS** | Exact `960 kHz` IQ baseband (zero drift on `28.8 MHz` XTAL), 2-thread zero-stutter USB/DSP pipeline, 19 kHz stereo pilot PLL, 50/75 µs de-emphasis, linear-phase 57 kHz Manchester matched-filter **IEC 62106 RDS** with 1-bit FEC (**PI, PS, RadioText, PTY, TP/TA, CT, AF**), Smart RF AGC + manual gain (`0.0–49.6 dB`), auto-scanner (`87.5–108.0 MHz`), and persistent presets. |
| **DAB / DAB+ (Band III)** | Modeled on `AlbrechtL/welle.io`: complete 38-channel Band III plan (`5A–13F`, `174.928–239.200 MHz`), `2.048 MS/s` Mode I OFDM (`2048`-FFT, NULL-symbol sync & SNR, cyclic-prefix frequency offset), 64-state Rate-1/4 Viterbi FIC decoder, CRC-16-CCITT, FIG `0/1`/`0/2`/`1/0`/`1/1` ensemble/service parser, and 1-click engine self-test. |
| **Signal & RF Lab** | Live SNR oscilloscope, PLL/Signal/Carrier/Viterbi/Sync LEDs, half-wave dipole length calculator, UHF Spectrum Sweep (Ch 21–60), live MPEG-TS PID Inspector, 10-band LibVLC Audio Equalizer, and live picture/lip-sync tweaks. |
| **Hardware Safety** | **Bias-T (`GPIO0`) is strictly locked to 0V OFF** in code with a hardware safety interlock so passive antennas and dongles are never at risk. |

---

## Supported USB Hardware

| Device Family | Chipsets / Tuners | Standards | Status |
| :--- | :--- | :--- | :--- |
| **RTL-SDR Blog V4** | RTL2832U + R828D (`28.8 MHz` TCXO, Bias-T 0V OFF) | DVB-T · FM RDS · DAB/DAB+ | **Hardware-verified** |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D, FC0012/13, E4000 | DVB-T · FM RDS · DAB/DAB+ | **Supported (WinUSB)** |
| **Astrometa** | RTL2832P + MN88473 / CXD2837ER | DVB-T / T2 / C | Experimental (firmwares bundled) |
| **MyGica / Geniatech** | T230, T230C, T230C2, PT362 (Si2168 + Si2157) | DVB-T / T2 / C | Experimental |
| **AF9035 / IT9135 / IT9303** | Afatech / ITE USB DVB-T | DVB-T | Experimental |

> **Hardware Note:** The Realtek RTL2832U's built-in hardware demodulator supports **DVB-T only** (not DVB-T2). FM Radio and DAB/DAB+ run in native SDR IQ mode over the exact same WinUSB driver.

---

## Quick Start (3 Steps)

1. **Install WinDvb:** Download and run [**`WinDvb-Setup-3.3.1.exe`**](https://github.com/virutas7/WinDvb/releases/download/v3.3.1/WinDvb-Setup-3.3.1.exe) (or extract the portable [**`WinDvb-3.3.1-win-x64.zip`**](https://github.com/virutas7/WinDvb/releases/download/v3.3.1/WinDvb-3.3.1-win-x64.zip)).
2. **Bind WinUSB once per dongle:** Use the installer's built-in **WinUSB Assistant** (or [Zadig](https://zadig.akeo.ie/) → `Options` → `List All Devices` → select `Bulk-In, Interface (Interface 0)` → **WinUSB** → **Replace Driver**).
3. **Connect & Scan:** Click **Connect**, scan your region for **DVB-T TV**, or open **Radio → Auto-Scan FM / DAB+**!

---

## Privacy & Anonymous Diagnostics

WinDvb collects anonymous technical diagnostics (install/startup timings, RF SNR/lock metrics, FM/DAB scan diagnostics, and scrubbed crash traces) to help fix driver and reception issues across regions. It **never** collects IP addresses, usernames, hostnames, screenshots, or media content, and can be disabled anytime in **Settings → Advanced Diagnostics**.

---

## License

Licensed under the **GNU General Public License v3.0 (GPL-3.0)**.  
Built with ❤️ by [**virutas7**](https://github.com/virutas7).
