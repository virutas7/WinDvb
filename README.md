# WinDvb

**Native Windows WinUSB port of [AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver) + Complete DVB-T / DVB-T2 / DVB-C TV Player.**

🌐 **Project Website & Setup Guide:** https://virutas7.github.io/WinDvb/

WinDvb brings the entire user-space LinuxTV / AndroidDvbDriver tuner & demodulator stack directly to Windows over **WinUSB** (via JNA — zero custom kernel drivers, zero BDA headaches), including **native DVB-T support for the RTL-SDR Blog V4** (R828D @ 28.8 MHz, Bias-T safely kept OFF at 0 V, VGA code mode, triplexer & broadcast notch filter control).

---

## Features

- **100% Driver Parity with `AndroidDvbDriver` (60+ USB DVB dongles):**
  - **Realtek RTL2832U / RTL2832P:** R820T, R820T2, **R828D (including RTL-SDR Blog V4!)**, E4000, FC0012, FC0013 + slave demodulators **MN88472, MN88473, CXD2837ER/CXD2841ER** (DVB-T, DVB-T2, DVB-C)
  - **Afatech / ITE AF9035 / IT9135 / IT9303:** Af9033Frontend + It913x + bundled firmwares
  - **Conexant CXUSB (MyGica T230 / T230C):** Si2157 + Si2168 + bundled firmwares (DVB-T, DVB-T2, DVB-C)
- **Built-in Modern Dark-Mode TV Player & Signal Analyzer (`http://127.0.0.1:8765`):**
  - Embedded live HTML5 MPEG-TS player (`mpegts.js`) + 1-click **Open in VLC (`.m3u`)**
  - Real-time 1 Hz signal telemetry: **Signal / Carrier / Viterbi / Sync / Lock**, **SNR (dB) + live graph**, **RF Strength %**, **BER**, **TS Bitrate (Mbps)**
  - Automatic UHF band scanner with live **PAT / SDT** channel name discovery
  - One-click raw `.ts` recording to `recordings/`
- **Hardware Safety First:** On RTL-SDR Blog V4, `GPIO0` (4.5 V Bias-T) is explicitly kept OFF (0 V) and `GPIO5` is driven HIGH to isolate the HF upconverter.

---

## Quick Start (Windows)

### 1. Bind your USB dongle to WinUSB
1. Plug in your DVB-T/T2/C dongle (e.g., RTL-SDR Blog V4, RTL2832U, Astrometa, MyGica T230/T230C).
2. Download and run [Zadig](https://zadig.akeo.ie/).
3. Click **Options → List All Devices**, select your dongle (for RTL2832U composite devices select `Bulk-In, Interface (Interface 0)`), choose **WinUSB**, and click **Replace Driver**.

### 2. Build & Install WinDvb
Requires **Java 17+** (e.g., [Eclipse Temurin 17](https://adoptium.net/)).

```powershell
git clone https://github.com/virutas7/WinDvb.git
cd WinDvb
.\gradlew.bat fatJar
.\WinDvb.bat
```

To install to `%LOCALAPPDATA%\WinDvb` with a Desktop shortcut:
```powershell
.\install.ps1
```

### 3. CLI Options
```powershell
java -jar build\libs\WinDvb-1.0.0-all.jar --list                    # List connected WinUSB DVB devices
java -jar build\libs\WinDvb-1.0.0-all.jar --tune 586 --bw 8         # Tune 586 MHz DVB-T & print telemetry
java -jar build\libs\WinDvb-1.0.0-all.jar --port 8765 --no-browser  # Run HTTP UI & /stream.ts headless
```

---

## Architecture

```
+-------------------------------------------------------------------+
|  Modern Web Player UI (HTML5 mpegts.js + SNR Graph + UHF Scanner) |
|  HTTP MPEG-TS Server (/stream.ts, /playlist.m3u, REST /api/*)     |
+-------------------------------------------------------------------+
|  WinDvbController + MpegTsServiceScanner (PAT/SDT Parser + Rec)   |
+-------------------------------------------------------------------+
|  AndroidDvbDriver Java Core (RTL2832U/P, R820T/R828D/V4,          |
|  MN88472/3, CXD2841ER, AF9035/IT9135, MyGica T230/C, Si2157/68)   |
+-------------------------------------------------------------------+
|  Windows Android-API Shim + WinUSB JNA Backend (winusb.dll)       |
+-------------------------------------------------------------------+
```

---

## Credits & License

- Built on the open-source user-space DVB drivers from **[AndroidDvbDriver](https://github.com/signalwareltd/AndroidDvbDriver)** by Martin Marinov / Signalware Ltd, ported from the **LinuxTV** kernel modules.
- RTL-SDR Blog V4 hardware support developed & verified on real silicon (`virutas7`, upstream [PR #84](https://github.com/signalwareltd/AndroidDvbDriver/pull/84)).
- Licensed under **GNU General Public License v2.0 (GPL-2.0)** — see [LICENSE](LICENSE).
