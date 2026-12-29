# AGENTS.md — WinDvb Engineering Guide (v4.4.0)

This file is the authoritative technical handbook for AI coding agents working on **WinDvb**. Human-facing overview, screenshots, and downloads live in [`README.md`](README.md); release history lives in [`CHANGELOG.md`](CHANGELOG.md).

---

## 1. Project Overview & Scale

- **What it is:** A **100% native Windows desktop Digital TV, Analog TV & Radio Studio** built in **C# (.NET 8 + WPF)** with **embedded LibVLC 3.0.24** and direct user-mode **Microsoft WinUSB** / **`libusbK`** USB drivers.
  - **Zero** WebView2, **zero** Electron, **zero** Java, **zero** external Zadig binary, and **zero** local HTTP server by default (`port 8765` stays closed unless the user manually enables LAN HTTP streaming).
- **Scale (`v4.4.0`):** `29,276` lines of code (`49` `.cs` files = `25,905` LOC, `8` `.xaml` files = `2,736` LOC, web/worker/project files = `635` LOC) across **3 projects** (`WinDvb.Core`, `WinDvb.App`, `WinDvb.Installer`).
- **Philosophy:** Hobby open-source project built for fun, RF tinkering, and **vibecoded** with AI coding agents. All critical hardware paths are empirically validated against real hardware and anonymous telemetry (currently 25+ countries, 0 real bugs in `v4.4.0`).

### Supported Modes at a Glance
1. **Live Digital TV (DVB-T / T2 / C) & SPTS DVR:** Hardware demodulators streaming 188-byte MPEG-TS packets directly into LibVLC in RAM (`LiveTsPipeStream`), with DXVA2/D3D11VA GPU decoding (field-verified up to `3840×2160` 4K UHD) and lossless single-program (`.ts`) DVR recording for both TV and DVB radio.
2. **Radio Studio — FM Radio (256-pt FFT + Click-to-Tune + RDS + HVR-900H HW FM):** `960 kHz` IQ WBFM stereo (`19 kHz` pilot PLL, `50/75 µs` de-emphasis), real `256`-pt radix-2 FFT baseband spectrum, interactive Click-to-Tune, fast `2.048 MS/s` FFT-hopped band scanner, strict IEC 62106 RDS decoder, Smart RF AGC, plus native Hauppauge HVR-900H SIF1 hardware FM.
3. **Radio Studio — DAB / DAB+ (Band III) & ISDB-T 1-Seg:** Modeled on `AlbrechtL/welle.io` (38 Band III channels `5A–13F`, `2.048 MS/s` Mode I OFDM `2048`-FFT, 64-state Rate-1/4 Viterbi FIC, UTF-8 / UCS-2 / EBU Latin labels — field-verified up to 52 services) plus experimental Mode 3 ISDB-T 1-Seg (`Ch 14–69`, `+1/7 MHz`, `2.031746 MS/s`, DBPSK TMCC).
4. **Analog TV & Universal Capture Studio:** Hardware color PAL/SECAM/NTSC + SIF1 audio on Hauppauge HVR-900H (`TM6010 + XC3028L`, 21 `tm6000` boards), zero-driver-swap DirectShow/UVC (`dshow://`) capture, and full-frame RTL2832U envelope beta (**11 worldwide standards, 678 presets**, 1-click `Video (B/W)` ↔ `Audio Only` carrier switch, Line Scope, Temporal NR, Invert, H-Hold — field-verified with PAL `HSync+VSync` 50 FPS lock + `+5.5 MHz` TV audio).

---

## 2. Architecture & Threading Model

