<div align="center">

<img src="docs/banner.svg" alt="WinDvb — Native Windows DVB-T TV, FM Stereo RDS & DAB/DAB+ Radio Studio" width="100%" />

<br/><br/>

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=for-the-badge&color=22d3ee&labelColor=0f172a)](https://github.com/virutas7/WinDvb/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/virutas7/WinDvb/total?style=for-the-badge&color=10b981&labelColor=0f172a)](https://github.com/virutas7/WinDvb/releases)
[![Platform](https://img.shields.io/badge/Windows%2010%2F11-x64-0ea5e9?style=for-the-badge&labelColor=0f172a)](https://virutas7.github.io/WinDvb/)
[![License](https://img.shields.io/badge/License-GPL--3.0-f59e0b?style=for-the-badge&labelColor=0f172a)](LICENSE)

[**Download Installer (v4.1.0)**](https://github.com/virutas7/WinDvb/releases/download/v4.1.0/WinDvb-Setup-4.1.0.exe) &nbsp;·&nbsp; [**Portable ZIP**](https://github.com/virutas7/WinDvb/releases/download/v4.1.0/WinDvb-4.1.0-win-x64.zip) &nbsp;·&nbsp; [**Official Website**](https://virutas7.github.io/WinDvb/) &nbsp;·&nbsp; [**Changelog**](CHANGELOG.md) &nbsp;·&nbsp; [**AGENTS.md**](AGENTS.md) &nbsp;·&nbsp; [**Android PR #84**](https://github.com/signalwareltd/AndroidDvbDriver/pull/84)

</div>

---

> [!NOTE]
> **Built for fun, vibecoded & open to experimentation:** WinDvb is a hobby open-source project created purely for entertainment, curiosity, and RF tinkering — **vibecoded** using AI coding agents and empirically tested on real USB hardware (an RTL-SDR Blog V4). It isn't trying to be corporate software: feel free to **download it, fork it, break it, inspect the registers, or point your own AI coding agent at [`AGENTS.md`](AGENTS.md)** to hack on new features or test other dongles!

---

## Interface Showcase

<p align="center">
  <img src="docs/screenshots/live-tv.png" alt="WinDvb 3.3.1 Live Digital TV & Channel Guide" width="100%" />
  <br/>
  <sub><b>Live Digital TV &amp; Channel Guide</b> — Native DVB-T hardware demodulator, zero-HTTP RAM MPEG-TS pipe to LibVLC, DXVA2/D3D11VA GPU decoding</sub>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/radio-fm.png" alt="WinDvb 3.3.1 Radio Studio FM Stereo RDS" width="100%" />
      <br/>
      <sub><b>Radio Studio — WBFM Stereo + IEC 62106 RDS</b><br/>960 kHz IQ · 19 kHz Pilot PLL · 1-bit FEC RDS · Smart AGC</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/radio-dab.png" alt="WinDvb 3.3.1 Radio Studio DAB/DAB+" width="100%" />
      <br/>
      <sub><b>Radio Studio — Band III DAB / DAB+</b><br/>5A–13F · Mode I OFDM 2048-FFT · Viterbi FIC (<code>welle.io</code>)</sub>
    </td>
  </tr>
</table>

---

## Architecture at a Glance

```mermaid
flowchart LR
    USB["USB Tuner\n(RTL-SDR Blog V4 / RTL2832U)"] -->|"Microsoft WinUSB\n(Bias-T 0V OFF)"| DRV["Rtl2832Device + R82xxTuner"]
    DRV -->|"Hardware DVB-T\n188-byte MPEG-TS"| VLC["LiveTsPipeStream\n(Zero-HTTP RAM) -> LibVLC"]
    DRV -->|"SDR IQ 960 kHz\n2-Thread Channel"| FM["FmDemodulator + RdsDecoder\n-> WinMM 48 kHz Stereo"]
    DRV -->|"SDR IQ 2.048 MS/s\nMode I OFDM"| DAB["DabOfdmEngine + DabFicDecoder\n(welle.io Architecture)"]
```

---

## Key Features (`v4.1.0`)

| Module | Highlights |
| :--- | :--- |
| **1-Click Built-in USB Driver Installer (NEW!)** | **No Zadig popup, no manual tutorial, no 5 MB extra download!** WinDvb embeds signed `libusbK v3.1.0.0` (`148 KB`) and uses Windows inbox `winusb.inf`, builds & self-signs an Authenticode `.cat` catalog (`wintrust.dll` + `mssign32.dll`), binds silently via `newdev.dll`, and shows a live progress bar — right inside Setup Step 3 and the in-app **USB Driver** button! |
| **Live Digital TV (DVB-T/T2/C)** | Native multi-chipset drivers: **RTL2832U/Blog V4**, **MyGica T230/T230C/T230C2 (Si2168 + Si2157/Si2141)**, **AF9035 / IT9135**, and **Hauppauge HVR-900H (TM6010 + ZL10353)**! Zero-HTTP RAM MPEG-TS pipe into **LibVLC 3.0.24**, MPEG-2 CRC-32 validation, dynamic >64 KB buffers, DXVA2/D3D11VA HW decoding ON, lossless `.TS` DVR recording. |
| **Analog TV & Universal Capture Studio** | **Hardware-verified on real Hauppauge HVR-900H (`TM6010 0xF4`, `XC3028L v3.6`, `ZL10353 0x14`, 26.6 FPS + live SIF1 audio)!** Supports 21 `tm6000-cards.c` boards + **Universal DirectShow / UVC Capture (`dshow://`)** for EasyCAP, MS2100E/MS2109, Hauppauge USB-Live2, Empia `EM28xx`, Conexant `CX231xx`, Elgato & VHS-to-USB grabbers with **zero driver replacement** + **RTL2832U HSync-locked envelope beta**! |
| **FM Radio (RDS + HVR-900H HW FM)** | Exact `960 kHz` IQ baseband (`RTL2832U` 2-thread WBFM Stereo + IEC 62106 RDS w/ 1-bit CRC-10 FEC, Smart AGC, band scanner) **AND** native **Hauppauge HVR-900H Hardware FM Radio (`XC3028L + SIF1`)**! |
| **DAB / DAB+ (Band III)** | Modeled on `AlbrechtL/welle.io`: complete 38-channel Band III table (`5A–13F`, `174.928–239.200 MHz`), `2.048 MS/s` Mode I OFDM (`2048`-FFT, NULL-symbol sync & SNR, cyclic-prefix frequency offset), 64-state Rate-1/4 Viterbi FIC decoder, CRC-16-CCITT, FIG `0/1`/`0/2`/`1/0`/`1/1` ensemble/service parser, and 1-click self-test. |
| **Signal & RF Lab** | Live SNR oscilloscope, PLL/Signal/Carrier/Viterbi/Sync LEDs, half-wave dipole calculator, UHF Spectrum Sweep (Ch 21–60), live MPEG-TS PID Inspector, 10-band LibVLC Audio Equalizer, and live picture/lip-sync tweaks. |
| **Hardware Safety** | **Bias-T (`GPIO0`) is locked to 0V OFF** with a hard code interlock so passive antennas and dongles are always safe. |

---

## Supported USB Hardware

| Device Family | Chipsets / Tuners | USB Driver | Standards | Status |
| :--- | :--- | :--- | :--- | :--- |
| **RTL-SDR Blog V4** | RTL2832U + R828D (`28.8 MHz` TCXO, Bias-T 0V OFF) | **WinUSB** | DVB-T · ISDB-T 1-Seg · FM RDS · DAB+ · Analog Envelope Beta | **Hardware-verified** |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D | **WinUSB** | DVB-T · ISDB-T 1-Seg · FM RDS · DAB+ · Analog Envelope Beta | **Supported** |
| **Hauppauge HVR-900H & 20+ TM6000/6010 Boards** | Trident **TM5600/TM6000/TM6010** + XC3028L + ZL10353 (TerraTec, Beholder, Twinhan, ADSTECH, Freecom, MyGica U6813) | **`libusbK`** (auto-installed) | **Analog Color TV · DVB-T · Hardware FM** | **Hardware-verified (HVR-900H live!)** |
| **Universal Analog Capture (EasyCAP / EM28xx / CX231xx)** | MacroSilicon MS2100E/MS2109, Fushicai USBTV007, Syntek STK1160, Pinnacle Dazzle, Hauppauge USB-Live2/HVR-950, Elgato | **Built-in DirectShow / UVC** | Composite / S-Video / HDMI-to-USB AV capture | **Supported (zero driver swap)** |
| **MyGica / Geniatech CXUSB** | T230, T230C, T230C2, PT362 (Si2168 + Si2157/Si2141) | **WinUSB** (auto-installed) | DVB-T · DVB-T2 · DVB-C | **Full port (firmwares bundled)** |
| **AF9035 / IT9135** | Afatech / ITE Omega integrated tuner (A835, etc.) | **WinUSB** (auto-installed) | DVB-T | **Beta port (firmwares bundled)** |

> [!IMPORTANT]
> **Why TM6010 uses `libusbK` instead of `WinUSB`:** Empirically verified on Windows 11 — TM6010 declares a non-zero Isochronous endpoint in AltSetting 0, which Windows' `winusb.sys` rejects in kernel space (`0xC000000D` / Code 10). `libusbK.sys` handles it cleanly. WinDvb's built-in **1-Click USB Driver Installer** selects and installs the right driver automatically!

> [!NOTE]
> The Realtek RTL2832U's built-in hardware demodulator supports **DVB-T only** (not DVB-T2). FM Radio, DAB/DAB+, ISDB-T 1-Seg, and Analog Envelope Beta run in native SDR IQ mode over the same WinUSB driver.

---

## Quick Start

1. **Install WinDvb:** Download and run [**`WinDvb-Setup-4.1.0.exe`**](https://github.com/virutas7/WinDvb/releases/download/v4.1.0/WinDvb-Setup-4.1.0.exe) (or extract the portable [**`WinDvb-4.1.0-win-x64.zip`**](https://github.com/virutas7/WinDvb/releases/download/v4.1.0/WinDvb-4.1.0-win-x64.zip)).
2. **1-Click Auto Driver Setup (No Zadig!):** In Setup Step 3 (or inside the app via **USB Driver**), click **Auto-Install Driver**. WinDvb automatically binds **WinUSB** (RTL2832/MyGica/AF9035) or embedded **`libusbK v3.1.0.0`** (Hauppauge HVR-900H / TM6010) with a live progress bar.
3. **DirectShow / UVC capture sticks:** Plug in EasyCAP, USB-Live2, EM28xx, or CX231xx devices and jump straight to **Analog → DirectShow / UVC** — no driver swap required!
4. **Optional CLI Checks:** Run `WinDvb.exe --self-test` (7/7 deterministic checks) or `WinDvb.exe --test-hvr900h` (live hardware verification on a connected HVR-900H).

<details>
<summary><b>Under the Hood: Why the RTL-SDR Blog V4 Works Here</b></summary>

Standard Windows BDA and legacy DVB-T drivers fail on the RTL-SDR Blog V4 because its R828D tuner is wired differently from stock 16 MHz R828D dongles. WinDvb handles the V4 directly over WinUSB by:
- Reading the 24C02 EEPROM *after* power-up (avoiding cold-boot misidentification) and running the R828D on its shared `28.8 MHz` TCXO (`XTAL_HIGH_CAP_0P`) without generic `xtalCheck()`.
- Driving `GPIO5` HIGH for VHF/UHF routing (bypassing the HF upconverter) while keeping `GPIO0` (Bias-T) strictly `0V OFF`.
- Selecting `airCable1In` (`0x60` `< 250 MHz`, `0x00` `>= 250 MHz`), keeping the notch filter (`reg 0x17`) OFF inside FM and DAB bands, and configuring R828D VGA/IFAGC cleanly.

</details>

<details>
<summary><b>Keyboard Shortcuts</b></summary>

- `Space` — Play / Stop live TV
- `M` — Mute / Unmute
- `F` / `Esc` — Toggle / Exit Fullscreen
- `R` — Start / Stop lossless `.TS` Recording
- `S` — Take PNG Snapshot
- `PgUp` / `PgDn` — Zap Previous / Next Channel
- `Ctrl+1..8` — Switch tabs (Live, Radio, Analog, Scan, DVR, Signal, Lab, Settings)

</details>

---

## Privacy & Anonymous Diagnostics

WinDvb queues anonymous technical diagnostics (install/startup timings, RF SNR/lock metrics, FM/DAB scan diagnostics, and scrubbed crash traces) to help spot driver and reception issues across regions. It **never** collects IP addresses, usernames, hostnames, screenshots, or media streams, and can be disabled anytime in **Settings → Advanced Diagnostics**.

---

## Open-Source Credits & Attributions

WinDvb builds directly on the incredible work of the open-source RF & media community:

- **[signalwareltd/AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver)** — User-space Java ports of RTL2832U, Conexant CXUSB (`Si2168`/`Si2157`), and Afatech `AF9035`/`IT9135` drivers.
- **[osmocom/rtl-sdr](https://github.com/osmocom/rtl-sdr) & [rtlsdrblog/rtl-sdr-blog](https://github.com/rtlsdrblog/rtl-sdr-blog)** — RTL-SDR Blog V4 `28.8 MHz` R828D triplexer, notch filter, and SDR IQ register sequences.
- **[AlbrechtL/welle.io](https://github.com/AlbrechtL/welle.io)** — Band III DAB / DAB+ Mode I OFDM & FIC Viterbi decoding architecture.
- **LinuxTV `v4l-dvb`** — Reference kernel drivers (`tm6000`, `tuner-xc2028`, `zl10353`, `si2168`, `si2157`, `af9035`, `af9033`, `it913x`).
- **[VideoLAN LibVLCSharp](https://github.com/videolan/libvlcsharp)** & **[libusbK](https://github.com/mcuee/libusbK) / [Zadig (libwdi)](https://zadig.akeo.ie/)** — Native playback & user-mode USB drivers.
- **[AlexandreRouma/SDRPlusPlus](https://github.com/AlexandreRouma/SDRPlusPlus)** — Dark RF studio visual layout inspiration.

---

## Contributing & License

Want to add DAB+ MSC audio playback, test another USB tuner, or experiment with new DSP ideas? Read [**`AGENTS.md`**](AGENTS.md) and open a PR or issue!

Licensed under the **GNU General Public License v3.0 (GPL-3.0)** · Built for fun by [**virutas7**](https://github.com/virutas7).
