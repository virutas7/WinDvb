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
> **Thank you to the community!** Huge thanks to everyone testing WinDvb across **25+ countries** on real USB TV tuners and SDR dongles. Real-world field diagnostics have already validated **4K UHD DVB-T playback**, **AF9035 1080p hardware**, **52-service DAB+ scans**, and **live RTL-SDR PAL analog lock (HSync+VSync @ 50 FPS + `+5.5 MHz` TV audio)**.
>
> **Built for fun & open to experimentation:** WinDvb is a hobby open-source project (~29.3k lines of native C# & XAML) created purely for entertainment, curiosity, and RF tinkering — **vibecoded** with AI coding agents and empirically tested against real hardware. **Fork it, break it, inspect the registers, or point your coding agent at [`AGENTS.md`](AGENTS.md)** to add new dongles, demodulators, or features!

---

## Interface Showcase

<p align="center">
  <img src="docs/screenshots/live-tv.png" alt="WinDvb Live Digital TV and Channel Guide" width="100%" />
  <br/>
  <sub><b>Live Digital TV &amp; Channel Guide</b> — Native DVB-T/T2/C hardware demodulators, zero-HTTP RAM MPEG-TS pipe to LibVLC, DXVA2/D3D11VA GPU decoding (verified up to 4K UHD)</sub>
</p>

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/screenshots/radio-fm.png" alt="WinDvb Radio Studio FM Stereo RDS" width="100%" />
      <br/>
      <sub><b>Radio Studio — WBFM Stereo + IEC 62106 RDS</b><br/>960 kHz IQ · 256-pt FFT Click-to-Tune · 19 kHz Pilot PLL · HVR-900H HW FM</sub>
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
    RTL["RTL2832U / Blog V4 (+HF)\nCXUSB (MyGica) · AF9035"] -->|"Built-in 1-Click WinUSB\n(Bias-T 0V active-LOW)"| D1["Native C# WinUSB Drivers"]
    D1 -->|"Hardware DVB-T/T2/C\n188-byte MPEG-TS"| TV["Live TV & SPTS DVR\n(Zero-HTTP RAM -> LibVLC)"]
    D1 -->|"SDR IQ Baseband\n(960 kHz / 2.048 / 2.4 MS/s)"| RAD["FM 256-pt FFT & RDS · DAB+\nISDB-T 1-Seg · Analog TV Beta"]

    TM["Hauppauge HVR-900H\nTM6010 (21 boards)"] -->|"Built-in 1-Click libusbK\n(148 KB embedded)"| D2["LibUsbKDevice\n(Isoch + Bulk)"]
    D2 --> AN["Analog Color TV · DVB-T\nHardware FM (XC3028L SIF1)"]

    UVC["EasyCAP · EM28xx\nCX231xx · USB-Live2"] -->|"Windows Built-in\nDirectShow / UVC"| DS["Analog TV Studio\n(LibVLC dshow://)"]

    TV --> UI["Dark RF Studio WPF UI\nCtrl+K Bar · 15 Languages"]
    RAD --> UI
    AN --> UI
    DS --> UI
```

---

## Key Features (`v4.4.0`)

| Module | Highlights |
| :--- | :--- |
| **Live Digital TV (DVB-T / T2 / C) & SPTS DVR** | Native drivers for **RTL2832U / Blog V4** (including native **`<28.8 MHz` HF upconverter** routing), **AF9035 / IT9135** (live-verified on 1080p), **MyGica T230/T230C/T230C2/PT362 (`Si2168 + Si2157/Si2141`)**, and **Hauppauge HVR-900H (`TM6010 + ZL10353`)**. Zero-HTTP RAM MPEG-TS pipe into **LibVLC 3.0.24**, MPEG-2 CRC-32 validation, 376-byte carry sync recovery, DXVA2/D3D11VA hardware decoding (verified up to **`3840×2160` 4K UHD**), and **single-program (SPTS) lossless `.TS` DVR recording** for both TV and DVB radio (AC-3/E-AC-3 preserved). |
| **FM Radio Studio (256-pt FFT + Click-to-Tune + RDS)** | Exact `960 kHz` IQ baseband (`28.8 MHz / 30` → 0 Hz drift), decoupled 2-thread zero-stutter USB/DSP pipeline, real **256-point radix-2 FFT baseband spectrum** (GPU `ScaleTransform` bar pool) with interactive **Click-to-Tune** (click / drag / scroll), fast **`2.048 MS/s` FFT-hopped band scanner** (100 kHz grid, zero blind spots), 19 kHz pilot PLL, 50/75 µs de-emphasis, linear-phase 57 kHz **IEC 62106 RDS** with strict 1-bit CRC-10 FEC, Smart RF AGC, **AND** native **Hauppauge HVR-900H Hardware FM (`XC3028L + SIF1`)**. |
| **DAB / DAB+ (Band III) & ISDB-T 1-Seg** | **DAB / DAB+ (`AlbrechtL/welle.io` Mode I):** All 38 Band III channels (`5A–13F`, `174.928–239.200 MHz`), `2.048 MS/s` 2048-FFT OFDM, NULL sync & SNR, CP frequency offset tracking, 64-state Rate-1/4 Viterbi FIC, CRC-16-CCITT, `OE` filtering, and **UTF-8 / UCS-2 / EBU Latin** label decoding (field-verified up to **52 services**). **ISDB-T 1-Seg (LATAM / Japan):** Experimental Mode 3 (`Ch 14–69`, `+1/7 MHz`, `2.031746 MS/s`, auto GI `1/32..1/4`, DBPSK **TMCC** decoder with 2-frame lock gating). |
| **Analog TV & Universal Capture Studio** | **Hauppauge HVR-900H** live-verified hardware color PAL/SECAM/NTSC (`TM6010 0xF4`, `XC3028L v3.6`, `720×498` @ `26.6 FPS` + live SIF1 audio, 21 `tm6000` boards). **Zero-driver-swap DirectShow / UVC (`dshow://`)** for EasyCAP, MS2100E/MS2109, USBTV007, STK1160, USB-Live2, EM28xx, CX231xx, and Elgato. **RTL2832U full-frame envelope beta** with **11 worldwide standards (678 presets)**, multi-tuner auto-scan, **1-click `Video (B/W)` ↔ `Audio Only` carrier switch** (`+4.5…+6.5 MHz` FM & SECAM-L AM), Line Scope, Temporal Denoise (NR), Invert, and H-Hold Trim — **live-verified with real PAL `HSync+VSync` 50 FPS lock + `+5.5 MHz` TV audio**. |
| **1-Click Built-in USB Driver Installer & Auto-Updater** | **Zero Zadig, zero manual tutorials.** Pure C# driver installer embedded in Setup Step 3 and the in-app **USB Driver** button: bundles signed `libusbK v3.1.0.0` x64 (`148 KB`) + Windows inbox `winusb.inf`, builds & ephemerally self-signs a SHA-256 `.cat` catalog, binds silently via `newdev.dll`, and verifies `CM_PROB_NONE`. In-app **transactional auto-updater** stages updates in `.update_stage`, keeps `.bak` rollback backups with strict PowerShell error handling, verifies ZIP Slip safety, and enforces a GitHub host allowlist. |
| **Modern RF Studio UI, `Ctrl+K` & 15 Languages** | Airspace-safe **`Ctrl+K` Command Bar**, non-blocking `ToastPill` notifications, ping-pong analog buffers, 60 s SNR oscilloscope, λ/4 dipole calculator, UHF spectrum sweep (Ch 21–60), live MPEG-TS PID Inspector, 10-band LibVLC EQ, live picture/lip-sync controls, **15 languages with 100% key parity** (including Arabic RTL), and **active-LOW `0V OFF` Bias-T hardware safety**. Slim pruned packages: **`80.87 MB` ZIP** / **`144.61 MB` Setup**. |

---

## Supported USB Hardware

| Device Family | Chipsets / Tuners | USB Driver | Standards | Status |
| :--- | :--- | :--- | :--- | :--- |
| **RTL-SDR Blog V4** | RTL2832U + R828D (`28.8 MHz` TCXO, `<28.8 MHz` HF upconverter, **Bias-T `GPIO0` active-LOW 0V OFF**) | **WinUSB** (auto-installed) | DVB-T · ISDB-T 1-Seg · FM 256-pt FFT/RDS · DAB+ · Analog Beta + Audio · HF `<28.8 MHz` | **Hardware-verified (4K UHD + Bias-T 0V + Analog 50 FPS)** |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D *(explicit unsupported IDs for E4000 / FC0012 / FC0013 / FC2580)* | **WinUSB** (auto-installed) | DVB-T · ISDB-T 1-Seg · FM FFT/RDS · DAB+ · Analog Beta + Audio | **Supported** |
| **AF9035 / IT9135** | Afatech / ITE Omega integrated tuner (A835, etc.) | **WinUSB** (auto-installed) | DVB-T | **Hardware-verified (1080p live in IT)** |
| **Hauppauge HVR-900H & 20+ TM6000/6010 Boards** | Trident **TM5600/TM6000/TM6010** + XC3028L + ZL10353 (TerraTec, Beholder, Twinhan, ADSTECH, Freecom, MyGica U6813) | **`libusbK`** (auto-installed) | **Analog Color TV · DVB-T · Hardware FM** | **Hardware-verified (HVR-900H live)** |
| **Universal Analog Capture** | EasyCAP, MacroSilicon MS2100E/MS2109, Fushicai USBTV007, STK1160, USB-Live2, EM28xx, CX231xx, Elgato | **Built-in DirectShow / UVC** | Composite / S-Video / AV-to-USB | **Supported (zero driver swap)** |
| **MyGica / Geniatech CXUSB** | T230, T230C, T230C2, PT362 (`Si2168 + Si2157/Si2141`) | **WinUSB** (auto-installed) | DVB-T · DVB-T2 · DVB-C | **Full port (firmwares bundled)** |

> [!IMPORTANT]
> **Hardware reality check:**
> - **RTL2832U**'s hardware demodulator supports **DVB-T only** (not DVB-T2). In countries that switched strictly to DVB-T2 (e.g., Germany, Netherlands, parts of Italy/Romania), DVB-T scans will return `0` channels on RTL2832U dongles — use a DVB-T2 tuner (`MyGica T230/T230C`) or explore FM RDS, DAB+, and Analog modes.
> - **TM6010** requires **`libusbK`** instead of `WinUSB` because its AltSetting 0 exposes a non-zero Isochronous endpoint that Windows' `winusb.sys` rejects in kernel space (`0xC000000D` / Code 10). WinDvb's built-in **1-Click USB Driver Installer** selects the right driver automatically.

---

## Quick Start

1. **Install WinDvb:** Download and run [**`WinDvb-Setup-4.4.0.exe`**](https://github.com/virutas7/WinDvb/releases/download/v4.4.0/WinDvb-Setup-4.4.0.exe) (144.61 MB) or extract the portable [**`WinDvb-4.4.0-win-x64.zip`**](https://github.com/virutas7/WinDvb/releases/download/v4.4.0/WinDvb-4.4.0-win-x64.zip) (80.87 MB).
2. **1-Click Auto Driver Setup (No Zadig):** In Setup Step 3 (or inside the app via **USB Driver**), click **Auto-Install Driver**. WinDvb automatically installs **WinUSB** (RTL2832 / AF9035 / MyGica) or embedded **`libusbK v3.1.0.0`** (Hauppauge HVR-900H / TM6010) with a live progress bar.
3. **DirectShow / UVC capture sticks:** Plug in EasyCAP, USB-Live2, EM28xx, or CX231xx devices and open **Analog → DirectShow / UVC** — zero driver swap required.
4. **Connect & Explore:** Click **Connect**, scan your region for **DVB-T TV**, press **`Ctrl+K`** to jump anywhere, open **Radio** for FFT FM RDS / DAB+ / ISDB-T 1-Seg, or use **Analog** for PAL/SECAM/NTSC capture and `Video ↔ Audio Only` carrier monitoring.

---

## Build & Test from Source

```powershell
# Build Release solution (.NET 8 SDK, Windows x64 — 0 warnings, 0 errors)
dotnet build WinDvb.sln -c Release --nologo

# Run 12/12 deterministic self-tests (MPEG-TS, AF9035, TM6010, DAB+ UTF-8, ISDB-T IQ->TMCC,
# DriverInstaller CAT/Sign, DirectShow, UpdateService ZipSlip, Telemetry, ScanPlan, 15-lang parity, Analog 11-std/4Q/TV-Audio)
.\src\WinDvb.App\bin\Release\net8.0-windows\WinDvb.exe --self-test

# Optional live hardware smoke tests
.\src\WinDvb.App\bin\Release\net8.0-windows\WinDvb.exe --test-rtl-analog   # RTL-SDR Blog V4 (checks Bias-T 0V)
.\src\WinDvb.App\bin\Release\net8.0-windows\WinDvb.exe --test-hvr900h      # Hauppauge HVR-900H (libusbK)
```

*Note for source-only builds:* `VideoLAN.LibVLC.Windows 3.0.24` omits `libdshow_plugin.dll`. Official `v4.4.0` release packages already bundle the matching official VLC `3.0.24` x64 `libdshow_plugin.dll`. See [`AGENTS.md`](AGENTS.md) for the exact LibVLC pruning and `libdshow_plugin.dll` preservation workflow.

<details>
<summary><b>Under the Hood: RTL-SDR Blog V4 Hardware Support &amp; Bias-T Safety</b></summary>

Standard Windows BDA and legacy DVB-T drivers fail on the RTL-SDR Blog V4 because its R828D tuner is wired differently from stock `16 MHz` R828D dongles:
- Probes `0x3A` first and re-reads the 24C02 EEPROM *after* power-up (avoiding cold-boot EP0 misidentification), running the R828D on its shared `28.8 MHz` TCXO (`XTAL_HIGH_CAP_0P`) without generic `xtalCheck()`.
- **Active-LOW Bias-T safety:** `GPIO0` is actively driven to **`0V` LOW output** (`GPO=0` *first*, `GPD=0`, `GPOE=1`), legacy `GPIO3`/`GPIO6` writes are skipped/cleared on Blog V4, and `EnsureBiasTeeOff()` is re-asserted across `Open()`, `Tune()`, SDR enter/exit, and `Dispose()`.
- **Triplexer & HF upconverter routing:** Drives `GPIO5 = HIGH` for VHF/UHF (`>= 28.8 MHz`), or switches `GPIO5 = LOW`, `reg 0x06 bit3 (0x08)` (`CABLE2_IN`), and `+28.8 MHz` LO offset for **HF (`< 28.8 MHz`)**. Selects `airCable1In` (`0x60` `< 250 MHz`, `0x00` `>= 250 MHz`) and disables the notch filter inside FM/DAB bands.

</details>

<details>
<summary><b>Keyboard Shortcuts</b></summary>

- `Ctrl+K` — Open airspace-safe **Command Bar** (quick-jump tabs, channels & actions)
- `Ctrl+1..8` — Switch tabs (`Live`, `Radio`, `Analog`, `Scan`, `DVR`, `Signal`, `Lab`, `Settings`)
- `Ctrl+F` — Focus channel search *(Live TV)*
- `Space` — Play / Stop live TV
- `G` — Toggle Channel Guide *(Live TV)*
- `Backspace` — Jump to previous channel *(Live TV)*
- `PgUp` / `PgDn` — Zap Previous / Next channel
- `M` — Mute / Unmute · `+` / `-` — Volume up / down *(Live TV & Analog)*
- `F` / `F11` / `Esc` — Toggle / Exit Fullscreen
- `R` — Start / Stop lossless SPTS `.TS` DVR recording
- `S` — Take local PNG snapshot

</details>

---

## Privacy & Anonymous Diagnostics

WinDvb queues anonymous technical diagnostics (install/startup timings, RF SNR/lock metrics, FM/DAB/ISDB-T/Analog numeric stats, and username-scrubbed crash traces) to spot driver and reception issues across regions. It **never** collects IP addresses, usernames, hostnames, screenshots, video frames, or audio clips, and can be disabled anytime in **Settings → Advanced Diagnostics**.

For full transparency, the exact stateless collector source code is public right here in [`tools/telemetry-worker/worker.js`](tools/telemetry-worker/worker.js) — zero secrets live in the client or repository (`GITHUB_TOKEN` is stored exclusively as a Cloudflare Secret).

---

## Open-Source Credits & Attributions

WinDvb builds directly on the incredible work of the open-source RF & media community:

- **[signalwareltd/AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver)** — User-space Java ports of RTL2832U, Conexant CXUSB (`Si2168`/`Si2157`), and Afatech `AF9035`/`IT9135` drivers.
- **[osmocom/rtl-sdr](https://github.com/osmocom/rtl-sdr) & [rtlsdrblog/rtl-sdr-blog](https://github.com/rtlsdrblog/rtl-sdr-blog)** — RTL-SDR Blog V4 `28.8 MHz` R828D triplexer, HF upconverter, active-LOW Bias-T, notch filter, and SDR IQ register sequences.
- **[AlbrechtL/welle.io](https://github.com/AlbrechtL/welle.io)** — Band III DAB / DAB+ Mode I OFDM & FIC Viterbi decoding architecture.
- **LinuxTV `v4l-dvb`** — Reference kernel drivers (`tm6000`, `em28xx`, `cx231xx`, `tuner-xc2028`, `zl10353`, `si2168`, `si2157`, `af9035`, `af9033`, `it913x`).
- **[VideoLAN LibVLCSharp](https://github.com/videolan/libvlcsharp)** & **[libusbK](https://github.com/mcuee/libusbK) / [libwdi](https://github.com/pbatard/libwdi)** — Native playback, user-mode USB driver, and INF/CAT signing architecture.