```text
USB Dongle (WinUSB or libusbK)
  ├── [DVB-T/T2/C Mode]
  │     DvbDevice.ReadTsBulk() ──► WinDvbEngine Pump Thread
  │                                  ├──► MpegTsEngine (188B sync, CRC-32, PAT/PMT/SDT, PID stats)
  │                                  ├──► LiveTsPipeStream (RAM ring) ──► LibVLC 3.0.24 (DXVA2/D3D11VA)
  │                                  └──► SPTS DVR FileStream (VideoPid>0 / AudioPid>0 filtered .ts)
  │
  ├── [Radio / ISDB-T IQ Mode] (_radioActive = true pauses DVB pump)
  │     USB Reader Thread (ThreadPriority.Highest, 64 KB bulk reads)
  │       └──► bounded Channel<byte[]> ──► DSP / Audio Consumer Thread (_dspLock)
  │              ├──► FM: 256-pt FFT + FmDemodulator (960→192→48 kHz) + RdsDecoder + WinMmAudioOut
  │              ├──► DAB+: DabOfdmEngine (2048-FFT, NULL/CP) + DabFicDecoder (Viterbi, FIGs)
  │              └──► ISDB-T: IsdbtOfdmEngine (Mode 3 2048-FFT, GI, CFO, DBPSK TMCC)
  │
  └── [Analog TV Mode] (_lifecycleLock serializes all transitions)
        ├── TM6010 (libusbK Isoch): Tm6010IsochDemuxer (ping-pong) ──► WriteableBitmap + WinMmAudioOut
        ├── RTL2832U Beta (2.4 MS/s): RtlEnvelopeRasterizer (384×288/240) OR RtlTvAudioDemodulator (4:1 LPF)
        └── DirectShow / UVC: DirectShowAnalogHelper (COM) ──► LibVLC dshow://
```

**Mode Exclusivity:** `WinDvbEngine` owns the active `IDvbDevice` and coordinates switching between DVB-T, Radio (`_radioActive`), Analog, and Region Scan. Never allow two consumers to read bulk/isoch endpoints concurrently. Starting a Region Scan automatically stops Radio, Analog, and any active DVR recording; calling `Tune()` stops any active DVR recording.

---

## 3. Complete Repository Map

