# WinDvb — Native Windows DVB-T / DVB-T2 / DVB-C TV Player & WinUSB Driver Suite

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=flat-square&color=38bdf8)](https://github.com/virutas7/WinDvb/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0ea5e9?style=flat-square)](https://virutas7.github.io/WinDvb/)
[![Runtime](https://img.shields.io/badge/.NET-8.0%20Native-10b981?style=flat-square)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-GPL--3.0-slate?style=flat-square)](LICENSE)

**WinDvb** is a fast, lightweight, **native Windows desktop application** written in **C# (.NET 8 + WPF + WebView2)** that brings the complete USB DVB-T / DVB-T2 / DVB-C driver architecture of [AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver) to Windows directly over **WinUSB** — with **first-class native support for the RTL-SDR Blog V4**.

🌐 **Website & Downloads:** [https://virutas7.github.io/WinDvb/](https://virutas7.github.io/WinDvb/)

---

## Highlights

- **100% Native Windows App + GUI Installer** — Zero Java, zero bloated frameworks. Installs cleanly to `%LOCALAPPDATA%\WinDvb` via `WinDvb-Setup-2.0.0.exe` (no admin UAC required) with Start Menu, Desktop shortcut, and standard Windows Add/Remove Programs uninstaller.
- **Built-in Live MPEG-TS Player** — Watch live TV directly inside WinDvb (with volume, mute, PiP, fullscreen), or stream any multiplex to **VLC / MPV / Kodi** via the built-in local HTTP server (`/stream.ts` and `/playlist.m3u`).
- **Native RTL-SDR Blog V4 DVB-T Support** — Hardware-verified on live UHF broadcasts:
  - Safe 24C02 EEPROM detection (`CMD_I2C_DA_RD`),
  - Strict **Bias-T hardware safety interlock** (`GPIO0 = 0V OFF`),
  - `GPIO5 = HIGH` VHF/UHF triplexer switching & 28.8 MHz TCXO tuning,
  - Live-tunable **R828D VGA code gain (`reg 0x0C`)** and **Broadcast Notch Filter (`reg 0x17`)**,
  - Maximum VCO current (`reg 0x12 = 0x06`) for optimal 64-QAM SNR.
- **Real-Time RF Studio & Antenna Advisor** — Live PLL/Signal/Carrier/Viterbi/Sync LEDs, SNR (dB) with 60-second oscilloscope graph, BER, DAGC/IFAGC, TPS modulation readout, and an automatic **$\lambda/4$ dipole calculator** + contextual antenna positioning advice.
- **UHF Scanner, Saved Channels & Favorites** — Full PAT/SDT service parser with persistent channel storage (`%APPDATA%\WinDvb\channels.json`), instant search, TV/Radio/Favorites filters, and `.m3u` export.
- **One-Click `.ts` Recorder** — Lossless raw MPEG-TS recording directly to `%USERPROFILE%\Videos\WinDvb`.

---

## Supported USB Hardware (60+ VID:PIDs)

| Family | Chipsets / Tuners | Standards | Status |
| :--- | :--- | :--- | :--- |
| **RTL-SDR Blog V4** | RTL2832U + R828D (28.8 MHz TCXO + Triplexer) | DVB-T | Hardware-verified |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D, FC0012, FC0013, E4000 | DVB-T | Native WinUSB |
| **Astrometa** | RTL2832P + MN88473 / CXD2837ER | DVB-T / T2 / C | Firmware bundled |
| **MyGica / Geniatech** | T230, T230C, T230C2, PT362 (Si2168 + Si2157) | DVB-T / T2 / C | Firmware bundled |
| **AF9035 / IT9135 / IT9303** | Afatech / ITE USB DVB-T sticks | DVB-T | Firmware bundled |

---

## Quick Start (3 Steps)

1. **Install WinUSB driver (one-time per dongle):**
   Download and run [Zadig](https://zadig.akeo.ie/) → `Options` → `List All Devices` → select your dongle (`Bulk-In, Interface (Interface 0)` for RTL2832U / Blog V4) → select **WinUSB** → click **Replace Driver**.
2. **Install WinDvb:**
   Download **`WinDvb-Setup-2.0.0.exe`** from the [Latest Release](https://github.com/virutas7/WinDvb/releases/latest) and run it (or extract the portable `WinDvb-2.0.0-win-x64.zip`).
3. **Watch TV:**
   Open **WinDvb**, click **Abrir**, pick a frequency (or run the **Escáner** tab), and watch live TV directly in the built-in player or via VLC.

> **Requirements:** Windows 10/11 (64-bit), [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) (included on most systems), and Microsoft Edge WebView2 Runtime (built into Windows 11).

---

## Building from Source

```powershell
git clone https://github.com/virutas7/WinDvb.git
cd WinDvb

# Build Core + Desktop App
dotnet publish src\WinDvb.App\WinDvb.App.csproj -c Release -r win-x64 --self-contained false -o dist\app-win-x64

# Package ZIP + Build Native GUI Installer
Compress-Archive -Path dist\app-win-x64\* -DestinationPath src\WinDvb.Installer\payload.zip -Force
dotnet publish src\WinDvb.Installer\WinDvb.Installer.csproj -c Release -r win-x64 --self-contained false -o dist\installer-out
```

---

## Architecture

```
WinDvb/
├── src/
│   ├── WinDvb.Core/         # Pure C# WinUSB P/Invoke, RTL2832/R828D/BlogV4, AF9035, CxUsb, MPEG-TS, HTTP engine
│   ├── WinDvb.App/          # Native WPF + WebView2 desktop shell & dark RF/TV studio UI
│   └── WinDvb.Installer/    # Native single-file WPF Windows Setup & Uninstaller wizard
├── docs/                    # GitHub Pages website (https://virutas7.github.io/WinDvb/)
└── WinDvb.sln
```

## Credits & License

- USB DVB-T/T2/C driver architecture and firmwares inspired by and ported from Martin Marinov's [AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver) (GPL-3.0).
- RTL-SDR Blog V4 hardware bring-up researched and verified on live UHF transmissions by `virutas7`.
- Licensed under **GNU General Public License v3.0** — see [LICENSE](LICENSE).
