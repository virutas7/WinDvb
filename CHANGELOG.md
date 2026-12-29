# Changelog

All notable changes to **WinDvb** are documented in this file.

---

## [4.4.0] — 2026-12-29 — Full 10-Module Audit Hardening, 256-pt FFT FM Scan & Click-to-Tune, `Ctrl+K` Command Bar, SPTS DVR & Blog V4 HF Upconverter

### Thank You to the Community
Thank you to everyone running WinDvb on real USB tuners and SDR dongles around the world! This major release is the result of a multi-round, 10-module full codebase audit covering every driver, DSP pipeline, MPEG-TS path, installer step, updater transaction, and WPF lifetime handler — plus five new power-user features designed for faster, cleaner, rock-solid daily use.

### Major New Features
- **Real 256-pt Radix-2 FFT FM Spectrum, Hopped Band Scanner & Click-to-Tune (`RadioEngine.cs`, `MainWindow.Radio.cs`):** Replaced the placeholder spectrum view with a real 256-point radix-2 FFT baseband spectrum rendered via a GPU `ScaleTransform` bar pool, interactive **Click-to-Tune** (`MouseDown` / drag / `MouseWheel`), and a fast **`2.048 MS/s` FFT-hopped FM band scanner** aligned strictly to the 100 kHz grid (`±800 kHz` usable span, zero blind spots) with strict local peak detection and 8-character RDS PS dwell.
- **Airspace-Safe `Ctrl+K` Command Bar & Toast Notifications (`MainWindow.xaml`, `MainWindow.xaml.cs`):** Added a fast keyboard-driven `Ctrl+K` quick-jump bar for switching tabs, tuning channels, or running common actions without touching the mouse, paired with non-blocking `ToastPill` status feedback.
- **Single-Program (SPTS) Lossless `.TS` DVR Recording (`WinDvbEngine.cs`, `MpegTsEngine.cs`):** Added `StartRecording(int activeServiceId = 0)` supporting DVB-T/T2/C TV **and** DVB radio with clean `VideoPid > 0` / `AudioPid > 0` filtering (no raw `PID 0x0000` leak), `AudioEsDescriptors` preserved for AC-3/E-AC-3 (`0x6A`/`0x7A`), safe `IOException` stop, and automatic stop when retuning or starting a region scan.
- **Native RTL-SDR Blog V4 `<28.8 MHz` HF Upconverter Routing (`R82xxTuner.cs`):** Automatically switches `GPIO5=false`, `reg 0x06 bit3 (0x08)` (`CABLE2_IN`), and applies the `+28.8 MHz` LO offset when tuning below `28.8 MHz` on Blog V4 hardware (while keeping `GPIO0` Bias-T strictly `0V OFF`).
- **Transactional Self-Updater with `.update_stage` & `.bak` Rollback (`UpdateService.cs`):** Stages verified updates in `.update_stage`, backs up replaced files to `.bak`, enforces strict `-ErrorAction Stop` on all PowerShell `Move-Item`/`Remove-Item` steps, rolls back automatically on failure, and enforces a GitHub host allowlist on both in-place and installer downloads.

### Multi-Round 10-Module Audit Hardening (0 Critical/High Bugs Remaining)
- **Drivers & WinUSB Safety (`Rtl2832Device.cs`, `R82xxTuner.cs`, `WinUsbDevice.cs`, `DvbDeviceRegistry.cs`, `Af9035Device.cs`, `CxUsbDevice.cs`, `HauppaugeTm6010Device.cs`, `Tm6010Controller.cs`, `Tm6010IsochDemuxer.cs`, `Si2168Demod.cs`, `Si2157Tuner.cs`, `Xc3028Tuner.cs`):**
  - Glitch-free `GPO=0` asserted **first** in `EnsureBiasTeeOff`/`SetGpioOutputBit`, `volatile _opened`, `_ioLock` in `Dispose()`, local `usb` snapshot, and immediate rethrow of `ObjectDisposedException` & permanent Win32 errors (`2, 5, 6, 22, 1167`). Probes `0x3A` first on Blog V4.
  - Eliminated AB-BA deadlock in `CxUsbDevice.Dispose()` (calls `Sleep()`/`PowerControl(false)` before locking `_cmdLock`).
  - Added `_ctrlLock` and normalized path deduplication (`#{guid}` stripped) + single-shot `Interlocked.Exchange` dispose in `WinUsbDevice`; skipped `&MI_01` IR interfaces in `DvbDeviceRegistry`.
  - Serialized `_cmdLock`/`_ioLock`/`_busLock` across AF9035/CXUSB/TM6010/Si2168/Si2157/Xc3028; ping-pong output buffers in `Tm6010IsochDemuxer`; fast exit on 5-byte AF9035 error frames; `Si2157` `0x40` ERR check; `Xc3028` 1-byte firmware write fix; `Si2168` `NoStreamIdFilter` & `6.9 MS/s` default DVB-C symbol rate.
  - Clamped & recomputed `mixDiv` on non-R828D tuners; trimmed `SysFreqSel` sleep from `250 → 60 ms`.