```text
WinDvb/
├── WinDvb.sln
├── AGENTS.md                              # This engineering guide (for AI coding agents)
├── README.md                              # Human-facing overview, screenshots & downloads
├── CHANGELOG.md                           # Detailed per-release engineering changelog
├── LICENSE                                # GNU GPL-3.0
├── src/
│   ├── WinDvb.Core/                       # Core drivers, DSP, TS engine & services (~20.4k LOC)
│   │   ├── Usb/
│   │   │   ├── WinUsbDevice.cs            # Direct winusb.dll / setupapi.dll P/Invoke, _ctrlLock, path dedup
│   │   │   ├── LibUsbKDevice.cs           # Direct libusbK.dll P/Invoke (Isoch + Bulk for TM6010)
│   │   │   └── UsbDriverInstaller.cs      # Built-in 1-click WinUSB & libusbK INF/CAT/Sign/newdev installer
│   │   ├── DriverPayload/                 # Embedded signed libusbK v3.1.0.0 x64 (.sys 46 KB + .dll 98 KB)
│   │   ├── Drivers/
│   │   │   ├── DvbDeviceRegistry.cs       # VID/PID pre-filtered WinUSB + libusbK discovery (skips &MI_01)
│   │   │   ├── DvbTypes.cs                # IDvbDevice, DvbTelemetry, DeliverySystem
│   │   │   ├── EmbeddedFirmware.cs        # Shared embedded firmware resource loader
│   │   │   ├── Rtl28xx/
│   │   │   │   ├── Rtl2832Device.cs       # RTL2832U demod + SDR IQ + active-LOW Bias-T + backoff/retry
│   │   │   │   └── R82xxTuner.cs          # R820T/R820T2/R828D + Blog V4 triplexer & <28.8 MHz HF upconverter
│   │   │   ├── CxUsb/                     # MyGica T230/T230C/T230C2/PT362 (CxUsbDevice, Si2168Demod, Si2157Tuner)
│   │   │   ├── Af9035/                    # AF9035 / IT9135 (Af9035Device, Af9033Demod, Af9033Data, It913xTuner)
│   │   │   └── Tm6010/                    # Hauppauge HVR-900H / 21 tm6000 boards (Controller, IsochDemuxer, Xc3028)
│   │   ├── Analog/
│   │   │   ├── AnalogChannelPlan.cs       # 11 world analog TV standards (678 VHF/UHF presets + sound offsets)
│   │   │   ├── AnalogEngine.cs            # TM6010 HW color TV + RTL2832 rasterizer/TV audio + multi-tuner scan
│   │   │   └── DirectShowAnalogHelper.cs  # Pure COM ICreateDevEnum for EasyCAP/EM28xx/CX231xx/UVC
│   │   ├── Radio/
│   │   │   ├── RadioModels.cs             # SavedFmStation, SavedDabService, RadioStore, snapshots
│   │   │   ├── WinMmAudioOut.cs           # Native winmm.dll 48 kHz 16-bit stereo PCM (16-buffer ring)
│   │   │   ├── FmDemodulator.cs           # 960 kHz IQ -> 95 kHz FIR -> 192 kHz MPX -> 48 kHz Stereo PLL
│   │   │   ├── RdsDecoder.cs              # 57 kHz BPSK Manchester matched filter + strict CRC-10 FEC
│   │   │   ├── DabConstants.cs            # Band III 5A–13F table, Mode I params, freq de-interleaver
│   │   │   ├── DabOfdmEngine.cs           # 2.048 MS/s 2048-FFT, NULL sync, CP offset, hoisted buffers
│   │   │   ├── DabFicDecoder.cs           # PI_16/15/X depunct, 64-state Viterbi, CRC-16, FIG OE + UTF-8/EBU
│   │   │   ├── IsdbtOfdmEngine.cs         # Mode 3 ISDB-T 1-Seg 2048-FFT, GI detect, CFO, 2-frame TMCC lock
│   │   │   └── RadioEngine.cs             # 2-thread IQ pipeline, 256-pt FFT, 2.048 MS/s FM scan, Smart AGC
│   │   ├── Ts/
│   │   │   ├── MpegTsEngine.cs            # 376B carry, CRC-32, PAT/PMT/SDT, AC-3/E-AC-3 desc, long[8192] stats
│   │   │   └── LiveTsPipeStream.cs        # Zero-HTTP in-memory StreamMediaInput pipe to LibVLC
│   │   ├── Server/WinDvbEngine.cs         # Unified coordinator (TV + Radio + Analog + SPTS DVR + optional LAN)
│   │   └── Services/
│   │       ├── AppSettings.cs             # Locked atomic %APPDATA%\WinDvb\settings.json (.tmp cleaned in finally)
│   │       ├── TelemetryService.cs        # Append-only anonymous diagnostic queue, 4xx drop, scrub, dedup
│   │       └── UpdateService.cs           # GitHub allowlist, ZipSlip guard, transactional .update_stage/.bak rollback
│   ├── WinDvb.App/                        # Native WPF desktop studio (~8.0k LOC, net8.0-windows)
│   │   ├── App.xaml(.cs)                  # CLI modes: --self-test, --test-rtl-analog, --test-hvr900h, --install-driver
│   │   ├── Themes/DarkStudioTheme.xaml    # Modern RF Studio dark theme + custom dark ComboBox ControlTemplate
│   │   ├── MainWindow.xaml(.cs)           # Live TV, Scan, DVR, Signal, RF Lab, Settings, Ctrl+K Bar, ToastPill
│   │   ├── MainWindow.Analog.cs           # Ping-pong WriteableBitmap analog studio + DirectShow dshow://
│   │   ├── MainWindow.Radio.cs            # GPU ScaleTransform FFT spectrum, Click-to-Tune, DAB+, ISDB-T 1-Seg
│   │   ├── DriverInstallWindow.xaml(.cs)  # Built-in 1-click UAC USB Driver Installer UI
│   │   ├── UpdateDialogWindow.xaml(.cs)   # Auto-updater modal with per-attempt CTS + Cancel button
│   │   ├── OnboardingWindow.xaml(.cs)     # 4-step first-run setup wizard
│   │   └── Localization/Strings.cs        # 15 languages (161 keys/lang, 100% parity + Arabic RTL)
│   └── WinDvb.Installer/                  # Elevated single-file WPF installer (~1.1k LOC)
│       ├── WinDvb.Installer.csproj        # Embeds payload.zip transiently during publish (delete afterwards!)
│       ├── app.manifest                   # requireAdministrator + version 4.4.0.0
│       └── SetupWindow.xaml(.cs)          # Custom dir resolution, manifest tracking, temp-CWD self-delete
├── tools/telemetry-worker/
│   └── worker.js                          # Transparent Cloudflare Worker collector (0 secrets in repo)
└── docs/                                  # GitHub Pages site (index.html, banner.svg, icon.png, screenshots/)
```

> **Local-only / untracked note:** Never stage, read into commits, or bundle `hauppauge-sdr-tv-radio/` or any temporary `src/WinDvb.Installer/payload.zip`.

---

## 4. Hard Hardware & USB Driver Invariants (Do Not Break)

