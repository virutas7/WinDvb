<div align="center">

<img src="docs/banner.svg" alt="WinDvb — Native Windows DVB-T TV, FM Stereo RDS & DAB/DAB+ Radio Studio" width="100%" />

<br/><br/>

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=for-the-badge&color=22d3ee&labelColor=0f172a)](https://github.com/virutas7/WinDvb/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/virutas7/WinDvb/total?style=for-the-badge&color=10b981&labelColor=0f172a)](https://github.com/virutas7/WinDvb/releases)
[![Platform](https://img.shields.io/badge/Windows%2010%2F11-x64-0ea5e9?style=for-the-badge&labelColor=0f172a)](https://virutas7.github.io/WinDvb/)
[![License](https://img.shields.io/badge/License-GPL--3.0-f59e0b?style=for-the-badge&labelColor=0f172a)](LICENSE)

[**Download Installer (v4.0.0)**](https://github.com/virutas7/WinDvb/releases/download/v4.0.0/WinDvb-Setup-4.0.0.exe) &nbsp;·&nbsp; [**Portable ZIP**](https://github.com/virutas7/WinDvb/releases/download/v4.0.0/WinDvb-4.0.0-win-x64.zip) &nbsp;·&nbsp; [**Official Website**](https://virutas7.github.io/WinDvb/) &nbsp;·&nbsp; [**Changelog**](CHANGELOG.md) &nbsp;·&nbsp; [**AGENTS.md**](AGENTS.md) &nbsp;·&nbsp; [**Android PR #84**](https://github.com/signalwareltd/AndroidDvbDriver/pull/84)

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

## Key Features (`v4.0.0`)

| Module | Highlights |
| :--- | :--- |
| **Live Digital TV (DVB-T/T2/C)** | Native multi-chipset drivers: **RTL2832U/Blog V4**, **MyGica T230/T230C/T230C2 (Si2168 + Si2157/Si2141)**, **AF9035 / IT9135**, and **Hauppauge HVR-900H (TM6010 + ZL10353)**! Zero-HTTP RAM MPEG-TS pipe into **LibVLC 3.0.24**, MPEG-2 CRC-32 validation, dynamic >64 KB buffers, DXVA2/D3D11VA HW decoding ON, lossless `.TS` DVR recording. |
| **Analog TV Studio (NEW in v4.0)** | Hardware color **PAL-B/G/I/DK/M, SECAM-L & NTSC-M** + **Composite / S-Video** + 48 kHz SIF1/ADC audio on **Hauppauge WinTV-HVR-900H (TM6010 via `libusbK`)** with HSync/VSync/ColorLock telemetry, brightness/contrast/saturation/hue sliders, Force Color & Swap U/V toggles, carrier scanner & local PNG snapshots. Includes **experimental RTL2832U software AM envelope beta**! |
| **ISDB-T 1-Seg (LATAM / JP)** | Experimental **Mode 3 ISDB-T 1-Seg** (`428.57 kHz` central segment) for Argentina TDA, Brazil SBTVD, Chile, Peru, Uruguay & Japan: complete UHF **Ch 14–69** plan (`+1/7 MHz` offset), `2.031746 MS/s` `2048`-FFT, CP Guard Interval auto-detect (`1/32..1/4`), DBPSK **TMCC** decoder, UHF scanner & 1-click self-test. |
| **FM Radio + Full RDS** | Exact `960 kHz` IQ baseband (`28.8 MHz / 30` → 0 Hz drift), decoupled 2-thread zero-stutter USB/DSP pipeline, 19 kHz stereo pilot PLL, 50/75 µs de-emphasis, linear-phase 57 kHz Manchester matched-filter **IEC 62106 RDS** with 1-bit CRC-10 FEC (**PI, PS, RadioText, PTY, TP/TA, CT, AF**), Smart RF AGC + manual gain (`0.0–49.6 dB`), auto-scanner (`87.5–108.0 MHz`), and persistent presets. |
| **DAB / DAB+ (Band III)** | Modeled on `AlbrechtL/welle.io`: complete 38-channel Band III table (`5A–13F`, `174.928–239.200 MHz`), `2.048 MS/s` Mode I OFDM (`2048`-FFT, NULL-symbol sync & SNR, cyclic-prefix frequency offset), 64-state Rate-1/4 Viterbi FIC decoder, CRC-16-CCITT, FIG `0/1`/`0/2`/`1/0`/`1/1` ensemble/service parser, and 1-click self-test. |
| **Signal & RF Lab** | Live SNR oscilloscope, PLL/Signal/Carrier/Viterbi/Sync LEDs, half-wave dipole calculator, UHF Spectrum Sweep (Ch 21–60), live MPEG-TS PID Inspector, 10-band LibVLC Audio Equalizer, and live picture/lip-sync tweaks. |
| **Hardware Safety** | **Bias-T (`GPIO0`) is locked to 0V OFF** with a hard code interlock so passive antennas and dongles are always safe. |

---

## Supported USB Hardware

| Device Family | Chipsets / Tuners | USB Driver | Standards | Status |
| :--- | :--- | :--- | :--- | :--- |
| **RTL-SDR Blog V4** | RTL2832U + R828D (`28.8 MHz` TCXO, Bias-T 0V OFF) | **WinUSB** | DVB-T · ISDB-T 1-Seg · FM RDS · DAB+ · Analog Envelope Beta | **Hardware-verified** |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D | **WinUSB** | DVB-T · ISDB-T 1-Seg · FM RDS · DAB+ · Analog Envelope Beta | **Supported** |
| **Hauppauge WinTV-HVR-900H** | Trident **TM6010** + XC3028L + ZL10353 | **`libusbK`** ⚠️ | **Analog Color TV (PAL/SECAM/NTSC, CVBS/S-Video)** · DVB-T · FM | **Full port (requires `libusbK`)** |
| **MyGica / Geniatech CXUSB** | T230, T230C, T230C2, PT362 (Si2168 + Si2157/Si2141) | **WinUSB** | DVB-T · DVB-T2 · DVB-C | **Full port (firmwares bundled)** |
| **AF9035 / IT9135** | Afatech / ITE Omega integrated tuner (A835, etc.) | **WinUSB** | DVB-T | **Beta port (firmwares bundled)** |

> [!IMPORTANT]
> **Hauppauge HVR-900H / TM6010 users:** Choose **`libusbK`** (NOT `WinUSB`) in Zadig! TM6010 declares a non-zero Isochronous endpoint in AltSetting 0 which Windows' built-in WinUSB rejects with **Code 10** (`STATUS_DEVICE_POWER_FAILURE`), while `libusbK.sys` handles it natively. WinDvb's installer and Analog TV tab detect this automatically.

> [!NOTE]
> The Realtek RTL2832U's built-in hardware demodulator supports **DVB-T only** (not DVB-T2). FM Radio, DAB/DAB+, ISDB-T 1-Seg, and Analog Envelope Beta run in native SDR IQ mode over the same WinUSB driver.

---

## Quick Start

1. **Install WinDvb:** Download and run [**`WinDvb-Setup-4.0.0.exe`**](https://github.com/virutas7/WinDvb/releases/download/v4.0.0/WinDvb-Setup-4.0.0.exe) (or extract the portable [**`WinDvb-4.0.0-win-x64.zip`**](https://github.com/virutas7/WinDvb/releases/download/v4.0.0/WinDvb-4.0.0-win-x64.zip)).
2. **Bind USB driver once per dongle:** Use the installer's built-in **Driver Assistant** (or [Zadig](https://zadig.akeo.ie/) → `Options` → `List All Devices`):
   - **RTL2832 / MyGica / AF9035:** select **WinUSB** → **Replace Driver**.
   - **Hauppauge HVR-900H / TM6010:** select **`libusbK`** → **Replace Driver** (avoids Code 10).
3. **Connect & Explore:** Click **Connect**, scan your region for **DVB-T TV**, open **Radio**, or jump to **Analog**!
4. **Optional Self-Test:** Run `WinDvb.exe --self-test` to verify MPEG-TS CRC-32, AF9035 framing, TM6010 audio/BT.601 demuxer, DAB+ FIC, ISDB-T 1-Seg TMCC, and live USB driver status.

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
