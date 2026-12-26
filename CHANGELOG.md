# Changelog

All notable changes to **WinDvb** are documented in this file.

---

## [3.4.0] — 2026-12-26 — ISDB-T 1-Seg (LATAM / Japan), First-Run Crash Fix & Community Update

### Community Note
A huge thank you to everyone who has downloaded, starred, cloned, and tried **WinDvb** over the past few days! Seeing people around the world experiment with this hobby RF project means a lot. Even better: our anonymous, open-source diagnostic telemetry already proved its worth by automatically catching a real first-run crash in the wild without anyone having to write a manual bug report. Keep the downloads, tests, and feedback coming — every session helps make WinDvb more reliable across different regions and hardware setups.

### Critical Bug Fixes
- **Fixed First-Run Onboarding Crash (`App.OnStartup` / `ShutdownMode`):**
  - **Root cause:** WPF defaults to `ShutdownMode.OnLastWindowClose`. On a brand-new installation, `OnboardingWindow` is the only open window; as soon as the user clicked *Finish*, WPF began shutting down the application before `MainWindow` could be created, throwing `System.InvalidOperationException` when setting `ShutdownMode = ShutdownMode.OnMainWindowClose`.
  - **Fix:** Explicitly set `ShutdownMode = ShutdownMode.OnExplicitShutdown` before showing `OnboardingWindow` and switch to `OnMainWindowClose` only after `MainWindow` is constructed and assigned.

### New Features
- **Experimental ISDB-T 1-Seg Mode 3 Engine (Argentina TDA, Brazil SBTVD, LATAM & Japan):**
  - Complete **UHF Channel 14–69** plan (`473.143 – 803.143 MHz`, `6 MHz` spacing with the exact official `+1/7 MHz` ISDB-T offset).
  - Native RTL2832U SDR IQ sampling at **`2,031,746 Hz`** (`1/4` of the official `512/63 MHz` ISDB-T clock → exact `2048`-point FFT for Mode 3 `T_U = 1008 µs`).
  - Automatic **Cyclic-Prefix Guard Interval detection** (`1/32`, `1/16`, `1/8`, `1/4`) with length-weighted correlation scoring, real CP-correlation SNR (dB), and fine carrier frequency offset estimation (Hz).
  - **DBPSK TMCC frame decoder** (`0x35EE` / `0xCA11` 16-bit sync word, 204-bit frame) extracting Layer A (1-Seg) modulation (`DQPSK`/`QPSK`/`16-QAM`/`64-QAM`), code rate (`1/2`..`7/8`), and EWS flag.
  - Persistent ISDB-T 1-Seg channel scanner (`Ch 14–69`), live 64-bin spectrum, and a **1-click deterministic Self-Test** (`Verify ISDB-T Engine`) right in **Radio → ISDB-T 1-Seg**.
  - *Hardware transparency note:* The RTL2832U's hardware demodulator supports DVB-T only and its USB IQ bandwidth (`≤ 3.2 MS/s`) cannot capture 6 MHz Full-Seg ISDB-T, so WinDvb targets the central `428.57 kHz` **1-Seg** segment in native SDR IQ mode.
- **ISDB-T Telemetry Diagnostics:** Added anonymous `isdbt_scan` and `isdbt_tune` events to `TelemetryService` and `tools/telemetry-worker/worker.js` to track regional reception and sync quality.

---

## [3.3.1] — 2026-12-23 — Audio, RDS, Dark UI & Installer Polish

### Improvements & Fixes
- **Full Custom Dark `ComboBox` Controls:** Replaced Windows' default white Aero ComboBox chrome with a custom dark Modern RF Studio `ControlTemplate` across the entire app (device selector, DAB channel picker, settings).
- **Modern RF Studio Icon & Installer:** Replaced the v3.2 Frutiger Aero icon and installer chrome with the obsidian + cyan/emerald RF Studio icon and matte dark installer.
- **Zero-Stutter 2-Thread FM Audio Pipeline:** Decoupled USB bulk IQ reading (`64 KB` chunks on a dedicated `Highest`-priority thread via bounded `Channel<byte[]>`) from DSP/WinMM audio (16-buffer ring) with calm `1.5 s` AGC hysteresis.
- **Improved RDS & DAB Sync:** Added 1-bit IEC 62106 CRC-10 forward error correction and any-block acquisition (`A/B/C/D`) to `RdsDecoder`, and raised `DabOfdmEngine` NULL-sync threshold to `6.5 dB` to eliminate false sync on empty noise.
- **Slimmer Compressed Installer:** Pruned unused LibVLC architectures/locales and debug `.pdb`s + enabled single-file compression (`269.7 MB` → `183.4 MB`).
- **Radio Telemetry:** Added anonymous `fm_scan`, `fm_rds`, `dab_scan`, and `dab_tune` diagnostic events.

---

## [3.3.0] — 2026-12-23 — Radio Studio (FM Stereo RDS + DAB/DAB+) & Modern RF Studio UI

- Added seamless RTL2832U hardware mode switching between DVB-T demodulation and SDR IQ baseband over the same Microsoft WinUSB driver (Bias-T strictly `0V OFF`).
- Implemented native **WBFM Stereo + IEC 62106 RDS** receiver (`960 kHz` exact IQ, 19 kHz pilot PLL, 50/75 µs de-emphasis, Manchester matched-filter RDS, FM auto-scanner, native WinMM stereo PCM, persistent `radio_stations.json`).
- Implemented **Band III DAB / DAB+** engine modeled on `AlbrechtL/welle.io` (38 channels `5A–13F`, `2.048 MS/s` Mode I OFDM `2048`-FFT, 64-state Rate-1/4 Viterbi FIC, CRC-16-CCITT, FIG `0/1`/`0/2`/`1/0`/`1/1`, built-in self-test).
- Retired the v3.2 Frutiger Aero theme in favor of the clean obsidian + cyan/emerald/amber **Modern RF Studio** UI.

---

## [3.2.0] — 2026-12-22 — Frutiger Aero Edition, Instant Startup & Hardware Tweaks

- Enabled DXVA2/D3D11VA GPU hardware decoding and automatic GitHub update checks by default.
- Moved `LibVLC` initialization and VID/PID pre-filtered USB discovery off the UI thread for instant startup.
- Added live picture adjustments (brightness, contrast, saturation, gamma), audio lip-sync (`-500..+500 ms`), and configurable live caching buffer (`300..2000 ms`).
- Fixed a settings re-entrancy bug in `MainWindow.xaml.cs` and added startup/install performance diagnostics.