### 4.1 RTL-SDR Blog V4 Bias-T Safety (`GPIO0`)
- `GPIO0` controls the **4.5V DC Bias-T** on the RTL-SDR Blog V4. **NEVER** drive `GPIO0` HIGH.
- **Active-LOW sequence:** In `Rtl2832Device.EnsureBiasTeeOff()` and `SetGpioOutputBit(0, ...)`, assert **`GPO=0` FIRST** (glitch-free), configure **`GPD=0`**, **`GPOE=1`**. Never leave `GPIO0` floating in Hi-Z input mode (causes the red SMA LED / 4.5V rail to turn ON in TV mode).
- **Skip/clear legacy pins on Blog V4:** Do **not** drive generic DVB-T `GPIO3`/`GPIO6` pins on Blog V4 — explicitly clear any stale latched state.
- Re-assert `EnsureBiasTeeOff()` on `Open()`, `Tune()`, `EnterSdrModeCore()`, `ExitSdrModeToDvbtCore()`, and `Dispose()`.

### 4.2 RTL-SDR Blog V4 RF Path, Clock & HF Upconverter
- **Probing & Clock:** Probe `0x3A` **first** on Blog V4; re-read the 24C02 EEPROM *after* power-up to avoid cold-boot misidentification. Blog V4 uses a shared **`28.8 MHz` TCXO** (`XTAL_HIGH_CAP_0P`) — never run generic `16 MHz` R828D `xtalCheck()`.
- **VHF/UHF (`>= 28.8 MHz`):** Keep `GPIO5 = HIGH`.
- **HF Upconverter (`< 28.8 MHz`):** `R82xxTuner` switches `GPIO5 = LOW`, sets `reg 0x06 bit3 (0x08)` (`CABLE2_IN`), and adds a **`+28.8 MHz` LO offset**.
- **Notch & Input Selection:** Keep `airCable1In = 0x60` for `< 250 MHz` (FM/DAB) and `0x00` for `>= 250 MHz` (UHF). Keep notch filter `reg 0x17` bit 3 **OFF** inside FM (`85–112 MHz`) and DAB (`172–242 MHz`).
- **Unsupported Tuner Reporting:** Preserve explicit `NotSupportedException` messages naming `Elonics E4000`, `Fitipower FC0012`, `Fitipower FC0013`, and `FCI FC2580`.
- **Error Handling & Backoff:** In `Rtl2832Device`, keep `volatile _opened`, `_ioLock` in `Dispose()`, local `usb` capture, progressive backoff (`10/20/40/80 ms`) for transient `err=31`, immediate rethrow of `ObjectDisposedException` and permanent Win32 errors (`2, 5, 6, 22, 1167`), and `try/catch` around `finally { SetI2cGate(false); }`.

### 4.3 USB Transport & Multi-Tuner Lock Ordering
- **`WinUsbDevice.cs`:** Serialize pipe ops with `_ctrlLock`, deduplicate normalized paths (strip `#{guid}`), track `_activePipeIo`, abort before wait, and use single-shot `Interlocked.Exchange(ref _disposeStarted, 1)` in `Dispose()`.
- **`DvbDeviceRegistry.cs`:** Skip `&MI_01` IR interfaces in `DiscoverDevices()`.
- **`CxUsbDevice.cs` (DEADLOCK TRAP):** `CxUsbDevice.Dispose()` **MUST** call `Sleep()` / `PowerControl(false)` **BEFORE** locking `_cmdLock`. Reversing this order creates an AB-BA deadlock with `Si2168Demod._ioLock`.
- **`Si2168Demod.cs` / `Si2157Tuner.cs`:** Preserve `NoStreamIdFilter`, default `DvbCSymbolRate = 6_900_000`, and `Si2157` `0x40` ERR status check.
- **`Af9035Device.cs`:** Keep fast exit on 5-byte error frames and `_cmdLock` serialization.
- **`Tm6010` (`libusbK`):** TM6010 exposes a non-zero Isochronous endpoint in AltSetting 0 (Windows `winusb.sys` rejects it with `0xC000000D` / Code 10). Always use `libusbK`. Hold `Tm6010Controller.BusLock` when touching shared I2C/registers; keep ping-pong output buffers in `Tm6010IsochDemuxer`; keep the 1-byte firmware write fix in `Xc3028Tuner`.