- **MPEG-TS, Engine, Radio, DAB+, ISDB-T & Analog (`MpegTsEngine.cs`, `WinDvbEngine.cs`, `RadioEngine.cs`, `DabOfdmEngine.cs`, `DabFicDecoder.cs`, `RdsDecoder.cs`, `IsdbtOfdmEngine.cs`, `AnalogEngine.cs`):**
  - Expanded MPEG-TS `_carry` to `376` bytes with 2-byte sync validation, `long[8192]` PID counters, `program_number == sid`, SDT `table_id` check, and metadata diff before `_servicesVersion++`.
  - Added `_tuneGen`/`_activeTunes` tracking, fast `100 ms` telemetry polling while unlocked (`850 ms` once locked), and `4000 ms` `StopScan()` join timeout.
  - Preserved `_volume`/`_muted` via `EnsureAudioOut()` across RTL and TM6010 FM, normalized TM6010 VU `0..100`, drained IQ channels & reset audio under `_dspLock` on retune.
  - Fixed DAB frame-boundary shift deadlock, added `OE` filtering for FIG 0 (`0x40`) & FIG 1 (`0x08`), ETSI TS 101 756 EBU Latin decoding, and hoisted Viterbi/FIC buffers.
  - Hardened `RdsDecoder` (rejects 1-bit FEC on Block C/C') and `IsdbtOfdmEngine` (rejects `"Unused"`/`"Reserved"`, resets TMCC lock state on unlock, requires `_consecutiveValidTmcc >= 2`).
  - Wrapped all `AnalogEngine` entry points in `_lifecycleLock`, added static 65 KB `IqMagLut`, interruptible `50 ms` TM6010 sleeps, VSync tolerance + `ClearRowsFrom`, `_nrPrimed`, 4:1 decimating LPF in `RtlTvAudioDemodulator`, and strict `st.HSyncLock` in TM6010 scan.
- **Security, Installer, Updater & Telemetry (`UsbDriverInstaller.cs`, `UpdateService.cs`, `TelemetryService.cs`, `AppSettings.cs`, `SetupWindow.xaml.cs`):**
  - Removed duplicate `SignCatalogFile` call, deleted CNG private keys in `finally` & self-test, stopped deleting prior WinDvb certs, and removed false-success `259` exit code handling.
  - Caught `UnauthorizedAccessException` and used append-only `Enqueue()` in `TelemetryService` (`400 ms` dispose flush); cleaned up `.tmp` in `AppSettings` `finally`.
  - Fixed `SetupWindow` `ResolveInstalledDir()`, `\WinDvb` suffix on non-empty custom dirs, Back navigation from Page 4 (`BtnAction.IsEnabled = true`), per-entry progress + `installed_files.txt` manifest, and temp CWD for `SpawnPendingSelfDelete()`.
- **WPF UI Fluidity & Native LibVLC Lifetime Safety (`MainWindow.xaml.cs`, `MainWindow.Analog.cs`, `MainWindow.Radio.cs`, `UpdateDialogWindow.xaml.cs`, `DriverInstallWindow.xaml.cs`):**
  - Enforced full Dekker acquire/release handshake (`Interlocked.Exchange` + `Volatile.Read`) and bounded waits for `_activeProofReads == 0` across `ReleaseActivePlaybackResources()`, `ReleaseActivePlaybackResourcesAsync()`, `SchedulePlaybackProofTelemetry()`, and `OnClosing()`, eliminating native LibVLC `Play()`/`Stop()` and proof-read use-after-free races.
  - Added ping-pong `_analogFrontBuf`/`_analogBackBuf` frame buffers in `MainWindow.Analog.cs`, scoped Live TV/Analog hotkeys strictly to their active tabs, isolated `StartLanServer` in `OnLoaded`, stopped debounce/toast timers on close, enabled download cancellation in `UpdateDialogWindow`, and guarded `DriverInstallWindow.OnLoaded`.

---

## [4.3.4] — 2026-12-29 — Telemetry-Driven Stability Fixes (USB Glitch Recovery, Radio Gain Guard & DAB+ UTF-8 Labels)

### Stability & Bug Fixes (from live `v4.3.3` telemetry — 4,206 events across 13 countries)
- **Guarded Radio Gain UI Against USB Glitches (`RadioEngine.cs`, `MainWindow.Radio.cs`):** Fixed an unhandled `Win32Exception` (`err=31` / `ERROR_GEN_FAILURE`) on the WPF UI dispatcher when toggling AGC or dragging the RF gain slider during a transient USB hiccup or unplug. Both `RadioEngine.SetGain()` and the Radio UI event handlers now catch USB control errors cleanly instead of crashing the dispatcher.
- **Progressive USB Control Backoff & Safe I2C Gate Teardown (`Rtl2832Device.cs`, `R82xxTuner.cs`):** Replaced the flat `5 ms` retry delay in `CtrlMsg()` with progressive backoff (`10 / 20 / 40 / 80 ms`) so transient `err=31` control transfer glitches recover reliably. Wrapped all `SetI2cGate(false)` calls in `finally` blocks so a failed gate-close never masks the underlying error.
- **Cold-Boot Tuner Retry & Unsupported Tuner Identification (`Rtl2832Device.cs`):** Retries `R820T/R820T2` (`0x1A`) and `R828D` (`0x3A`) probing once after a `25 ms` I2C gate reset to eliminate cold-boot NACK failures. When an unsupported tuner responds, WinDvb now identifies it explicitly (`Elonics E4000`, `Fitipower FC0012`, `Fitipower FC0013`, or `FCI FC2580`) instead of showing a generic failure.
- **DAB+ FIG 1 UTF-8 Label Decoding (`DabFicDecoder.cs`):** Fixed mojibake in accented DAB+ service and ensemble labels (such as `#RTL102.5 napulè` showing as `#RTL102.5 napulÃ¨`). Added `DecodeDabLabel()` supporting `charset=0x0F` (UTF-8), `charset=0x06` (UCS-2 BE), and strict UTF-8 auto-detection for stations broadcasting UTF-8 bytes under `charset=0x00`, with a regression check in `DabFicDecoder.RunSelfTest()`.

---

## [4.3.3] — 2026-12-29 — Critical Hardware Safety Hotfix: RTL-SDR Blog V4 Bias-T (GPIO0) Active-LOW Fix

### Critical Hardware Safety Fix
- **Fixed RTL-SDR Blog V4 4.5V Bias-T (`GPIO0`) Turning ON in TV Mode (`Rtl2832Device.cs`):** Previously, `EnsureBiasTeeOff()` left RTL2832U `GPIO0` in Hi-Z input mode (`GPOE=0, GPD=1`) instead of actively driving `GPIO0` to `0V` LOW as an output (`GPD=0, GPOE=1, GPO=0`, matching `rtlsdr_set_bias_tee(dev, 0)` in `rtlsdrblog/rtl-sdr-blog`), which allowed the RTL-SDR Blog V4 4.5V DC Bias-T (and its red SMA LED) to activate during TV viewing. Verified live on physical RTL-SDR Blog V4 hardware — red Bias-T LED stays **100% OFF**.
- **Removed Legacy `GPIO3`/`GPIO6` Writes on Blog V4 (`Rtl2832Device.cs`):** `PowerControl()` no longer drives generic DVB-T `GPIO3`/`GPIO6` pins on RTL-SDR Blog V4 devices and explicitly clears any stale latched `GPIO3`/`GPIO6` output state left by previous runs or drivers.
- **Continuous Lifecycle Re-Assertion & Diagnostics (`Rtl2832Device.cs`, `App.xaml.cs`):** Re-asserts `EnsureBiasTeeOff()` after `Open()`, `Tune()`, `EnterSdrModeCore()`, `ExitSdrModeToDvbtCore()`, and `Dispose()`. Added `ReadGpioDiagnostics()` and live `GPO/GPI/GPOE/GPD` checks covering `Open`, DVB-T `Tune (530 MHz)`, and `Exit SDR->DVB-T` in `--test-rtl-analog`.
- **Direct Output-Register Verification:** Updated `BiasTeeSafelyOff` to check `GPO[0]=0 && GPOE[0]=1 && GPD[0]=0` (on RTL2832U, `GPI`/`0x3002` does not mirror pins configured as outputs).

---

## [4.3.2] — 2026-12-29 — Analog TV Video/Audio Switch, Line Waveform Oscilloscope & Temporal Denoise

### New Analog TV Features (RTL2832U / Blog V4)
- **1-Click `Video (B/W)` ↔ `Audio Only` TV Carrier Switch (`AnalogEngine.cs`, `AnalogChannelPlan.cs`, `MainWindow.xaml`, `MainWindow.Analog.cs`):** Because an RTL2832U cannot capture both a 5 MHz vision carrier and its +4.5…+6.5 MHz sound carrier simultaneously inside 2.4 MS/s, users can now toggle instantly between full-frame B/W video and demodulated **48 kHz TV audio** on the exact broadcast sound carrier for all 11 standards (`+5.5 MHz` PAL-B/G, `+6.0 MHz` PAL-I, `+6.5 MHz` PAL-D/K & SECAM-D/K, `+4.5 MHz` NTSC-M/J & PAL-M/Nc, and `±6.5 MHz` **AM** for French SECAM-L/L').
- **New `RtlTvAudioDemodulator` (`960 kHz IQ → 48 kHz stereo PCM`):** Polar FM discriminator with exact per-standard deviation (`±50 kHz` / `±25 kHz`) and `50/75 µs` de-emphasis, plus AM envelope demodulator for SECAM-L, DC blocker, soft limiter, calm Smart RF AGC, and real-time RMS/VU metering.
- **Live RTL-SDR Video Tools (Zero-Retune):**
  - **Line Scope:** Broadcast waveform oscilloscope overlay of the center scanline along the bottom edge (with dashed HSync threshold line).
  - **Denoise (NR):** Temporal frame averaging (`0.60 × prev + 0.40 × curr`) to pull weak analog text and logos out of snow.
  - **Invert:** Live negative ↔ positive video modulation polarity toggle.
  - **H-Hold Trim (`±2.0%`):** Fine horizontal line-length adjustment for drifting VCRs and RF modulators.
- **Expanded Verification:** Extended `AnalogEngine.RunSelfTest()` to cover all 11 sound offsets, `SECAM-L` Band I vs UHF offset sign, `FM`/`AM` TV audio demodulation, and `Line Scope + NR + Invert`.

---

## [4.3.1] — 2026-12-29 — Full-Frame Analog TV Fix, 11 World Channel Plans & Multi-Tuner Auto-Scan

### Analog TV Studio Overhaul
- **Fixed 1/4-Screen Snow / 3/4-Black RTL2832U Analog Rasterizer (`AnalogEngine.cs`):** Previously, each scanline (~131 samples at `2.048 MS/s`) was written into only the left third of the `384`-pixel frame buffer, leaving the rest empty/black. Upgraded to `2.4 MS/s` exact decimation (`28.8 MHz / 12`) with a dedicated `RtlEnvelopeRasterizer` that linearly resamples every horizontal scanline across **all `384` pixels** (`384×288` for 625-line, `384×240` for 525-line), adds fractional line-length phase accumulation, broad VSync alignment, positive modulation support (`SECAM-L`), live Brightness/Contrast controls, and calm Smart RF AGC.
- **Complete Worldwide Analog Channel Plans (`AnalogChannelPlan.cs`, `Tm6010Controller.cs`, `Xc3028Tuner.cs`):** Added **11 broadcast standards** with exact VHF/UHF vision carrier presets (`600+` presets total): `PAL-B/G (Europe)`, `PAL-I (UK / Ireland)`, `PAL-D/K (OIRT)`, `SECAM-L (France)`, `SECAM-D/K (OIRT)`, `NTSC-M (Americas / Korea)`, `NTSC-J (Japan)`, `PAL-M (Brazil)`, `PAL-Nc (Argentina / Uruguay)`, `PAL-B/G (Australia)`, and `PAL-B/G (Italy)`.
- **Multi-Tuner Standard-Based Auto-Scan (`AnalogEngine.cs`, `WinDvbEngine.cs`):** Analog channel scanning now works on **both** `Hauppauge HVR-900H (TM6010)` **and** `RTL2832U / Blog V4` dongles (no longer Hauppauge-only!). The RTL2832U scanner steps through the selected standard's preset channels and scores true analog carriers using horizontal line-rate (`15.625 / 15.734 kHz`) autocorrelation minus half-line rejection, saving labeled presets (`E21 (471.25 MHz)`, etc.).
- **Channel Stepping & Preset Picker (`MainWindow.xaml`, `MainWindow.Analog.cs`):** Added a **Broadcast Channel** dropdown with `◀ Ch-` / `Ch+ ▶` wrap-around stepping right above Fine Frequency (`-0.25` / `+0.25 MHz`), synced automatically when changing standards or clicking saved channels, and wired `Stop` to cancel active scans cleanly.
- **Expanded Verification (12/12 Self-Tests + Live RTL-SDR Blog V4 Test):** Added `AnalogEngine.RunSelfTest()` (all 11 standards, 4-quadrant full-frame coverage on noise & synthetic PAL-B/G, HSync lock, and scanner discrimination) and a `--test-rtl-analog` live hardware smoke test.

---

## [4.3.0] — 2026-12-29 — Deep Codebase Audit, ISDB-T & MPEG-TS Hardening, Zero-Deadlock Lifecycle & 100% 15-Language Parity

### Thank You to the Community
Thank you to everyone testing WinDvb across real USB TV tuners and SDR dongles worldwide. Your field diagnostics and feedback directly drove every single root-cause fix in this deep stability and DSP hardening release.

### USB Transport, Native Drivers & Hardware Safety
- **Eliminated Native UAF & Disconnect CPU Spin (`WinUsbDevice.cs`, `LibUsbKDevice.cs`):** Added interlocked active-I/O tracking (`_activePipeIo`), abort-before-wait teardown in `Dispose()`, local handle snapshotting before P/Invoke, `activePending == 0` loop termination, and bounds checking on control transfers and isochronous packet offsets.
- **Hardened Built-in 1-Click Driver Installer (`UsbDriverInstaller.cs`):** Eliminated DLL load race conditions, matched post-install devices by `DeviceInstanceId`, drained `stderr` concurrently with timeout termination in `BuildCatalogFile` and `RunPnpUtilInstall`, and cleaned up ephemeral CNG keys in `SignCatalogFile`.
- **Serialized Hardware I/O & Fixed Driver Edge Cases (`Rtl2832Device.cs`, `R82xxTuner.cs`, `Si2168Demod.cs`, `Si2157Tuner.cs`, `Af9033Demod.cs`, `It913xTuner.cs`, `Tm6010IsochDemuxer.cs`, `DvbDeviceRegistry.cs`):** Added `_ioLock` guards, safe `Open()` failure cleanup, corrected `Si2168` property `0x1008` bytes and 17-byte firmware record check, fixed `R82xxTuner.Init()` state resets and PLL `divNum` clamping, synchronized `Tm6010IsochDemuxer`, fixed `Af9033` SNR LUT fallback, and switched `libusbK` deduplication to device path.

### DSP, Radio & ISDB-T 1-Seg
- **Complete `IsdbtOfdmEngine.cs` Rewrite:** Fixed four core DSP defects that prevented TMCC lock even on strong OFDM signals — upgraded to a 131k zero-drop ring buffer, exact 1-symbol stride (`2048 + GI`) with 1-sample fine timing lock, continuous inter-symbol fractional CFO derotation, integer CFO bin-shift search (`[-16..+16]`), and soft-combined DBPSK TMCC decoding. Upgraded `RunSelfTest()` to run a full synthetic IQ → FFT → CFO (`+2300 Hz`) → DBPSK → TMCC pipeline end-to-end.
- **DAB+, FM Stereo & RDS Hardening (`DabOfdmEngine.cs`, `FmDemodulator.cs`, `RdsDecoder.cs`, `WinMmAudioOut.cs`, `RadioEngine.cs`):** Added NULL→PRS rising edge refinement and continuous CFO phase tracking for DAB+, fixed the inverted 19 kHz stereo pilot PLL sign with a 2nd-order IIR bandpass filter (`Q=16`), required two consecutive 0-error blocks before RDS lock with atomic 4-segment PS staging, safely unprepared failed `waveOutWrite` headers, and prevented `StopScan()` self-deadlocks.

### MPEG-TS, Engine, Analog & Background Services
- **Fixed Missing Services on Locked Muxes (`MpegTsEngine.cs`, `LiveTsPipeStream.cs`):** Properly handled `pointer_field` continuation tail bytes and multi-section loops across PAT/PMT/SDT/EIT, fixed `ParseSdtSection` descriptor advancement, aborted partial collectors on `TEI=1`, added PAT/PMT fallback in `GetLiveServices()`, added atomic `ChannelStore.Save`, and guarded `LiveTsPipeStream` disposal.
- **Fixed Pump Spin & Cancellation (`WinDvbEngine.cs`, `AnalogEngine.cs`, `DirectShowAnalogHelper.cs`):** Guarded pump read/align exceptions with disconnect backoff, fixed SPTS `PcrPid` checks, made scan lock PSI waits cancellation-aware, serialized `AnalogEngine.Stop()`, and released COM property bags properly.
- **Hardened Self-Updater & Telemetry (`UpdateService.cs`, `TelemetryService.cs`, `AppSettings.cs`):** Wrote updater PowerShell scripts as **UTF-8 with BOM** (fixing non-ASCII Windows usernames), added **ZIP Slip** path-traversal validation, dropped permanent HTTP 4xx poison-pills in telemetry queue flushing with atomic rewrites and `%PROGRAMDATA%` install-meta fallback, and added locked atomic `AppSettings.Save()`.

### WPF Lifecycle, Localization & Installer
- **Eliminated LibVLC Close Deadlock & `0x0` Playback Proof (`MainWindow.xaml.cs`, `MainWindow.Radio.cs`, `MainWindow.Analog.cs`):** Stored and unsubscribed `MediaPlayer` delegates, detached `VideoView.MediaPlayer`, stopped/disposed LibVLC cleanly off the UI thread with bounded wait, added `media.Tracks` fallback for `playback_proof` resolution, scoped single-key Live TV hotkeys to the Live view, kept Analog volume/mute visible in DirectShow mode, added confirmation prompts before deleting recordings or clearing channels, and supported double-click replay.
- **100% Translation Parity Across All 15 Languages (`Strings.cs`):** Filled all missing keys across `zh`, `hi`, `ar`, `pt`, `fr`, `de`, `ru`, `ja`, `ko`, `it`, `tr`, `pl`, and `nl` (all **161/161** keys per language), added automatic Arabic RTL `FlowDirection`, and upgraded `Strings.RunSelfTest()` to enforce full parity.
- **Installer & Telemetry Worker Hardening (`WinDvb.Installer`, `worker.js`):** Added custom `InstallLocation` resolution and self-deleting uninstaller support, de-elevated post-install launch via `explorer.exe`, graceful close-before-kill with extract retries, `%PROGRAMDATA%` metadata fallback, path validation, `Close` guard while busy, dynamic sidebar version badge, and added the official GNU GPL-3.0 `LICENSE` file. Hardened `tools/telemetry-worker/worker.js` (64 KB UTF-8 byte check, modern base64 encoder, `crypto.randomUUID()`, env validation, array rejection).

---

## [4.2.1] — 2026-12-28 — Smarter Regional Presets, Faster VHF/UHF Scanning & Telemetry Deduplication

### Thank You to the Community
Thank you to everyone testing WinDvb across real SDR and USB TV dongles around the world. Real-world field diagnostics continue to surface subtle scanner, preset, and telemetry edge cases that are nearly impossible to catch on a single bench — this release directly fixes every one of them.

### Key Improvements & Fixes
- **Expanded & Clarified Regional TV Presets (`WinDvbEngine.cs`, `MainWindow.xaml`, `OnboardingWindow.xaml`):**
  - Upgraded **`Europe Full (VHF 7M + UHF 8M)`** (`eu`) to scan **VHF Band III Ch 5–12 (7 MHz)** alongside UHF Ch 21–60 (8 MHz) so European VHF DVB-T muxes are discovered out of the box.
  - Added dedicated **`Europe VHF Band III (Ch 5–12 · 7 MHz)`** (`eu_vhf`) and **`Europe UHF Only (Ch 21–60 · 8 MHz)`** (`eu_uhf`) presets, and added VHF Band III to **`Italy (VHF+UHF DTT)`** (`it`).
  - Added a direct **`Latin America / Japan (ISDB-T 1-Seg)`** (`isdbt`) tile in the TV Scan view that jumps straight into the Radio → ISDB-T 1-Seg scanner in one click.
  - Symmetrical 3×4 preset grid across Scan, Settings, and Onboarding with clear **`[DVB-T2 Tuner]`** / **`[DVB-C Tuner]`** hardware labels, synchronized with the user's saved `DefaultRegion`.
- **Fail-Fast Tuner Capability Check & Zero Scan-Error Spam (`WinDvbEngine.cs`, `MainWindow.xaml.cs`):**
  - `StartRegionScan()` now validates the selected preset against the connected tuner's `SupportedSystems` **before** starting the channel loop, displaying a clear one-line message instead of looping through dozens of unsupported channels and emitting repeated error events.
  - Added a live tuner capability banner in the Scan view that dims unsupported DVB-T2/DVB-C tiles when an RTL2832U-only tuner is connected.
  - Added clear tooltips to the Live TV manual tune `T` / `T2` / `C` delivery selector.
- **Faster Empty-Channel Scanning & Blog V4 Strong-Signal Relief (`WinDvbEngine.cs`):**
  - Lowered empty-channel base dwell from `2.0 s` to `1.75 s` and avoided wasting extra dwell time on noise-only `fsmStage == 9` (`snrDb == 0`) hits, while extending convergence time for real `fsmStage >= 10` muxes.
  - Added automatic temporary VGA relief (`-4` steps) on RTL-SDR Blog V4 when a strong mux stalls at `fsmStage == 10` with `DAGC <= 15`, restoring the user's VGA setting right after the channel finishes.
  - Added `cancelled` tracking to `scan_summary` telemetry and accurate `Stopped` status text when scans are cancelled.
- **Deduplicated & Timeout-Safe Anonymous Telemetry (`TelemetryService.cs`):**
  - Fixed a partial-batch re-send bug in `FlushAsync()` by moving queue trimming into `finally`, preventing already-delivered events from being re-sent after a mid-batch network error or timeout.
  - Raised HTTP flush timeout from `5 s` to `8 s`.
  - Added a 3-second consecutive-event deduplication window in `Enqueue()`.
- **Expanded Self-Test Suite (11/11):**
  - Added `TelemetryService.RunSelfTest()` (path scrubbing + dedup window) and `WinDvbEngine.RunScanPlanSelfTest()` (EU VHF+UHF, VHF-only, UHF-only, IT, DE DVB-T2, DVB-C, AU, TW).

---

## [4.2.0] — 2026-12-27 — 15 Languages, Refreshed Studio Theme & Lag-Free Navigation

### Major Enhancements
- **15 World Languages with Automatic Detection (`Strings.cs`, `AppSettings.cs`):**
  - Automatically detects the Windows display language on launch (falling back cleanly to English if unsupported) across **15 languages**: English, Español, 中文 (简体), हिन्दी, العربية, Português, Français, Deutsch, Русский, 日本語, 한국어, Italiano, Türkçe, Polski, and Nederlands.
  - Moved the language selector out of the top chrome into a clean **Settings → Language** dropdown (and the welcome guide Step 0 dropdown).
- **Refreshed Carbon Graphite + Electric Sapphire-Indigo Studio Theme (`DarkStudioTheme.xaml`):**
  - Updated surfaces, accent buttons, active nav rail indicators, segmented pills, combo boxes, list selection highlights, and progress bars to a cohesive high-contrast palette.
  - Added custom slim dark scrollbars across all scrollable views.
- **Cleaner Interface & Razor-Sharp Vector Icons (`MainWindow.xaml`, `OnboardingWindow.xaml`, `DriverInstallWindow.xaml`, `UpdateDialogWindow.xaml`):**
  - Removed noisy top-bar status pills and clutter from the Live TV standby card.
  - Replaced blurry raster `.ico` scaling in the brand mark, Live TV standby view, welcome guide, and update modal with crisp scalable WPF vector emblems that stay sharp at any DPI.
- **Zero-Lag Tab Switching & Async Tuning (`MainWindow.xaml.cs`, `MainWindow.Radio.cs`, `MainWindow.Analog.cs`):**
  - Moved device discovery, connect/disconnect, DVB-T tuning, FM/DAB+/ISDB-T tuning, DirectShow enumeration, and Analog TV startup off the UI thread so the interface stays completely responsive.
  - Added 70 ms debouncing on the FM frequency dial and pooled 64 reusable spectrum bars instead of rebuilding the canvas on every tick.
  - Replaced heavy tab transform animations with a crisp 85 ms opacity transition and visibility-gated UI telemetry updates.
- **Expanded Self-Test Suite (9/9):**
  - Added `Strings.RunSelfTest()` verifying all 15 language dictionaries, required keys, locale normalization, and English fallback.

---

## [4.1.3] — 2026-12-27 — 1-Click Automatic In-Place Updater & Mandatory Update Notifier

### Major New Feature
- **Always-On Startup Update Check & Rich Release Modal (`UpdateDialogWindow.xaml/.cs`):**
  - WinDvb now always checks GitHub Releases automatically on every launch (disable toggle removed from Settings).
  - When a newer version is available, an eye-catching Dark Studio update dialog pops up automatically showing the version transition (`vX.Y.Z → vA.B.C`), release headline, formatted highlights/changelog (stripping raw markdown and trailing download/verification sections), and package size.
  - Clicking **`X`** or **Later** dismisses **only that specific version** (`DismissedUpdateVersion` in `AppSettings.cs`) — as soon as a newer version ships, the modal pops up again automatically.
- **1-Click Automatic In-Place Self-Updater (`UpdateService.cs`):**
  - Clicking **Update & Restart Now (1-Click)** downloads the `WinDvb-*-win-x64.zip` package with live MB/percentage progress, validates `WinDvb.exe` & `WinDvb.Core.dll` inside the archive, extracts files directly over the install directory via a silent hidden PowerShell 5.1 helper (elevating only when needed for `Program Files` and relaunching non-elevated via `explorer.exe`), updates `DisplayVersion` in Windows Uninstall registry, cleans up temp files, and restarts WinDvb automatically — **zero Setup wizard popup**.
  - Added deterministic `UpdateService.RunSelfTest()` (**8/8 `--self-test` checks**).

---

## [4.1.2] — 2026-12-27 — Real-World Telemetry Polish: Fast-Attack FM AGC, RTL2832 I2C Recovery, DVB-T Dwell & Onboarding Refresh

### Root-Cause Fixes (Driven by Live Field Diagnostics)
Thank you to everyone testing WinDvb in the wild! Anonymous diagnostic reports from real Windows 11 RTL2832U sessions caught three subtle bugs that we could never have reproduced without real-world RF data:
- **Fast-Attack FM Smart Auto-Gain (`RadioEngine.cs`) — Fixes ADC Clipping on Strong Local Stations:**
  - *Root cause 1:* `MainWindow.Radio.cs` calls `ApplyCurrentRadioAudioAndGain()` on every FM tune, and `SetGain(true, ...)` was unconditionally resetting `_gainStepIdx` back to `29.7 dB` even when Auto-Gain was already active — wiping out the AGC-adapted level.
  - *Root cause 2:* Calm `1500 ms` stepping (`-2` max) reacted too slowly on strong local FM broadcasters entering around `-0.6 dBFS` (causing `2.7%–15.1%` ADC clipping despite clean 100% RDS decode).
  - *Fix:* Preserves the AGC-adapted gain step across auto-mode retunes, adds a **dual-speed attack/release loop** (`350 ms` fast attack with `-4` step drops when `clipPct > 1.0` or `signalDbfs > -4.0`), and keeps calm `1500 ms` hysteresis during normal listening so there are zero I2C clicks or RDS phase jumps.
- **RTL2832U I2C Repeater Gate Reset (`Rtl2832Device.cs`) — Recovers `WinUsb_ControlTransfer err=31`:**
  - Retries inside `I2cWrite` and `I2cRead` now explicitly close and reopen the RTL2832U I2C gate (`SetI2cGate(false)` → `15 ms` → `SetI2cGate(true)`), recovering USB 3.0 xHCI transient NAK stalls cleanly.
- **Extended DVB-T `fsmStage >= 9` Scan Convergence Dwell (`WinDvbEngine.cs`):**
  - During regional DVB-T scans, channels that reach `fsmStage >= 9` (active carrier/TPS sync) now automatically receive **+1.0 s extra dwell time** (`maxChecks = 12` × `250 ms` = `3.0 s` max) before moving on, reducing near-lock misses on 7 MHz and 8 MHz multiplexes.
- **Accurate Cancelled Radio Scan Telemetry (`RadioEngine.cs`):**
  - FM, DAB+, and ISDB-T 1-Seg scanners now track actual steps/channels scanned and report cancellation accurately instead of forcing `100%` or emitting full-band scan summaries when interrupted.
- **Modernized First-Run Onboarding (`OnboardingWindow.xaml/.cs`):**
  - Updated all stale `WinDvb 3.2` and external **Zadig** references to `WinDvb 4.1.2` and wired the **Install USB Driver (1-Click)** button directly to the built-in elevated installer (`--install-driver`), detecting both **WinUSB** and **`libusbK`** tuners as ready.
- **True `startup_perf` Latency & Atomic First-Run Telemetry:**
  - Restarted `StartupWatch` after `OnboardingWindow` closes so `startup_perf` reflects actual `MainWindow` load speed rather than time spent reading the welcome guide.
  - Persisted `AnonymousInstallId` immediately on first `AppSettings.Load()`, claimed `install_meta.json` atomically via `File.Move` to prevent duplicate `install_complete` reports from racing instances, and added `tunerModel` (`dev.DebugInfo`) to `device_open` events.
  - Updated `WinDvbEngine.OpenDevice` missing-driver error message to point users to the built-in **USB Driver** button (Zero Zadig).

---

## [4.1.1] — 2026-12-27 — Hotfix: `.cat` v2.0 Hash Verification, TM6010 3072B Isoch, Smooth Audio & HVR-900H FM `INPUT1`

### Root-Cause Fixes (Verified Live on Hauppauge WinTV-HVR-900H!)
- **Fixed `UsbDriverInstaller` `.cat` Validation Error (`"El hash para el archivo no está presente..."`):**
  - Replaced manual raw `CryptCATPutMemberInfo` calls with Microsoft's official `New-FileCatalog -CatalogVersion 2.0`, appended `HWID1` / `OS` attributes via `wintrust.dll` `CryptCATOpen(EXISTING)`, signed with ephemeral RSA-2048 (`mssign32.dll` `SignerSignEx`), and upgraded `RunSelfTest()` to strictly verify **3/3 Authenticode SHA-256 hashes** inside the signed catalog (`Test-FileCatalog` `Status: Valid`, Windows stores untouched in self-test).
- **Fixed TM6010 Isochronous Microframe Truncation (`2048` → `3072` bytes):**
  - `libusbK.dll`'s `UsbK_QueryPipe` already returns `MaximumPacketSize = 3072` pre-multiplied. Passing `MaxBytesPerInterval = 0` caused `EffectivePacketSize` to mask `& 0x7FF` and truncate every microframe to `2048` bytes (dropping 33% of Analog TV & audio data). Now passes `MaxBytesPerInterval = pinfo.MaximumPacketSize` for exact `3072`-byte microframes.
- **Fixed HVR-900H Hardware FM Radio (`INPUT1` + Video-Off DMA + Band Scanner):**
  - Switched `RadioEngine.StartTm6010Fm` to the verified `useInput1: true` antenna path + `ConfigureFmSifAudio(true, 8)` (disabling unneeded video snow DMA so 100% Isoch serves steady 48 kHz audio), added `Xc3028Tuner.FastRetune`, and wired `StartTm6010FmScan` in `WinDvbEngine`.
- **Fixed Audio Stuttering (`WinMmAudioOut.cs`):**
  - Added a non-blocking `ConcurrentQueue<byte[]>` + dedicated coalescer thread that groups tiny `180 B` TM6010 packets into smooth `3840 B` (`20 ms` @ 48 kHz stereo) `waveOut` buffers.
- **Decoupled Analog YUY2→BGRA32 Thread + Clean FM→Analog DMA Restore + `-14 dB` PAL Audio Headroom:**
  - Moved BT.601 conversion off the `Highest`-priority USB Isoch thread, explicitly restored `0xCC = 0xE1` on Analog init so switching FM → Analog never gets stuck without video, and applied clean `-14 dB` headroom PAL-B/G 5.5 MHz SIF audio settings.

---

## [4.1.0] — 2026-12-27 — 1-Click Auto USB Driver Installer, Universal Analog Capture & Live HVR-900H Verification

### Major New Features
- **Built-in 1-Click Automatic USB Driver Installer (Zero Zadig!):**
  - Replaced external Zadig downloads and manual 3-step tutorials with a pure-C# native driver installer (`UsbDriverInstaller.cs`), embedded inside **both** `WinDvb-Setup-4.1.0.exe` (Step 3) **and** `WinDvb.App` (`DriverInstallWindow`, launched via single UAC elevation `WinDvb.exe --install-driver`).
  - Embeds only the official signed **`libusbK v3.1.0.0`** x64 driver payload (`libusbK.sys` 47.9 KB + `libusbK.dll` 100.3 KB = **148 KB total**) and uses Windows 10/11 inbox `winusb.inf` for WinUSB tuners.
  - Implements the full `libwdi`-style pipeline in pure C#: INF generation → SHA-256 Authenticode `.cat` catalog (`wintrust.dll` + `CryptSIPLoad`) → ephemeral RSA-2048 self-signing (`mssign32.dll` `SignerSignEx`, private key discarded immediately) → silent PnP binding (`newdev.dll` `UpdateDriverForPlugAndPlayDevicesW` with `pnputil` fallback) → live `CM_Get_DevNode_Status` verification with smooth step-by-step progress bar.
  - Auto-extracts `libusbK.dll` on demand so `LibUsbKDevice` works on clean Windows PCs without ever installing Zadig.
- **Universal DirectShow / UVC Analog Capture (`DirectShowAnalogHelper.cs` + `ViewAnalog`):**
  - Added pure-C# COM `ICreateDevEnum` video & audio device enumeration (zero extra NuGet packages) integrated directly into **Analog TV Studio** (`dshow://` via embedded LibVLC).
  - Instantly supports **EasyCAP UVC, MacroSilicon MS2100E/MS2109, Fushicai USBTV007, Syntek STK1160, Hauppauge USB-Live2, Empia `EM28xx`, Conexant `CX231xx`, Elgato Video Capture**, and generic VHS/AV-to-USB grabbers with **zero driver replacement**!
- **Expanded Hardware Registry (21 TM5600/TM6000/TM6010 + 34 DirectShow/UVC IDs):**
  - Added the full Linux `tm6000-cards.c` VID/PID table (Hauppauge, TerraTec, Beholder, Twinhan/AzureWave, ADSTECH, Freecom, MyGica U6813, Trident Generic) plus known `em28xx`, `cx231xx`, and EasyCAP capture IDs.
- **Hauppauge HVR-900H Hardware FM Radio (`RadioEngine.StartTm6010Fm`):**
  - Wired `TM6010 + XC3028L + SIF1` hardware FM audio straight into **Radio Studio** with live RMS dBFS metering and spectrum animation — HVR-900H now works across **Live TV (DVB-T), Analog TV, AND Radio FM**!
- **HSync Horizontal Pulse Lock on RTL2832U Analog Envelope Beta:**
  - Upgraded `AnalogEngine.StartRtlExperimental()` with falling-edge negative-modulation HSync detection (`±15%` line window) and live HSync/VSync lock status indicators.

### Critical Live-Hardware Bug Fixes (Caught on Real HVR-900H!)
- **`LibUsbKDevice.cs` `_KLST_DEVINFO` Struct Layout Fix:** Removed bogus leading `IntPtr Next` field and added missing `ClassGUID[256]` + `InstanceID[256]` to match `libusbk.h` byte-for-byte (fixes `DiscoverDevices()` missing HVR-900H in v4.0.0).
- **`LibUsbKDevice.cs` `UsbK_QueryPipeEx` → `UsbK_QueryPipe` Fix:** Fixed `EntryPointNotFoundException` on `libusbK.dll v3.1.0.0` (which exports `UsbK_QueryPipe` with 8-byte `WINUSB_PIPE_INFORMATION`, not `UsbK_QueryPipeEx`).
- **Second Audit Cleanup:** Unsubscribed `Analog.BgraFrameReady` and stopped DirectShow players on tab switch/close, removed unused `statTimer` in `AnalogEngine.cs`, and added `HardwareId` / `DeviceInstanceId` to `DetectedUsbTuner`.

### Real Live Hardware & Self-Test Verification
- **Live Hardware (`WinDvb.exe --test-hvr900h`) on real Hauppauge WinTV-HVR-900H (`2040:6600`, `libusbK`):**
  - `[PASS] Discovered Hauppauge WinTV-HVR-900H (TM6010) [Analog+DVB-T+FM]`
  - `[PASS] Opened TM6010 (0xF4) + XC3028L (xc3028L-v36.fw) + ZL10353 (0x14)`
  - `[PASS] Analog TV 471.25 MHz: 66 frames in 2.5s (720×498, 26.6 FPS, HSync=True, Audio=-0.3 dBFS, AGC=96)`
  - `[PASS] Hardware FM 92.9 MHz: active=True, Audio=-24.2 dBFS (SIF1)`
- **Deterministic Self-Tests (`WinDvb.exe --self-test`): 7/7 PASS** (including `UsbDriverInstaller` INF/CAT/RSA-2048 dry-run with Windows stores untouched, and `DirectShowAnalogHelper` COM enumeration).

### Bundle Size & Performance Optimization
- Added `<SatelliteResourceLanguages>en;es</SatelliteResourceLanguages>` to both projects and pruned verified-unused LibVLC plugin bloat (`access_output`, `stream_out`, `visualization`, `lua`, `mux`, `services_discovery`, `keystore`, `stream_extractor`, `video_splitter`, SRT/RIST/DCP/AV1/x264/x265/libass/gnutls, etc.) + debug-only `Microsoft.DiaSymReader.Native.amd64.dll` while keeping 100% of H.264/HEVC/MPEG-2/AAC/AC-3/DXVA2/D3D11VA/DirectShow `dshow://`/`StreamMediaInput`/10-band EQ intact.

---

## [4.0.0] — 2026-12-27 — Multi-Chipset Drivers, Hauppauge HVR-900H (TM6010) Analog TV Studio & Full Audit

### Major New Features
- **Full Conexant CXUSB / MyGica Driver (No More Stub!):**
  - Complete native C# WinUSB port of `Si2168` demodulator + `Si2157`/`Si2141` tuner from `signalwareltd/AndroidDvbDriver` with embedded firmwares (`dvbdemodsi2168{a20,a30,b40,d60}01fw`, `dvbtunersi21{58a20,41a10}01fw`).
  - Supports **MyGica T230, T230C, T230C v2, T230C2, and PT362** for **DVB-T, DVB-T2, and DVB-C** with automatic lock-transition streaming resync and real quarter-dB CNR telemetry.
- **Full Afatech AF9035 / ITE IT9135 Driver (Beta, No More Stub!):**
  - Complete native C# WinUSB port of `Af9035DvbDevice`, `Af9033Demod` (bit-exact register tables), and `It913xTuner` with embedded firmwares (`dvbusbaf903502fw`, `dvbusbit913501fw`, `dvbusbit913502fw`), 16-bit one's-complement framing checksum, and SNR/BER telemetry.
- **Hauppauge WinTV-HVR-900H (`TM6010 + XC3028L + ZL10353`) via `libusbK`:**
  - Added full `LibUsbKDevice` P/Invoke wrapper (`libusbK.dll`) supporting High-Speed Isochronous + Bulk transfers — solving Windows WinUSB **Code 10** (`STATUS_DEVICE_POWER_FAILURE`) caused by TM6010's AltSetting 0 isochronous endpoint.
  - Bundled `xc3028L-v36.fw` / `xc3028-v27.fw` firmwares (plus optional `%APPDATA%\WinDvb\firmware\` override).
  - Supports **DVB-T digital TV** (`ZL10353` demodulator with even-register I2C read workaround) AND **full hardware color Analog TV** (`PAL-B/G/I/DK/M`, `SECAM-L`, `NTSC-M`, Composite/S-Video, 48 kHz BE→LE PCM audio).
- **New Analog TV Studio Tab (`ViewAnalog`, `Ctrl+3`):**
  - Live `WriteableBitmap` (`Bgra32`) canvas with HSync / VSync / ColorLock LEDs, hardware picture controls (Brightness, Contrast, Saturation, Hue), Force Color & Swap U/V toggles, VHF+UHF carrier scanner, local PNG snapshots, and audio VU metering.
  - Includes **experimental RTL2832U software AM video envelope beta** (`384×288` grayscale) so RTL-SDR owners can inspect analog video sync bars too!
  - Automatic amber warning banner if a TM6010/HVR-900H is bound to `WinUSB` instead of `libusbK`.

### Full Code Audit Fixes & Optimizations
- **`MpegTsEngine.cs`:** Fixed silent packet truncation when aligned chunks exceed `64 KB` (dynamic `_alignedOut` growth) and added **MPEG-2 CRC-32 validation** on PAT, PMT, SDT, and EIT sections so RF noise can never inject corrupt channel names/PIDs. Added lock-free `ServicesVersion` counter to avoid redundant disk merges.
- **`WinUsbDevice.cs`:** Added `_disposed` guards across all P/Invoke operations, `WinUsb_AbortPipe`, and `Transport` / `RequiredDriver` metadata.
- **`WinDvbEngine.cs`:** Added `_recordLock` around `.TS` DVR writes, moved `OpenDevice(0)` outside `_devLock` (`EnsureDeviceOpen()`), added `AbortTsPipe()` before pump thread join to eliminate shutdown stalls, and coordinated clean mutual exclusion across Digital TV, Radio, and Analog engines.
- **`R82xxTuner.cs`:** Tracked `_lastFreqHz` so `ApplyBlogV4LiveOptions()` never accidentally enables the notch filter inside FM (`85–112 MHz`) or DAB (`172–242 MHz`) bands.
- **`RadioEngine.cs`:** Fixed USB race by calling `StopWorkerOnly()` and setting `_scanning = true` before launching band scans, reported real scan durations (`swAll.Elapsed.TotalSeconds`) to telemetry, and restarted the 2-thread worker cleanly after FM auto-scan.
- **`MainWindow` Performance:** Replaced every per-tick `new SolidColorBrush(...)` allocation with static `Frozen` brushes, debounced slider `AppSettings.Save()` writes (`400 ms`), disposed `UpdateService`, and added `WinDvb.exe --self-test` running **5 deterministic subsystem checks**.
- **Installer v4.0.0:** Upgraded Step 3 USB assistant to differentiate `WinUSB` vs `libusbK` (explicitly warning TM6010/HVR-900H users to pick `libusbK` in Zadig to prevent Code 10) and cleaned empty directories on uninstall.

### Telemetry v4 (Numeric Only — Zero Media Uploaded)
- Added anonymous numeric `analog_tune` and `analog_scan` events (`tools/telemetry-worker/worker.js` updated), enriched `playback_proof` with `driverFamily`, and enriched `fm_rds` with `driverFamily` + `audioRmsDbfs`.
- **Privacy guarantee preserved:** WinDvb never silently captures or uploads screenshots, video frames, or audio clips. Local PNG snapshots are strictly user-triggered and stored only on disk.

### Open-Source Credits
- Added an **Open-Source Credits & Attributions** card in **Settings** and `README.md` crediting `AndroidDvbDriver`, `rtl-sdr-blog`, `welle.io`, LinuxTV `v4l-dvb`, `LibVLCSharp`, `libusbK`, `Zadig`, and `SDR++`.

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
