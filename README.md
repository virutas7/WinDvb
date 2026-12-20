# WinDvb — Native Digital TV Player & WinUSB Driver Suite for Windows

[![Release](https://img.shields.io/github/v/release/virutas7/WinDvb?style=flat-square&color=38bdf8)](https://github.com/virutas7/WinDvb/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-0ea5e9?style=flat-square)](https://virutas7.github.io/WinDvb/)
[![Runtime](https://img.shields.io/badge/.NET-8.0%20Native-10b981?style=flat-square)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/license-GPL--3.0-slate?style=flat-square)](LICENSE)

**WinDvb** is a modern, lightweight, **native Windows desktop TV player** written in **C# (.NET 8 + WPF + WebView2)** that brings the complete USB DVB-T / DVB-T2 / DVB-C driver stack of [AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver) to Windows directly over **WinUSB**.

🌐 **Official Website & Downloads:** [https://virutas7.github.io/WinDvb/](https://virutas7.github.io/WinDvb/)

---

## Features

- **TV-First Desktop Experience (English & Spanish)** — Clean navigation rail with **Live TV**, **Channel Scan**, **DVR Recordings**, **Signal & Antenna**, and **Settings**.
- **Built-in Live MPEG-TS Player** — Watch broadcasts directly inside WinDvb with volume, mute, Picture-in-Picture, and fullscreen — or stream to **VLC / MPV / Kodi** via `/stream.ts` and exported `.m3u` playlists.
- **International Broadcast Scanner** — Built-in channel plans for:
  - 🇬🇧 UK Freeview (8 MHz) · 🇩🇪 Germany DVB-T2 · 🇫🇷 France TNT · 🇪🇸 Spain TDT · 🇮🇹 Italy DTT
  - 🇪🇺 Europe Full UHF (Ch 21–60, 8 MHz) · 🇦🇺 Australia (7 MHz VHF Ch 6–12 + UHF Ch 28–51)
  - 🇹🇼 Taiwan / 6 MHz · 📡 Europe Cable (DVB-C 114–858 MHz)
- **Built-in DVR Library** — One-click lossless `.ts` recording to `%USERPROFILE%\Videos\WinDvb` with integrated playback & management.
- **Real-Time Signal & Antenna Tools** — Consumer signal strength/quality meters, 60-second SNR graph, TPS modulation readout, BER counter, and automatic $\lambda/4$ antenna calculator.
- **60+ Supported USB Tuners** — Pure user-mode WinUSB drivers with bundled demodulator firmwares, including hardware-verified native support for the **RTL-SDR Blog V4** (with Bias-T `GPIO0` safety interlock at `0V OFF` and live VGA/notch controls).
- **Native Windows GUI Installer** — `WinDvb-Setup-2.2.0.exe` installs cleanly to `%LOCALAPPDATA%\WinDvb` (no admin required, custom app icon, Start Menu & Desktop shortcuts, and Windows Add/Remove Programs uninstaller).

---

## Supported USB Hardware

| Device Family | Chipsets / Tuners | Standards | Status |
| :--- | :--- | :--- | :--- |
| **RTL2832U / RTL2832P** | R820T, R820T2, R828D, FC0012, FC0013, E4000 | DVB-T | Native WinUSB |
| **RTL-SDR Blog V4** | RTL2832U + R828D (28.8 MHz TCXO + Triplexer) | DVB-T | Hardware-verified |
| **Astrometa** | RTL2832P + MN88473 / CXD2837ER | DVB-T / T2 / C | Firmware bundled |
| **MyGica / Geniatech** | T230, T230C, T230C2, PT362 (Si2168 + Si2157) | DVB-T / T2 / C | Firmware bundled |
| **AF9035 / IT9135 / IT9303** | Afatech / ITE USB DVB-T sticks | DVB-T | Firmware bundled |

---

## Quick Start

1. **Bind WinUSB (one-time per tuner):** Run [Zadig](https://zadig.akeo.ie/) → `Options` → `List All Devices` → select your tuner (`Interface 0`) → pick **WinUSB** → **Replace Driver**.
2. **Install WinDvb:** Download **`WinDvb-Setup-2.2.0.exe`** from the [Latest Release](https://github.com/virutas7/WinDvb/releases/latest) (or extract the portable `WinDvb-2.2.0-win-x64.zip`).
3. **Scan & Watch:** Open **WinDvb**, click **Connect**, select your region under **Scan**, and watch live TV.

---

## Building from Source

```powershell
git clone https://github.com/virutas7/WinDvb.git
cd WinDvb
dotnet publish src\WinDvb.App\WinDvb.App.csproj -c Release -r win-x64 --self-contained false -o dist\app-win-x64
Compress-Archive -Path dist\app-win-x64\* -DestinationPath src\WinDvb.Installer\payload.zip -Force
dotnet publish src\WinDvb.Installer\WinDvb.Installer.csproj -c Release -r win-x64 --self-contained false -o dist\installer-out
```

## License

Licensed under **GNU General Public License v3.0** ([LICENSE](LICENSE)). USB driver architecture and firmwares ported from Martin Marinov's [AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver).