### 4.4 RTL2832U Hardware Capability Boundary
- RTL2832U hardware demodulator is **DVB-T only** (NOT DVB-T2). Never promise DVB-T2 reception on RTL2832U. All non-DVB-T modes (FM, DAB+, ISDB-T 1-Seg, Analog Beta) run in software over SDR IQ mode (`EnterSdrMode`).

---

## 5. DSP, MPEG-TS & Engine Invariants

### 5.1 `MpegTsEngine.cs`
- Keep `_carry = new byte[376]` (`rem < _carry.Length`) with 2-byte sync check to handle arbitrary >64 KB USB reads without packet loss.
- Keep `long[8192]` PID counters (never `int`), `program_number == sid`, SDT `table_id` checked *before* length, `AudioEsDescriptors` preserved for AC-3 (`0x6A`) / E-AC-3 (`0x7A`), `TEI=1` collector abort, and metadata diff check before incrementing `_servicesVersion++`.

### 5.2 `WinDvbEngine.cs`
- Track `_tuneGen` and `_activeTunes` to drop stale callbacks cleanly.
- Keep adaptive telemetry polling: **`100 ms`** while unlocked for snappy UI lock feedback, **`850 ms`** once locked.
- **SPTS Live & DVR:** Allow DVB radio in SPTS, and **ALWAYS** guard `prog.VideoPid > 0` / `prog.AudioPid > 0` in both SPTS live and `StartRecording(int activeServiceId = 0)` so raw `PID 0x0000` is never leaked into the output stream. Stop recording safely on `IOException`.
- Keep `StopScan()` wait at `4000 ms`.

### 5.3 Radio, FM FFT, RDS, DAB+ & ISDB-T 1-Seg
- **Threading & Volume:** Keep USB reader (`ThreadPriority.Highest`, 64 KB reads) strictly decoupled from DSP/WinMM/I2C via bounded `Channel<byte[]>`. Always call `EnsureAudioOut()` (both `StartFm` and `StartTm6010Fm`) to preserve `_volume` and `_muted`. Under `_dspLock`, call `DrainIqChannel()` and `_audio?.Reset()` on `TuneFm` / `TuneDab`. Normalize TM6010 VU to `0..100`. Guard gain updates against transient `Win32Exception` (`err=31`).
- **FM Baseband & FFT Scanner:** FM IQ sample rate is **`960,000 Hz`** (`28.8 MHz / 30` exact integer ratio). Live spectrum uses a real **256-pt radix-2 FFT**. Fast band scan hops at **`2.048 MS/s`** aligned strictly to the 100 kHz grid (`startHz + 800_000L`, `hopStepHz = 1_600_000L`, `±800_000L` usable span, zero blind spots) with strict local peak detection and 8-char RDS PS dwell.
- **RDS (`RdsDecoder.cs`):** Require two consecutive 0-error blocks before lock, atomic 4-segment PS staging, and **reject 1-bit FEC on Block C/C'**.
- **DAB+ (`DabOfdmEngine.cs`, `DabFicDecoder.cs`):** FIC block = `2304` punctured soft bits (`21*96` `PI_16` + `3*92` `PI_15` + `12` tail `PI_X` → `3096` depunctured → `768` info + `6` tail). Keep NULL-dip `TimeSynced >= 6.5 dB`, frame-boundary deadlock shift (`Math.Max(1024, minPos - 1024)`), `OE` filter (`0x40` FIG 0, `0x08` FIG 1), hoisted Viterbi/FIC buffers, and `DecodeDabLabel()` supporting UTF-8 (`0x0F`), UCS-2 BE (`0x06`), strict UTF-8 auto-detect, and ETSI TS 101 756 EBU Latin.
- **ISDB-T 1-Seg (`IsdbtOfdmEngine.cs`):** Mode 3 at `2.031746 MS/s`, reject `"Unused"`/`"Reserved"` on both modulation and code rate strings, reset `TmccLocked` / `_lastSyncWord` / `_consecutiveValidTmcc` on unlock, and require `_consecutiveValidTmcc >= 2` (self-test uses 640 symbols with alternating `w0`/`w1`).

