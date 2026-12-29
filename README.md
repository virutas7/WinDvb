<div align="center">

<img src="docs/banner.svg" alt="WinDvb — Native Windows DVB-T/T2/C, Analog TV, FM Stereo RDS, DAB/DAB+ & ISDB-T Studio" width="100%" />

<br/><br/>

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=for-the-badge&color=22d3ee&labelColor=0f172a)](https://github.com/virutas7/WinDvb/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/virutas7/WinDvb/total?style=for-the-badge&color=10b981&labelColor=0f172a)](https://github.com/virutas7/WinDvb/releases)
[![Platform](https://img.shields.io/badge/Windows%2010%2F11-x64-0ea5e9?style=for-the-badge&labelColor=0f172a)](https://virutas7.github.io/WinDvb/)
[![License](https://img.shields.io/badge/License-GPL--3.0-f59e0b?style=for-the-badge&labelColor=0f172a)](LICENSE)

[**Download Setup v4.4.0 (x64)**](https://github.com/virutas7/WinDvb/releases/download/v4.4.0/WinDvb-Setup-4.4.0.exe) &nbsp;·&nbsp; [**Portable ZIP (x64)**](https://github.com/virutas7/WinDvb/releases/download/v4.4.0/WinDvb-4.4.0-win-x64.zip) &nbsp;·&nbsp; [**Official Website**](https://virutas7.github.io/WinDvb/) &nbsp;·&nbsp; [**Changelog**](CHANGELOG.md) &nbsp;·&nbsp; [**AGENTS.md**](AGENTS.md) &nbsp;·&nbsp; [**Android PR #84**](https://github.com/signalwareltd/AndroidDvbDriver/pull/84)

</div>

---

> [!NOTE]
> **Thank you to the community!** Huge thanks to everyone downloading WinDvb, trying it across real USB TV/SDR dongles, and helping catch edge cases automatically through anonymous diagnostics. Every release keeps getting sharper because of real-world testing.
>
> **Built for fun & open to experimentation:** WinDvb is a hobby open-source project created purely for entertainment, curiosity, and RF tinkering — empirically tested on real USB hardware (**RTL-SDR Blog V4** and **Hauppauge WinTV-HVR-900H / TM6010**). Feel free to **download it, fork it, break it, inspect the registers, or point your coding agent at [`AGENTS.md`](AGENTS.md)** to hack on new features or test other dongles!

---

## Interface Showcase

<p align="center">
  <img src="docs/screenshots/live-tv.png" alt="WinDvb Live Digital TV and Channel Guide" width="100%" />
  <br/>
  <sub><b>Live Digital TV &amp; Channel Guide</b> — Native DVB-T/T2/C hardware demodulators, zero-HTTP RAM MPEG-TS pipe to LibVLC, DXVA2/D3D11VA GPU decoding</sub>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/radio-fm.png" alt="WinDvb Radio Studio FM Stereo RDS" width="100%" />
      <br/>
      <sub><b>Radio Studio — WBFM Stereo + IEC 62106 RDS</b><br/>960 kHz IQ · 19 kHz Pilot PLL · 1-bit FEC RDS · HVR-900H HW FM</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/screenshots/radio-dab.png" alt="WinDvb Radio Studio DAB and DAB+" width="100%" />
      <br/>
      <sub><b>Radio Studio — Band III DAB / DAB+</b><br/>5A–13F · Mode I OFDM 2048-FFT · Viterbi FIC (<code>welle.io</code>)</sub>
    </td>
  </tr>
</table>

---

## Architecture at a Glance

```mermaid
flowchart LR
    RTL["RTL2832U / Blog V4\nCXUSB (MyGica) · AF9035"] -->|"Built-in 1-Click WinUSB\n(Bias-T 0V OFF)"| D1["Native C# WinUSB Drivers"]
    D1 -->|"Hardware DVB-T/T2/C\n188-byte MPEG-TS"| TV["Live TV Studio\n(Zero-HTTP RAM -> LibVLC)"]
    D1 -->|"SDR IQ Baseband"| RAD["FM Stereo RDS · DAB+ Mode I\nISDB-T 1-Seg · RTL Analog Beta"]

    TM["Hauppauge HVR-900H\nTM6010 (21 boards)"] -->|"Built-in 1-Click libusbK\n(148 KB embedded)"| D2["LibUsbKDevice\n(Isoch + Bulk)"]
    D2 --> AN["Analog Color TV · DVB-T\nHardware FM (XC3028L SIF1)"]

    UVC["EasyCAP · EM28xx\nCX231xx · USB-Live2"] -->|"Windows Built-in\nDirectShow / UVC"| DS["Analog TV Studio\n(LibVLC dshow://)"]
```

---

## Key Features (`v4.4.0`)

| Module | Highlights |
| :--- | :--- |
| **1-Click Built-in USB Driver Installer** | **Zero Zadig, zero manual tutorials, zero extra 5 MB downloads.** Pure C# installer embedded in Setup Step 3 and the in-app **USB Driver** button. Bundles only the signed `libusbK v3.1.0.0` x64 payload (`148 KB`) and uses Windows inbox `winusb.inf`, builds & self-signs a SHA-256 `.cat` catalog (`wintrust.dll` + `mssign32.dll`), binds silently via `newdev.dll`, and verifies `CM_PROB_NONE` with a live progress bar. |
| **Live Digital TV (DVB-T / T2 / C)** | Native drivers for **RTL2832U / Blog V4** (including native **`<28.8 MHz` HF upconverter** routing), **MyGica T230/T230C/T230C2/PT362 (`Si2168 + Si2157/Si2141`)**, **AF9035 / IT9135**, and **Hauppauge HVR-900H (`TM6010 + ZL10353`)**. Zero-HTTP RAM MPEG-TS pipe into **LibVLC 3.0.24**, MPEG-2 CRC-32 validation, dynamic >64 KB buffers, DXVA2/D3D11VA hardware decoding ON by default, and **single-program (SPTS) lossless `.TS` DVR recording**. |
| **Analog TV & Universal Capture Studio** | **Live-verified on real Hauppauge HVR-900H** (`TM6010 0xF4`, `XC3028L v3.6`, `ZL10353 0x14`, `720×498` @ `26.6–26.7 FPS`, live SIF1 audio!). Covers **21 `tm6000-cards.c` boards**, plus **Universal DirectShow / UVC Capture (`dshow://`)** for EasyCAP, MacroSilicon MS2100E/MS2109, USBTV007, STK1160, USB-Live2, EM28xx, CX231xx, Elgato & VHS-to-USB grabbers (**zero driver swap**), and **RTL2832U HSync-locked envelope beta**. |
| **FM Radio (RDS + HVR-900H HW FM)** | Exact `960 kHz` IQ baseband (`28.8 MHz / 30` → 0 Hz drift), decoupled 2-thread zero-stutter USB/DSP pipeline, real **256-pt radix-2 FFT live spectrum + Click-to-Tune**, **`2.048 MS/s` FFT-hopped band scanner**, 19 kHz stereo pilot PLL, 50/75 µs de-emphasis, linear-phase 57 kHz Manchester **IEC 62106 RDS** with 1-bit CRC-10 FEC, Smart RF AGC, **AND** native **Hauppauge HVR-900H Hardware FM (`XC3028L + SIF1`)**. |
| **DAB / DAB+ (Band III)** | Modeled on `AlbrechtL/welle.io`: complete 38-channel Band III table (`5A–13F`, `174.928–239.200 MHz`), `2.048 MS/s` Mode I OFDM (`2048`-FFT, NULL-symbol sync & SNR, cyclic-prefix frequency offset), 64-state Rate-1/4 Viterbi FIC decoder, CRC-16-CCITT, FIG `0/1`/`0/2`/`1/0`/`1/1` ensemble/service parser, and 1-click self-test. |
| **ISDB-T 1-Seg (LATAM / Japan)** | Experimental **Mode 3 ISDB-T 1-Seg** (`428.57 kHz` central segment) for Argentina TDA, Brazil SBTVD, Chile, Peru, Uruguay & Japan: complete UHF **Ch 14–69** plan (`+1/7 MHz` offset), `2.031746 MS/s` `2048`-FFT, CP Guard Interval auto-detect (`1/32..1/4`), DBPSK **TMCC** decoder, UHF scanner, and 1-click self-test. |
| **Signal & RF Lab** | Live 60 s SNR oscilloscope, PLL/Signal/Carrier/Viterbi/Sync LEDs, λ/4 dipole calculator, UHF Spectrum Sweep (Ch 21–60), live MPEG-TS PID Inspector, 10-band LibVLC Audio Equalizer, and live picture/lip-sync controls. |
| **Hardware Safety & Slim Bundle** | **Bias-T (`GPIO0`) is hard-locked to `0V OFF`** so passive antennas and dongles stay safe. Pruned unused LibVLC plugins in v4.1.0: Portable ZIP **`114.9 → 80.0 MB` (-30.4%)** and Setup EXE **`183.6 → 143.7 MB` (-21.7%)** while keeping H.264/HEVC/MPEG-2/AAC/AC-3/DXVA2/D3D11VA/DirectShow/EQ intact. |

---

## Supported USB Hardware

| Device Family | Chipsets / Tuners | USB Driver | Standards | Status |
| :--- | :--- | :--- | :--- | :--- |
| **RTL-SDR Blog V4** | RTL2832U + R828D (`28.8 MHz` TCXO, Bias-T 0V OFF) | **WinUSB** (auto-installed) | DVB-T · ISDB-T 1-Seg · FM RDS · DAB+ · Analog Envelope Beta | **Hardware-verified** |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D | **WinUSB** (auto-installed) | DVB-T · ISDB-T 1-Seg · FM RDS · DAB+ · Analog Envelope Beta | **Supported** |
| **Hauppauge HVR-900H & 20+ TM6000/6010 Boards** | Trident **TM5600/TM6000/TM6010** + XC3028L + ZL10353 (TerraTec, Beholder, Twinhan, ADSTECH, Freecom, MyGica U6813) | **`libusbK`** (auto-installed) | **Analog Color TV · DVB-T · Hardware FM** | **Hardware-verified (HVR-900H live)** |
| **Universal Analog Capture (EasyCAP / EM28xx / CX231xx)** | MacroSilicon MS2100E/MS2109, Fushicai USBTV007, Syntek STK1160, Pinnacle Dazzle, Hauppauge USB-Live2/HVR-950, Elgato | **Built-in DirectShow / UVC** | Composite / S-Video / HDMI-to-USB AV capture | **Supported (zero driver swap)** |
| **MyGica / Geniatech CXUSB** | T230, T230C, T230C2, PT362 (`Si2168 + Si2157/Si2141`) | **WinUSB** (auto-installed) | DVB-T · DVB-T2 · DVB-C | **Full port (firmwares bundled)** |
| **AF9035 / IT9135** | Afatech / ITE Omega integrated tuner (A835, etc.) | **WinUSB** (auto-installed) | DVB-T | **Beta port (firmwares bundled)** |

> [!IMPORTANT]
> **Why TM6010 uses `libusbK` instead of `WinUSB`:** Empirically proven on Windows 11 — TM6010 exposes a non-zero Isochronous endpoint in AltSetting 0, which Windows' `winusb.sys` rejects in kernel space (`0xC000000D` / Code 10). `libusbK.sys` handles it cleanly, and WinDvb's built-in **1-Click USB Driver Installer** selects the right driver automatically. Also note that the RTL2832U's hardware demodulator supports **DVB-T only** — FM Radio, DAB/DAB+, ISDB-T 1-Seg, and Analog Envelope Beta run in native SDR IQ mode over the same WinUSB driver.

---

## Quick Start

1. **Install WinDvb:** Download and run [**`WinDvb-Setup-4.4.0.exe`**](https://github.com/virutas7/WinDvb/releases/download/v4.4.0/WinDvb-Setup-4.4.0.exe) (or extract the portable [**`WinDvb-4.4.0-win-x64.zip`**](https://github.com/virutas7/WinDvb/releases/download/v4.4.0/WinDvb-4.4.0-win-x64.zip)).
2. **1-Click Auto Driver Setup (No Zadig):** In Setup Step 3 (or inside the app via **USB Driver**), click **Auto-Install Driver**. WinDvb automatically installs **WinUSB** (RTL2832/MyGica/AF9035) or embedded **`libusbK v3.1.0.0`** (Hauppauge HVR-900H / TM6010) with a live progress bar.
3. **DirectShow / UVC capture sticks:** Plug in EasyCAP, USB-Live2, EM28xx, or CX231xx devices and open **Analog → DirectShow / UVC** — no driver swap required.
4. **Connect & Explore:** Click **Connect**, scan your region for **DVB-T TV**, open **Radio** for FM RDS / DAB+ / ISDB-T 1-Seg, or use **Analog** for color PAL/SECAM/NTSC capture.

---

## Build & Test from Source

```powershell
# Build Release solution (.NET 8 SDK, Windows x64)
dotnet build WinDvb.sln -c Release

# Run 12/12 deterministic self-tests (MPEG-TS, AF9035, TM6010, DAB+, ISDB-T end-to-end IQ->TMCC, DriverInstaller, DirectShow, UpdateService ZipSlip, Telemetry, ScanPlan, 15-lang 100% parity, Analog 11-standard + full-frame 4Q)
.\src\WinDvb.App\bin\Release\net8.0-windows\WinDvb.exe --self-test

# Optional live hardware test when a Hauppauge WinTV-HVR-900H (libusbK) is plugged in
.\src\WinDvb.App\bin\Release\net8.0-windows\WinDvb.exe --test-hvr900h
```

*Note for source-only builds:* `VideoLAN.LibVLC.Windows 3.0.24` omits `libdshow_plugin.dll`. Both official v4.4.0 release packages already bundle the matching official VLC `3.0.24` x64 `libdshow_plugin.dll`; if building locally and using DirectShow capture, copy it from a matching VLC `3.0.24` installation into `libvlc\win-x64\plugins\access\`.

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
- `S` — Take local PNG Snapshot
- `PgUp` / `PgDn` — Zap Previous / Next Channel
- `Ctrl+1..8` — Switch tabs (Live, Radio, Analog, Scan, DVR, Signal, Lab, Settings)

</details>

---

## Privacy & Anonymous Diagnostics

WinDvb queues anonymous technical diagnostics (install/startup timings, RF SNR/lock metrics, FM/DAB/ISDB-T/Analog numeric stats, and scrubbed crash traces) to help spot driver and reception issues across regions. It **never** collects IP addresses, usernames, hostnames, screenshots, video frames, or audio clips, and can be disabled anytime in **Settings → Advanced Diagnostics**.

---

## Open-Source Credits & Attributions

WinDvb builds directly on the incredible work of the open-source RF & media community:

- **[signalwareltd/AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver)** — User-space Java ports of RTL2832U, Conexant CXUSB (`Si2168`/`Si2157`), and Afatech `AF9035`/`IT9135` drivers.
- **[osmocom/rtl-sdr](https://github.com/osmocom/rtl-sdr) & [rtlsdrblog/rtl-sdr-blog](https://github.com/rtlsdrblog/rtl-sdr-blog)** — RTL-SDR Blog V4 `28.8 MHz` R828D triplexer, notch filter, and SDR IQ register sequences.
- **[AlbrechtL/welle.io](https://github.com/AlbrechtL/welle.io)** — Band III DAB / DAB+ Mode I OFDM & FIC Viterbi decoding architecture.
- **LinuxTV `v4l-dvb`** — Reference kernel drivers (`tm6000`, `em28xx`, `cx231xx`, `tuner-xc2028`, `zl10353`, `si2168`, `si2157`, `af9035`, `af9033`, `it913x`).
- **[VideoLAN LibVLCSharp](https://github.com/videolan/libvlcsharp)** & **[libusbK](https://github.com/mcuee/libusbK) / [libwdi](https://github.com/pbatard/libwdi)** — Native playback, user-mode USB driver, and INF/CAT signing architecture.
- **[AlexandreRouma/SDRPlusPlus](https://github.com/AlexandreRouma/SDRPlusPlus)** — Dark RF studio visual layout inspiration.

---

## Contributing & License

Want to add DAB+ MSC audio playback, test another USB tuner, or experiment with new DSP ideas? Read [**`AGENTS.md`**](AGENTS.md) and open a PR or issue!

Licensed under the **GNU General Public License v3.0 (GPL-3.0)** · Built for fun by [**virutas7**](https://github.com/virutas7).