### 5.4 `AnalogEngine.cs`
- Wrap **ALL** entry points (`StartTm6010`, `StartRtlExperimental`, `StartRtlAudioOnly`, both `StartAnalogScan`, `Stop`, `Dispose`) in `_lifecycleLock`, using interruptible `50 ms` sleeps in `StartTm6010`.
- Keep the static 65 KB `IqMagLut` for fast envelope math, VSync tolerance + `ClearRowsFrom`, `_nrPrimed` temporal denoise guard, `4:1` decimating LPF in `RtlTvAudioDemodulator` (`960 kHz → 240 kHz → 48 kHz`), and strict `st.HSyncLock` in TM6010 analog scan.
- All 11 standards / 678 presets live in `AnalogChannelPlan.cs`; keep carrier/sound offset math verified by `AnalogEngine.RunSelfTest()`.

---

## 6. WPF UI, LibVLC Lifetime & Localization Rules

### 6.1 Native LibVLC Lifetime & Dekker Handshake (CRITICAL)
To prevent native LibVLC use-after-free crashes and `Play()`/`Stop()` races:
- Always use **`Interlocked.Exchange(ref _activeMedia, null)`** (and `ref _mediaPlayer` in `OnClosing()`) **before** checking `Volatile.Read(ref _activeProofReads)`.
- In `SchedulePlaybackProofTelemetry()`, re-check `Volatile.Read(ref _mediaPlayer)` and `Volatile.Read(ref _activeMedia)` **after** `Interlocked.Increment(ref _activeProofReads)`.
- In **all three** teardown paths — `ReleaseActivePlaybackResources()` (sync), `ReleaseActivePlaybackResourcesAsync()` (async zap), and `OnClosing()` — wait (bounded `250 ms`) until `_activeProofReads == 0` **before** disposing `media`/`input`/`mediaPlayer`/`libVlc`.
- `ReleaseActivePlaybackResources()` must wait synchronously (bounded `1200 ms`) for `mp.Stop()` so the next `Play()` never races a fire-and-forget `Stop()`.
- Unsubscribe stored `MediaPlayer` delegates and null `VlcVideoView.MediaPlayer` / `VlcAnalogView.MediaPlayer` in `OnClosing()`.

### 6.2 UI Performance, Controls & Theme
- **Analog Preview:** Ping-pong `_analogFrontBuf` / `_analogBackBuf` (check `bgra.Length < len`, guard `_isClosing`).
- **Radio Spectrum:** Reuse the GPU `ScaleTransform` bar pool; keep Click-to-Tune handlers clean and stop `_fmTuneDebounce` / `_toastTimer` on `OnClosing()`.
- **Airspace & Hotkeys:** Keep `Ctrl+K` Command Bar airspace-safe (overlay-friendly over LibVLC/HWND). Scope `Ctrl+F`, `G`, `Backspace`, `+/-`, `F`/`F11` strictly to their intended active tabs (never hijack text inputs or Radio/Analog typing).
- **Secondary Windows:** Keep per-attempt nullable `_cts` + `"Cancel"` button state in `UpdateDialogWindow.xaml.cs`; wrap `DriverInstallWindow.OnLoaded` in `try/catch` and only set `InstalledAny = true` when `proc.ExitCode == 0`.
- **Theme (`DarkStudioTheme.xaml`):** Dark RF Studio palette (`#0A0D13` bg, `#161D2B` cards, `#253045` borders, `#22D3EE` cyan, `#10B981` emerald, `#F59E0B` amber, `#F43F5E` rose). Never remove existing resource keys or the custom dark `ControlTemplate` on `ComboBox`.
- **Settings Re-entrancy:** Guard programmatic control updates with `_settingsInitializing` inside `try/finally`.

### 6.3 15-Language Localization (`Strings.cs`)
- Supported languages: `en, es, zh, hi, ar, pt, fr, de, ru, ja, ko, it, tr, pl, nl` (automatic Arabic RTL `FlowDirection`).
- **Rule:** Whenever you add, rename, or remove a UI string key, update **ALL 15 languages** in the same commit. `Localization.RunSelfTest()` fails the build verification if parity drops below 100% (`161/lang` in `v4.4.0`).

---

## 7. Installer, Updater, Security & Telemetry Rules

- **`UsbDriverInstaller.cs`:** Do **not** duplicate `SignCatalogFile` calls. Always delete ephemeral CNG private keys in `finally` (and self-test). Never delete pre-existing WinDvb certs in the store. Do **not** treat exit code `259` (`STILL_ACTIVE`) as success.
- **`UpdateService.cs`:** Enforce the GitHub host allowlist on **both** `DownloadAndApplyInPlaceAsync` and `DownloadAndRunInstallerAsync`. Keep ZipSlip path-traversal validation, UTF-8 with BOM PowerShell scripts (fixes non-ASCII usernames), and transactional `.update_stage` + `.bak` rollback with `-ErrorAction Stop` on every `Move-Item`/`Remove-Item`.
- **`SetupWindow.xaml.cs`:** Use `ResolveInstalledDir()` on install mode, append `\WinDvb` for non-empty custom dirs, allow `OnBack` from Page 4 (restoring `BtnAction.IsEnabled = true`), record `installed_files.txt` manifest, and launch `SpawnPendingSelfDelete()` with `WorkingDirectory = Path.GetTempPath()` (never lock the install dir).
- **`TelemetryService.cs` & `worker.js`:** Never embed secrets (GitHub tokens, API keys) anywhere in `src/`. Scrub Windows usernames (`C:\Users\<user>`); **never** log IP addresses, hostnames, screenshots, video frames, or audio clips. Catch `UnauthorizedAccessException`, use append-only `Enqueue()`, flush bounded `400 ms` on `Dispose()`, and drop permanent HTTP `4xx` poison pills. Whenever adding a new event type in `TelemetryService.cs`, also add it to `ALLOWED_TYPES` in [`tools/telemetry-worker/worker.js`](tools/telemetry-worker/worker.js).
- **`AppSettings.cs`:** Atomic write via temp file; always delete `.tmp` in `finally`.

---

## 8. Build, LibVLC Pruning, Testing & Release Playbook

### 8.1 Mandatory Build & `libvlc` Pruning Workflow
`VideoLAN.LibVLC.Windows 3.0.24` **omits `libdshow_plugin.dll`** and pulls in **1,067 unused files (~257 MB)** including `win-arm64`/`win-x86`. **Always** preserve `libdshow_plugin.dll` and prune against the prior release ZIP:

```powershell
# 0. Back up libdshow_plugin.dll (923,584 bytes) BEFORE deleting dist\app-win-x64
Copy-Item dist\app-win-x64\libvlc\win-x64\plugins\access\libdshow_plugin.dll "$env:TEMP\libdshow_plugin_bak.dll" -Force

# 1. Build entire solution — MUST be 0 Warning(s), 0 Error(s)
dotnet build WinDvb.sln -c Release --nologo

# 2. Publish standalone desktop app (self-contained win-x64, no PDBs)
if (Test-Path dist\app-win-x64) { Remove-Item dist\app-win-x64 -Recurse -Force }
dotnet publish src\WinDvb.App\WinDvb.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=false `
  -p:DebugType=none -p:DebugSymbols=false -o dist\app-win-x64 --nologo

# 3. Restore libdshow_plugin.dll
Copy-Item "$env:TEMP\libdshow_plugin_bak.dll" dist\app-win-x64\libvlc\win-x64\plugins\access\libdshow_plugin.dll -Force

# 4. Prune dist\app-win-x64\libvlc to match ONLY libvlc\* entries inside previous release ZIP (~187 files)
#    (Removes ~1,067 unused files -> keeps Portable ZIP ~81 MB and Setup EXE ~145 MB)

# 5. Zip dist\app-win-x64 -> dist\WinDvb-<ver>-win-x64.zip
# 6. Copy ZIP -> src\WinDvb.Installer\payload.zip, publish single-file installer:
dotnet publish src\WinDvb.Installer\WinDvb.Installer.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -p:DebugSymbols=false -o dist\installer-out --nologo
# 7. Move dist\installer-out\WinDvb-Setup-<ver>.exe -> dist\ AND DELETE src\WinDvb.Installer\payload.zip immediately!
```

### 8.2 Verification Gates (Run Before Every Release)
1. **Zero-warning build:** `dotnet build WinDvb.sln -c Release --nologo` → `0 Warning(s), 0 Error(s)`.
2. **Deterministic self-tests (`12/12`):** `WinDvb.exe --self-test` → `ExitCode=0`, all `12/12 [PASS]` (`MpegTsEngine`, `Af9035Device`, `Tm6010IsochDemuxer`, `DabFicDecoder`, `IsdbtOfdmEngine`, `UsbDriverInstaller`, `DirectShowAnalogHelper`, `UpdateService`, `Localization`, `TelemetryService`, `BuildScanPlan`, `AnalogEngine`).
3. **GUI smoke check:** Launch `dist\app-win-x64\WinDvb.exe` for 3 seconds → confirm process stays alive (`alive=True`) and TCP port `8765` is **NOT** listening (`port8765_listening=False`).
4. **Package size sanity check:** Portable ZIP must be `~80–86 MB` (NOT `>100 MB`!); Setup EXE must be `~144–152 MB`.
5. **Live hardware checks (when attached):**
   - `WinDvb.exe --test-rtl-analog` (confirms Blog V4 `BiasTeeSafelyOff == true`, red LED OFF, and clean SDR ↔ DVB-T round-trip).
   - `WinDvb.exe --test-hvr900h` (confirms TM6010 `libusbK` streaming + audio).
6. **GitHub Release verification:** Check `$LASTEXITCODE` on `gh release create`, then verify with `gh release view v<ver> -R virutas7/WinDvb --json tagName,isDraft,url,assets` (`isDraft: false`, both assets `state: "uploaded"`).

### 8.3 14-File Version Bump Checklist
When bumping versions (e.g., `4.4.0` → `4.4.1`), update all of these consistently plus `CHANGELOG.md`:
1. `src/WinDvb.Core/Server/WinDvbEngine.cs` (`CurrentVersion`)
2. `src/WinDvb.Core/Services/TelemetryService.cs` (default `appVersion`)
3. `src/WinDvb.Core/Usb/UsbDriverInstaller.cs` (`DriverVer`, 4-part `.0`)
4. `src/WinDvb.App/WinDvb.App.csproj` (`<Version>`)
5. `src/WinDvb.App/MainWindow.xaml` (`Title`, `TxtUpdateStatus`, About text)
6. `src/WinDvb.App/UpdateDialogWindow.xaml` (`TxtVersionJump`)
7. `src/WinDvb.Installer/WinDvb.Installer.csproj` (`<AssemblyName>`, `<Version>`)
8. `src/WinDvb.Installer/app.manifest` (`assemblyIdentity version`, 4-part `.0`)
9. `src/WinDvb.Installer/SetupWindow.xaml` (`Title`, `SideVersionBadge`)
10. `src/WinDvb.Installer/SetupWindow.xaml.cs` (`SetupVersion`)
11. `README.md` (download links, feature header, source-build note)
12. `docs/index.html` (`<title>`, OG/Twitter meta, nav badge, download buttons, footer)
13. `docs/banner.svg` (version badge)
14. `AGENTS.md` (header version)

---

## 9. Agent Workflow Rules & User Data Paths

- **Surgical, complete changes:** Never leave `// TODO`, stubs, or half-finished refactors. Keep `git status` clean — never commit scratch test scripts, `.ts` captures, `hauppauge-sdr-tv-radio/`, or `payload.zip`.
- **Empirical first:** Reproduce and verify with `--self-test`, targeted unit/self-test assertions, or real hardware logs instead of guessing register behavior.
- **Persistent user data paths** (never overwrite user files during testing):
  - `%APPDATA%\WinDvb\settings.json` (`FirstRunCompleted`)
  - `%APPDATA%\WinDvb\channels.json`
  - `%APPDATA%\WinDvb\radio_stations.json`
  - `%APPDATA%\WinDvb\install_meta.json` (written by installer, ingested once & deleted on first launch)
  - `%LOCALAPPDATA%\WinDvb\telemetry_queue.jsonl`

---

## 10. Open Roadmap Ideas for Experimentation

- **DAB+ Audio Playback (MSC):** Build MSC time de-interleaving, FireCode/Reed-Solomon superframe assembly, and HE-AAC+ decoding on top of `DabOfdmEngine` + `DabFicDecoder`.
- **Additional USB Tuners:** Live hardware testing & fixes for MyGica `T230`/`T230C2` (`Si2168`), Astrometa (`MN88473`/`CXD2837ER`), or Fitipower `FC0012`/`FC0013` tuners.
- **DVB-T EPG:** Parse EIT (`PID 0x12`) Now/Next and 7-day program schedules inside `MpegTsEngine.cs`.
- **RF Lab Extras:** Live scrolling waterfall spectrogram, RDS PI country/network database lookup, and AM / Airband (`118–137 MHz`) demodulation mode leveraging Blog V4 HF/VHF routing.
