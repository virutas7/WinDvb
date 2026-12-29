using System.Text;
using WinDvb.Core.Usb;

namespace WinDvb.Core.Drivers.Rtl28xx;

/// <summary>
/// Native Windows WinUSB driver for Realtek RTL2832U / RTL2832P DVB-T dongles
/// (RTL-SDR Blog V4, RTL-SDR Blog V3, R820T/T2, R828D, E4000, FC0012, FC0013).
/// </summary>
public sealed class Rtl2832Device : IDvbDevice
{
    private const int CMD_WR_FLAG = 0x0010;
    private const int CMD_DEMOD_RD = 0x0000;
    private const int CMD_DEMOD_WR = 0x0010;
    private const int CMD_USB_RD = 0x0100;
    private const int CMD_USB_WR = 0x0110;
    private const int CMD_SYS_RD = 0x0200;
    private const int CMD_SYS_WR = 0x0210;
    private const int CMD_I2C_RD = 0x0300;
    private const int CMD_I2C_WR = 0x0310;
    private const int CMD_I2C_DA_RD = 0x0600;
    private const int CMD_I2C_DA_WR = 0x0610;

    private const int USB_SYSCTL_0 = 0x2000;
    private const int USB_EPA_CTL = 0x2148;
    private const int USB_EPA_MAXPKT = 0x2158;
    private const int USB_EPA_FIFO_CFG = 0x2160;

    private const int SYS_DEMOD_CTL = 0x3000;
    private const int SYS_GPIO_OUT_VAL = 0x3001;
    private const int SYS_GPIO_IN = 0x3002;
    private const int SYS_GPIO_OUT_EN = 0x3003;
    private const int SYS_GPIO_DIR = 0x3004;
    private const int SYS_DEMOD_CTL1 = 0x300B;

    private const long XTAL = 28_800_000L;

    private readonly WinUsbDeviceInfo _info;
    private readonly object _ioLock = new();
    private WinUsbDevice? _usb;
    private R82xxTuner? _tuner;
    private string _tunerName = "Unknown";
    private bool _i2cGateOpen;
    private volatile bool _opened;
    private bool _isBlogV4;
    private bool _inSdrMode;
    private int _sdrSampleRateHz;

    public bool IsInSdrMode => _inSdrMode;
    public int SdrSampleRateHz => _sdrSampleRateHz;

    public string DeviceName => _isBlogV4 ? "RTL-SDR Blog V4 (RTL2832U + R828D)" : _info.DisplayName;
    public string DebugInfo => $"RTL2832U {_tunerName}" + (_isBlogV4 ? " (Blog V4 28.8MHz)" : "") + $" [VID:0x{_info.VendorId:X4} PID:0x{_info.ProductId:X4}]";
    public bool IsRtlSdrBlogV4 => _isBlogV4;
    public bool IsExperimental => false;
    public bool BiasTeeSafelyOff { get; private set; }
    public DeliverySystem[] SupportedSystems => [DeliverySystem.DVBT];

    public Rtl2832Device(WinUsbDeviceInfo info)
    {
        _info = info;
        _isBlogV4 = info.IsRtlSdrBlogV4;
    }

    public static bool TryReadEepromStrings(WinUsbDevice usb, out string manuf, out string product, out string serial)
    {
        manuf = product = serial = "";
        for (int outer = 0; outer < 3; outer++)
        {
            try
            {
                if (outer > 0) Thread.Sleep(20);
                ControlTransferWithRetry(usb, 0x40, 0, 0x00A0, CMD_I2C_DA_WR, [0x00], 1);
                byte[] eep = new byte[128];
                byte[] b = new byte[1];
                for (int i = 0; i < eep.Length; i++)
                {
                    ControlTransferWithRetry(usb, 0xC0, 0, 0x00A0, CMD_I2C_DA_RD, b, 1);
                    eep[i] = b[0];
                }
                if (eep[0] != 0x28 || eep[1] != 0x32 || eep[10] != 0x03)
                    continue;
                int pos = 9;
                manuf = ParseUtf16(eep, ref pos);
                product = ParseUtf16(eep, ref pos);
                serial = ParseUtf16(eep, ref pos);
                return true;
            }
            catch
            {
                // Retry after short backoff on transient EP0 error
            }
        }
        return false;
    }

    private static void ControlTransferWithRetry(WinUsbDevice usb, byte rt, byte req, ushort val, ushort idx, byte[] buf, int len)
    {
        Exception? last = null;
        for (int a = 0; a < 3; a++)
        {
            try
            {
                int xfer = usb.ControlTransfer(rt, req, val, idx, buf, len);
                if (xfer != len) throw new IOException($"Short EEPROM transfer ({xfer}/{len})");
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                Thread.Sleep(5);
            }
        }
        throw last!;
    }

    private static string ParseUtf16(byte[] eep, ref int pos)
    {
        if (pos + 2 > eep.Length) return "";
        int len = eep[pos];
        if (eep[pos + 1] != 0x03 || len < 2 || pos + len > eep.Length) return "";
        string s = Encoding.Unicode.GetString(eep, pos + 2, len - 2).TrimEnd('\0');
        pos += len;
        return s;
    }

    public void Open()
    {
        if (_opened) return;
        _usb = WinUsbDevice.TryOpen(_info.DevicePath)
            ?? throw new IOException($"Failed to open WinUSB device: {_info.DevicePath}");
        try
        {
            PowerControl(true);
            EnsureBiasTeeOff();

            // Re-read 24C02 EEPROM AFTER powering up the chip so transient cold-boot EP0 glitches
            // cannot misidentify an RTL-SDR Blog V4 (28.8 MHz) as a generic R828D (16 MHz).
            if (_info.VendorId == 0x0BDA && _info.ProductId == 0x2838 && !_isBlogV4)
            {
                if (TryReadEepromStrings(_usb, out string eM, out string eP, out _))
                {
                    if (eM == "RTLSDRBlog" && eP == "Blog V4")
                    {
                        _isBlogV4 = true;
                        // Undo generic DVB-T GPIO3/GPIO6 output writes if PowerControl ran before V4 detection
                        WrRegMask(SYS_GPIO_OUT_VAL, 0x00, 0x08);
                        WrRegMask(SYS_GPIO_OUT_EN, 0x00, 0x48);
                        EnsureBiasTeeOff();
                    }
                }
            }

            // Detect tuner over RTL2832 I2C gate (with one cold-boot retry and chip ID reporting)
            SetI2cGate(true);
            try
            {
                bool found = TryProbeSupportedTuner();
                if (!found)
                {
                    try { SetI2cGate(false); } catch { }
                    Thread.Sleep(25);
                    SetI2cGate(true);
                    found = TryProbeSupportedTuner();
                }
                if (!found || _tuner == null)
                {
                    string? unsupported = ProbeUnsupportedTunerName();
                    if (unsupported != null)
                        throw new NotSupportedException($"Detected unsupported tuner ({unsupported}) behind RTL2832U I2C gate — currently only R820T/R820T2/R828D tuners are supported.");
                    throw new NotSupportedException("Unsupported or unresponsive tuner behind RTL2832U I2C gate.");
                }
            }
            finally { try { SetI2cGate(false); } catch { } }

            if (_isBlogV4)
                SetGpioOutputBit(5, true); // Disable HF upconverter switch for VHF/UHF

            InitDvbtDemod();
            _tuner.Init();
            EnsureBiasTeeOff();
            InitUsbStreaming();
            _usb.ConfigureBulkPipe(0x81, 500);
            _opened = true;
        }
        catch
        {
            _usb.Dispose();
            _usb = null;
            throw;
        }
    }

    private bool TryProbeSupportedTuner()
    {
        if (_isBlogV4)
        {
            if (ProbeI2cReg(0x3A, 0x00) == 0x69)
            {
                _tunerName = "R828D";
                _tuner = new R82xxTuner(this, 0x3A, true, 28_800_000L, true);
                return true;
            }
            if (ProbeI2cReg(0x1A, 0x00) == 0x69)
            {
                _tunerName = "R820T/R820T2";
                _tuner = new R82xxTuner(this, 0x1A, false, 28_800_000L, false);
                return true;
            }
            return false;
        }
        if (ProbeI2cReg(0x1A, 0x00) == 0x69)
        {
            _tunerName = "R820T/R820T2";
            _tuner = new R82xxTuner(this, 0x1A, false, 28_800_000L, false);
            return true;
        }
        if (ProbeI2cReg(0x3A, 0x00) == 0x69)
        {
            _tunerName = "R828D";
            _tuner = new R82xxTuner(this, 0x3A, true, 16_000_000L, false);
            return true;
        }
        return false;
    }

    private string? ProbeUnsupportedTunerName()
    {
        if (ProbeI2cReg(0x64, 0x02) == 0x40) return "Elonics E4000";
        if (ProbeI2cReg(0x63, 0x00) == 0xA1) return "Fitipower FC0012";
        if (ProbeI2cReg(0x63, 0x00) == 0xA3) return "Fitipower FC0013";
        if (ProbeI2cReg(0x56, 0x01) == 0x56) return "FCI FC2580";
        return null;
    }

    private int ProbeI2cReg(int addr7, int reg)
    {
        try
        {
            byte[] b = new byte[1];
            I2cRead(addr7, reg, b, 1);
            return b[0] & 0xFF;
        }
        catch { return -1; }
    }

    public void Tune(long frequencyHz, int bandwidthHz, DeliverySystem system)
    {
        lock (_ioLock)
        {
            if (!_opened || _tuner == null || _usb == null) throw new InvalidOperationException("Device not opened.");
            if (system != DeliverySystem.DVBT)
                throw new NotSupportedException("RTL2832U native demodulator supports DVB-T only.");

            if (_inSdrMode)
                ExitSdrModeToDvbtCore();

            int bwMhz = (int)((bandwidthHz + 500_000L) / 1_000_000L);
            // R828D PLL lock is marginal when the VCO is cold/warm: re-init the tuner and retry before giving up
            bool locked = false;
            for (int attempt = 0; attempt < 3 && !locked; attempt++)
            {
                if (attempt > 0)
                {
                    Thread.Sleep(40);
                    try { _tuner.Init(); } catch { }
                }
                locked = _tuner.Tune(frequencyHz, bwMhz);
            }
            if (!locked)
                throw new IOException($"Tuner PLL failed to lock at {frequencyHz / 1_000_000.0:F2} MHz.");

            SetDemodParams(_tuner.IfFrequencyHz, bandwidthHz);
            EnsureBiasTeeOff();
            _usb.ResetBulkPipe(0x81);
        }
    }

    public void SetBlogV4Options(int vgaCode, bool notchEnabled)
    {
        lock (_ioLock)
        {
            if (_tuner == null) return;
            _tuner.BlogV4VgaCode = vgaCode;
            _tuner.BlogV4NotchEnabled = notchEnabled;
            _tuner.ApplyBlogV4LiveOptions();
        }
    }

    public int ReadTsBulk(byte[] buffer, int length, out int win32Error)
    {
        var usb = _usb;
        if (usb == null || !_opened) { win32Error = -1; return -1; }
        return usb.ReadBulk(0x81, buffer, length, out win32Error);
    }

    public void ResetTsPipe()
    {
        var usb = _usb;
        if (usb != null && _opened) usb.ResetBulkPipe(0x81);
    }

    public void AbortTsPipe()
    {
        var usb = _usb;
        if (usb != null) usb.AbortPipe(0x81);
    }

    // =========================================================================
    // Native RTL2832U SDR / IQ Mode (for FM Radio + RDS and DAB / DAB+)
    // Exact baseband register sequence from rtl-sdr-blog/src/librtlsdr.c
    // =========================================================================
    private static readonly int[] SdrFirDefault =
    [
        -54, -36, -41, -40, -32, -14, 14, 53,
        101, 156, 215, 273, 327, 372, 404, 421
    ];

    public void EnterSdrMode(int sampleRateHz)
    {
        lock (_ioLock)
            EnterSdrModeCore(sampleRateHz);
    }

    private void EnterSdrModeCore(int sampleRateHz)
    {
        if (!_opened || _usb == null || _tuner == null)
            throw new InvalidOperationException("Device not opened.");

        EnsureBiasTeeOff();
        if (_isBlogV4)
            SetGpioOutputBit(5, true); // VHF/UHF RF path

        // Initialize USB bulk endpoint
        WrReg(USB_SYSCTL_0, 0x09);
        WrReg(USB_EPA_MAXPKT, [0x00, 0x02]);
        WrReg(USB_EPA_CTL, [0x10, 0x02]);

        // Power on demod for SDR baseband
        WrReg(SYS_DEMOD_CTL1, 0x22);
        WrReg(SYS_DEMOD_CTL, 0xe8);

        // Soft reset demod
        WrDemodRaw(0x01, 1, 0x14);
        WrDemodRaw(0x01, 1, 0x10);

        // Clear DDC shift & IF registers
        WrDemodRaw(0x15, 1, 0x00);
        for (int i = 0; i < 6; i++)
            WrDemodRaw(0x16 + i, 1, 0x00);

        // Load standard DAB/FM anti-aliasing FIR (20 bytes -> page 1, 0x1c..0x2f)
        WriteSdrFir(SdrFirDefault);

        // Enable SDR mode, disable DAGC
        WrDemodRaw(0x19, 0, 0x05);

        // Init FSM state-holding registers
        WrDemodRaw(0x93, 1, 0xf0);
        WrDemodRaw(0x94, 1, 0x0f);

        // Disable AGC & RF/IF AGC loops
        WrDemodRaw(0x11, 1, 0x00);
        WrDemodRaw(0x04, 1, 0x00);

        // Disable PID filter
        WrDemodRaw(0x61, 0, 0x60);

        // Default ADC_I / ADC_Q datapath
        WrDemodRaw(0x06, 0, 0x80);

        // Disable 4.096 MHz clock output on TP_CK0
        WrDemodRaw(0x0d, 0, 0x83);

        // R820T / R828D low-IF configuration
        WrDemodRaw(0xb1, 1, 0x1a); // Disable Zero-IF
        WrDemodRaw(0x08, 0, 0x4d); // Enable In-phase ADC input
        WrDemodRaw(0x15, 1, 0x01); // Enable spectrum inversion (high-side LO)

        _tuner.ResetSdrState();
        _tuner.Init();
        SetIfFreqSdr(3_570_000L);
        SetSampleRateSdr(sampleRateHz);
        EnsureBiasTeeOff();

        // Unstall USB EPA and flush bulk pipe
        WrReg(USB_EPA_CTL, [0x00, 0x00]);
        _usb.ResetBulkPipe(0x81);
        _inSdrMode = true;
    }

    public void ExitSdrModeToDvbt()
    {
        lock (_ioLock)
            ExitSdrModeToDvbtCore();
    }

    private void ExitSdrModeToDvbtCore()
    {
        if (!_opened || _usb == null || _tuner == null) return;
        _tuner.ResetSdrState();
        if (_isBlogV4)
            SetGpioOutputBit(5, true);
        InitDvbtDemod();
        _tuner.Init();
        EnsureBiasTeeOff();
        InitUsbStreaming();
        _usb.ResetBulkPipe(0x81);
        _inSdrMode = false;
    }

    private void WriteSdrFir(int[] coeffs)
    {
        byte[] fir = new byte[20];
        for (int i = 0; i < 8; i++)
            fir[i] = unchecked((byte)coeffs[i]);
        for (int i = 0; i < 8; i += 2)
        {
            int v0 = coeffs[8 + i];
            int v1 = coeffs[8 + i + 1];
            fir[8 + i * 3 / 2] = (byte)((v0 >> 4) & 0xFF);
            fir[8 + i * 3 / 2 + 1] = (byte)(((v0 << 4) & 0xF0) | ((v1 >> 8) & 0x0F));
            fir[8 + i * 3 / 2 + 2] = (byte)(v1 & 0xFF);
        }
        for (int i = 0; i < fir.Length; i++)
            WrDemodRaw(0x1c + i, 1, fir[i]);
    }

    public void SetIfFreqSdr(long ifFreqHz)
    {
        long ifFreq = -((ifFreqHz * 0x400000L) / XTAL);
        WrDemodRaw(0x19, 1, (int)((ifFreq >> 16) & 0x3F));
        WrDemodRaw(0x1a, 1, (int)((ifFreq >> 8) & 0xFF));
        WrDemodRaw(0x1b, 1, (int)(ifFreq & 0xFF));
    }

    public void SetSampleRateSdr(int sampleRateHz)
    {
        if (sampleRateHz <= 0)
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), "Sample rate must be positive.");
        ulong rsampRatio = ((ulong)XTAL * 0x400000UL) / (ulong)sampleRateHz;
        rsampRatio &= 0x0FFFFFFCUL;
        ushort hi = (ushort)(rsampRatio >> 16);
        ushort lo = (ushort)(rsampRatio & 0xFFFF);

        WrDemodRaw(0x9f, 1, [(byte)(hi >> 8), (byte)(hi & 0xFF)]);
        WrDemodRaw(0xa1, 1, [(byte)(lo >> 8), (byte)(lo & 0xFF)]);

        // Zero frequency correction (0 ppm default)
        WrDemodRaw(0x3e, 1, 0x00);
        WrDemodRaw(0x3f, 1, 0x00);

        // Soft reset demod
        WrDemodRaw(0x01, 1, 0x14);
        WrDemodRaw(0x01, 1, 0x10);
        _sdrSampleRateHz = sampleRateHz;
    }

    public bool TuneSdr(long freqHz, int bwHz, bool manualGain, int gainTenthsDb)
    {
        lock (_ioLock)
        {
            if (!_opened || _tuner == null || _usb == null)
                throw new InvalidOperationException("Device not opened.");
            if (!_inSdrMode)
                EnterSdrModeCore(bwHz > 1_000_000 ? 2_048_000 : 1_024_000);

            bool locked = _tuner.TuneSdr(freqHz, bwHz, manualGain, gainTenthsDb);
            SetIfFreqSdr(_tuner.IfFrequencyHz);
            return locked;
        }
    }

    public void SetSdrGain(bool manualGain, int gainTenthsDb)
    {
        lock (_ioLock)
        {
            if (!_opened || _tuner == null) return;
            _tuner.SetGainSdr(manualGain, gainTenthsDb);
        }
    }

    public void FlushSdrBuffer()
    {
        lock (_ioLock)
        {
            var usb = _usb;
            if (usb == null || !_opened) return;
            WrReg(USB_EPA_CTL, [0x10, 0x02]);
            WrReg(USB_EPA_CTL, [0x00, 0x00]);
            usb.ResetBulkPipe(0x81);
        }
    }

    public int ReadIqBulk(byte[] buffer, int length, out int win32Error)
    {
        var usb = _usb;
        if (usb == null || !_opened) { win32Error = -1; return -1; }
        return usb.ReadBulk(0x81, buffer, length, out win32Error);
    }

    internal void CtrlMsg(int value, int index, byte[] data, int length)
    {
        var usb = _usb;
        if (usb == null) throw new InvalidOperationException("USB handle closed.");
        byte rt = (index & CMD_WR_FLAG) != 0 ? (byte)0x40 : (byte)0xC0;
        Exception? last = null;
        for (int a = 0; a < 4; a++)
        {
            try
            {
                int xfer = usb.ControlTransfer(rt, 0, (ushort)value, (ushort)index, data, length);
                if (xfer != length) throw new IOException($"Short USB control transfer ({xfer}/{length})");
                return;
            }
            catch (ObjectDisposedException) { throw; }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 2 or 5 or 6 or 22 or 1167) { throw; }
            catch (Exception ex) { last = ex; Thread.Sleep(10 << a); }
        }
        throw last!;
    }

    private void WrReg(int reg, byte[] val) => CtrlMsg(reg, reg < 0x3000 ? CMD_USB_WR : CMD_SYS_WR, val, val.Length);
    private void WrReg(int reg, int b) => WrReg(reg, [(byte)b]);
    private int RdReg(int reg) { byte[] b = new byte[1]; CtrlMsg(reg, reg < 0x3000 ? CMD_USB_RD : CMD_SYS_RD, b, 1); return b[0] & 0xFF; }
    private void WrRegMask(int reg, int val, int mask)
    {
        if (mask != 0xFF) val = (RdReg(reg) & ~mask) | (val & mask);
        WrReg(reg, val);
    }

    private void WrDemodRaw(int reg, int page, byte[] val) => CtrlMsg((reg << 8) | 0x20, CMD_DEMOD_WR | page, val, val.Length);
    private void WrDemodRaw(int reg, int page, int val) => WrDemodRaw(reg, page, [(byte)val]);
    private void RdDemodRaw(int reg, int page, byte[] val) => CtrlMsg((reg << 8) | 0x20, CMD_DEMOD_RD | page, val, val.Length);
    private int RdDemodRaw(int reg, int page) { byte[] b = new byte[1]; RdDemodRaw(reg, page, b); return b[0] & 0xFF; }
    private void WrDemodMask(int reg, int page, int mask, int val) => WrDemodRaw(reg, page, (RdDemodRaw(reg, page) & ~mask) | (val & mask));

    internal void SetI2cGate(bool open)
    {
        CtrlMsg(0x0120, 0x0011, [open ? (byte)0x18 : (byte)0x10], 1);
        byte[] dummy = new byte[1];
        try { CtrlMsg(0x0120, 0x000A, dummy, 1); } catch { } // RTL2832U demod flush quirk
        _i2cGateOpen = open;
    }

    internal void I2cWrite(int addr7, int reg, byte[] data, int len)
    {
        Exception? last = null;
        for (int a = 0; a < 3; a++)
        {
            try
            {
                if (a > 0 && _i2cGateOpen)
                {
                    SetI2cGate(false);
                    Thread.Sleep(15);
                    SetI2cGate(true);
                }
                byte[] copy = new byte[len];
                Array.Copy(data, copy, len);
                CtrlMsg((reg << 8) | (addr7 << 1), CMD_I2C_WR, copy, len);
                return;
            }
            catch (ObjectDisposedException) { throw; }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 2 or 5 or 6 or 22 or 1167) { throw; }
            catch (Exception ex) { last = ex; Thread.Sleep(5); }
        }
        throw last!;
    }

    internal void I2cRead(int addr7, int reg, byte[] data, int len)
    {
        Exception? last = null;
        for (int a = 0; a < 3; a++)
        {
            try
            {
                if (a > 0 && _i2cGateOpen)
                {
                    SetI2cGate(false);
                    Thread.Sleep(15);
                    SetI2cGate(true);
                }
                CtrlMsg((reg << 8) | (addr7 << 1), CMD_I2C_RD, data, len);
                return;
            }
            catch (ObjectDisposedException) { throw; }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode is 2 or 5 or 6 or 22 or 1167) { throw; }
            catch (Exception ex) { last = ex; Thread.Sleep(5); }
        }
        throw last!;
    }

    private void EnsureBiasTeeOff()
    {
        // Drive GPO[0]=0 FIRST, then configure direction=output and enable output driver,
        // eliminating any microsecond high pulse on GPIO0 if it was previously latched HIGH.
        WrRegMask(SYS_GPIO_OUT_VAL, 0x00, 0x01); // GPIO0 = 0V LOW (Bias-T strictly OFF)
        WrRegMask(SYS_GPIO_DIR, 0x00, 0x01);     // GPIO0 = output
        WrRegMask(SYS_GPIO_OUT_EN, 0x01, 0x01);  // GPIO0 output enabled
        int gpo = RdReg(SYS_GPIO_OUT_VAL);
        int gpoe = RdReg(SYS_GPIO_OUT_EN);
        int gpd = RdReg(SYS_GPIO_DIR);
        // Note: on RTL2832U, SYS_GPIO_IN (GPI) does not mirror pins configured as outputs,
        // so verify output-driver registers directly: GPD[0]=0 (output), GPOE[0]=1 (enabled), GPO[0]=0 (0V LOW).
        BiasTeeSafelyOff = (gpo & 0x01) == 0 && (gpoe & 0x01) != 0 && (gpd & 0x01) == 0;
    }

    public string ReadGpioDiagnostics()
    {
        lock (_ioLock)
        {
            if (_usb == null) return "USB closed";
            int gpo = RdReg(SYS_GPIO_OUT_VAL);
            int gpi = RdReg(SYS_GPIO_IN);
            int gpoe = RdReg(SYS_GPIO_OUT_EN);
            int gpd = RdReg(SYS_GPIO_DIR);
            return $"GPO=0x{gpo:X2} GPI=0x{gpi:X2} GPOE=0x{gpoe:X2} GPD=0x{gpd:X2} BiasTeeSafelyOff={BiasTeeSafelyOff}";
        }
    }

    internal void SetGpioOutputBit(int gpio, bool high)
    {
        if (gpio == 0 && high) throw new InvalidOperationException("Safety interlock: refusing to enable GPIO0 Bias-T.");
        int mask = 1 << gpio;
        // Write output value BEFORE enabling direction/output driver to prevent glitches.
        WrRegMask(SYS_GPIO_OUT_VAL, high ? mask : 0x00, mask);
        WrRegMask(SYS_GPIO_DIR, 0x00, mask);
        WrRegMask(SYS_GPIO_OUT_EN, mask, mask);
    }

    private void PowerControl(bool on)
    {
        if (on)
        {
            if (!_isBlogV4)
                WrRegMask(SYS_GPIO_OUT_VAL, 0x08, 0x18);
            WrRegMask(SYS_DEMOD_CTL1, 0x00, 0x10);
            WrRegMask(SYS_DEMOD_CTL, 0x80, 0x80);
            WrRegMask(SYS_DEMOD_CTL, 0x20, 0x20);
            WrReg(USB_EPA_CTL, [0x00, 0x00]);
            WrRegMask(SYS_DEMOD_CTL, 0x48, 0x48);
            if (!_isBlogV4)
            {
                WrRegMask(SYS_GPIO_DIR, 0x00, 0x40);
                WrRegMask(SYS_GPIO_OUT_EN, 0x48, 0x48);
            }
            else
            {
                // Clear any stale latched GPIO3/GPIO6 output state left by previous runs/drivers
                WrRegMask(SYS_GPIO_OUT_VAL, 0x00, 0x08);
                WrRegMask(SYS_GPIO_OUT_EN, 0x00, 0x48);
                EnsureBiasTeeOff();
            }
            Thread.Sleep(25);
        }
        else
        {
            if (!_isBlogV4)
                WrRegMask(SYS_GPIO_OUT_VAL, 0x10, 0x10);
            WrRegMask(SYS_DEMOD_CTL, 0x00, 0x80);
            WrReg(USB_EPA_CTL, [0x10, 0x02]);
            WrRegMask(SYS_DEMOD_CTL, 0x00, 0x48);
            EnsureBiasTeeOff();
        }
    }

    private void InitUsbStreaming()
    {
        WrReg(USB_SYSCTL_0, RdReg(USB_SYSCTL_0) | 0x09);
        WrReg(USB_EPA_MAXPKT, [0x00, 0x02, 0x00, 0x00]);
        WrReg(USB_EPA_FIFO_CFG, [0x14, 0x00, 0x00, 0x00]);
        WrReg(USB_EPA_CTL, [0x10, 0x02]);
        WrReg(USB_EPA_CTL, [0x00, 0x00]);
    }

    private readonly record struct RegDef(int Page, int Addr, int Msb, int Lsb);

    private static readonly RegDef DVBT_SOFT_RST = new(1, 0x01, 2, 2);
    private static readonly RegDef DVBT_RSD_BER_FAIL_VAL = new(1, 0x8f, 15, 0);
    private static readonly RegDef DVBT_EN_BK_TRK = new(1, 0xa6, 7, 7);
    private static readonly RegDef DVBT_AD_EN_REG = new(0, 0x08, 7, 7);
    private static readonly RegDef DVBT_AD_EN_REG1 = new(0, 0x08, 6, 6);
    private static readonly RegDef DVBT_EN_BBIN = new(1, 0xb1, 0, 0);
    private static readonly RegDef DVBT_PSET_IFFREQ = new(1, 0x19, 21, 0);
    private static readonly RegDef DVBT_SPEC_INV = new(1, 0x15, 0, 0);
    private static readonly RegDef DVBT_RSAMP_RATIO = new(1, 0x9f, 27, 2);
    private static readonly RegDef DVBT_CFREQ_OFF_RATIO = new(1, 0x9d, 23, 4);
    private static readonly RegDef DVBT_FSM_STAGE = new(3, 0x51, 6, 3);
    private static readonly RegDef DVBT_GI_IDX = new(3, 0x51, 1, 0);
    private static readonly RegDef DVBT_FFT_MODE_IDX = new(3, 0x51, 2, 2);
    private static readonly RegDef DVBT_DAGC_VAL = new(3, 0x05, 7, 0);
    private static readonly RegDef DVBT_IF_AGC_VAL = new(3, 0x59, 13, 0);

    private void WrBit(RegDef r, long val)
    {
        int len = (r.Msb >> 3) + 1;
        byte[] reading = new byte[len], writing = new byte[len];
        long mask = (1L << (r.Msb - r.Lsb + 1)) - 1;
        RdDemodRaw(r.Addr, r.Page, reading);
        long tmp = 0;
        for (int i = 0; i < len; i++) tmp |= ((long)reading[i]) << ((len - 1 - i) * 8);
        tmp = (tmp & ~(mask << r.Lsb)) | ((val & mask) << r.Lsb);
        for (int i = 0; i < len; i++) writing[i] = (byte)((tmp >> ((len - 1 - i) * 8)) & 0xFF);
        WrDemodRaw(r.Addr, r.Page, writing);
    }

    private long RdBit(RegDef r)
    {
        int len = (r.Msb >> 3) + 1;
        byte[] reading = new byte[len];
        long mask = (1L << (r.Msb - r.Lsb + 1)) - 1;
        RdDemodRaw(r.Addr, r.Page, reading);
        long tmp = 0;
        for (int i = 0; i < len; i++) tmp |= ((long)reading[i]) << ((len - 1 - i) * 8);
        return (tmp >> r.Lsb) & mask;
    }

    private static readonly byte[][] BwParams =
    [
        [0xf5,0xff,0x15,0x38,0x5d,0x6d,0x52,0x07,0xfa,0x2f,0x53,0xf5,0x3f,0xca,0x0b,0x91,0xea,0x30,0x63,0xb2,0x13,0xda,0x0b,0xc4,0x18,0x7e,0x16,0x66,0x08,0x67,0x19,0xe0],
        [0xe7,0xcc,0xb5,0xba,0xe8,0x2f,0x67,0x61,0x00,0xaf,0x86,0xf2,0xbf,0x59,0x04,0x11,0xb6,0x33,0xa4,0x30,0x15,0x10,0x0a,0x42,0x18,0xf8,0x17,0xd9,0x07,0x22,0x19,0x10],
        [0x09,0xf6,0xd2,0xa7,0x9a,0xc9,0x27,0x77,0x06,0xbf,0xec,0xf4,0x4f,0x0b,0xfc,0x01,0x63,0x35,0x54,0xa7,0x16,0x66,0x08,0xb4,0x19,0x6e,0x19,0x65,0x05,0xc8,0x19,0xe0]
    ];

    private static readonly double[][] SnrConstDb =
    [
        [50.895, 50.895, 50.895, 50.895],
        [51.663, 51.663, 51.956, 52.330],
        [52.249, 52.249, 52.384, 52.596]
    ];

    private void InitDvbtDemod()
    {
        RdDemodRaw(0x00, 0);
        WrBit(DVBT_SOFT_RST, 1);

        // Unset SDR mode
        WrDemodRaw(0x61, 0, 0xe0);
        WrDemodRaw(0x19, 0, 0x20);
        WrDemodRaw(0x17, 0, [0x11, 0x10]);
        WrDemodRaw(0x92, 1, [0x00, 0x0f, 0xff]);
        WrDemodRaw(0x3e, 1, [0x40, 0x00]);
        WrDemodRaw(0x15, 1, [0x06, 0x3f, 0xce, 0xcc]);

        WrBit(DVBT_SOFT_RST, 0);

        // Initial demod regs + R820T/R828D tuner settings
        (RegDef r, long v)[] init =
        [
            (DVBT_AD_EN_REG, 1), (DVBT_AD_EN_REG1, 1), (DVBT_RSD_BER_FAIL_VAL, 0x2800),
            (new(1,0x95,7,0), 0x10), (new(1,0x96,7,0), 0x20), (new(1,0x97,7,0), 0x20), (new(1,0x98,7,0), 0x40),
            (new(1,0x99,7,0), 0x22), (new(1,0x9a,7,0), 0x32), (new(1,0x9b,7,0), 0x37), (new(1,0x9c,7,0), 0x39),
            (DVBT_EN_BK_TRK, 0), (new(1,0x61,4,4), 0), (new(0,0x09,6,0), 0x2a), (new(0,0x0a,2,0), 6),
            (new(0,0x21,3,3), 0), (new(1,0x7d,3,0), 8), (new(1,0x7d,7,4), 8),
            (new(2,0x92,7,0), 4), (new(2,0x93,7,0), 0xb0), (new(2,0xa7,7,0), 0x78), (new(2,0xa9,7,0), 0x28),
            (new(2,0xaa,7,0), 0x59), (new(2,0xab,7,0), 0x83), (new(2,0xac,7,0), 0xd4), (new(2,0xb0,7,0), 0x65),
            (new(2,0xb1,7,0), 0x43), (new(1,0x64,3,1), 1), (new(1,0x64,6,4), 4), (new(1,0x65,2,0), 7),
            (new(2,0xad,9,4), 0xa), (new(0,0x0d,7,7), 1), (new(1,0x7c,4,4), 0),
            (new(1,0x7d,3,0), 9), (new(1,0x7d,7,4), 9), (new(0,0x06,7,7), 0), (new(0,0x07,7,6), 0),
            (new(1,0x6f,2,0), 4), (new(1,0x70,5,3), 7), (new(1,0x72,3,0), 6), (new(1,0x75,2,0), 5), (new(1,0x76,7,6), 1),
            // TUNER_INIT_R820T / R828D
            (new(1,0x12,7,0), 0x39), (new(1,0x02,0,0), 0), (new(1,0x03,7,0), 0x40), (new(1,0xc7,5,1), 0x16),
            (new(1,0x04,4,1), 8), (new(1,0x05,7,7), 1), (new(1,0xc8,4,0), 0x18), (new(1,0x06,5,0), 0x35),
            (new(1,0xc9,5,0), 0x21), (new(1,0xca,5,0), 0x21), (new(1,0xcb,7,0), 0), (new(1,0x07,7,0), 0x40),
            (new(1,0xcd,7,0), 0x10), (new(1,0xce,7,0), 0x10), (new(1,0x08,7,0), 0x80), (new(1,0x09,7,0), 0x7f),
            (new(1,0x0a,7,0), 0x80), (new(1,0x0b,7,0), 0x7f), (new(0,0x0e,1,1), 0), (new(0,0x0e,0,0), 0),
            (new(0,0x11,15,0), 0xe9f4), (DVBT_SPEC_INV, 1)
        ];
        foreach (var (r, v) in init) WrBit(r, v);

        WrBit(DVBT_SOFT_RST, 1);
        WrBit(DVBT_SOFT_RST, 0);
    }

    private void SetDemodParams(long ifFreqHz, int bandwidthHz)
    {
        ulong psetIf = ((ulong)(ifFreqHz % XTAL) * 0x400000UL) / (ulong)XTAL;
        WrBit(DVBT_EN_BBIN, ifFreqHz == 0 ? 1 : 0);
        WrBit(DVBT_PSET_IFFREQ, (-(long)psetIf) & 0x3FFFFFL);

        (int idx, ulong bwMode) = bandwidthHz switch
        {
            6_000_000 => (0, 48_000_000UL),
            7_000_000 => (1, 56_000_000UL),
            8_000_000 => (2, 64_000_000UL),
            _ => throw new ArgumentException($"Unsupported bandwidth {bandwidthHz} Hz")
        };

        for (int j = 0; j < BwParams[idx].Length; j++) WrDemodRaw(0x1c + j, 1, BwParams[idx][j]);

        ulong resamp = ((ulong)XTAL * 7UL * 0x400000UL / bwMode) & 0x3FFFFFFUL;
        WrBit(DVBT_RSAMP_RATIO, (long)resamp);
        long cfreq = (-(long)((bwMode << 20) / ((ulong)XTAL * 7UL))) & 0xFFFFFL;
        WrBit(DVBT_CFREQ_OFF_RATIO, cfreq);

        WrDemodMask(0x61, 0, 0xC0, 0xC0); // disable HW PID filter
        WrBit(DVBT_SOFT_RST, 1);
        WrBit(DVBT_SOFT_RST, 0);
    }

    public DvbTelemetry ReadTelemetry()
    {
        lock (_ioLock)
        {
            var t = new DvbTelemetry();
            if (!_opened || _tuner == null) return t;

            t.PllLocked = _tuner.ReadPllLockLive();
            t.FsmStage = (int)RdBit(DVBT_FSM_STAGE);
            t.HasSignal = t.FsmStage >= 10;
            t.HasCarrier = t.FsmStage >= 10;
            t.HasViterbi = t.FsmStage >= 10;
            t.HasSync = t.FsmStage == 11;
            t.HasLock = t.FsmStage == 11;
            t.DagcVal = (int)RdBit(DVBT_DAGC_VAL);
            t.IfAgcVal = (int)RdBit(DVBT_IF_AGC_VAL);
            t.RfStrengthPct = t.FsmStage >= 10 ? (100 * ((~t.DagcVal) & 0xFF)) / 255 : 0;

            byte[] berBuf = new byte[2];
            RdDemodRaw(0x4e, 3, berBuf);
            t.Ber = (berBuf[0] << 8) | berBuf[1];

            int cReg = RdDemodRaw(0x3c, 3);
            int constel = (cReg >> 2) & 0x03;
            int hier = (cReg >> 4) & 0x07;
            t.Constellation = constel switch { 0 => "QPSK", 1 => "16QAM", 2 => "64QAM", _ => "—" };
            t.FftMode = RdBit(DVBT_FFT_MODE_IDX) == 0 ? "2K" : "8K";
            t.GuardInterval = RdBit(DVBT_GI_IDX) switch { 0 => "1/32", 1 => "1/16", 2 => "1/8", _ => "1/4" };
            int hpCr = (RdDemodRaw(0x3d, 3) >> 3) & 0x07;
            t.CodeRate = hpCr switch { 0 => "1/2", 1 => "2/3", 2 => "3/4", 3 => "5/6", 4 => "7/8", _ => "—" };

            byte[] evmBuf = new byte[2];
            RdDemodRaw(0x0c, 4, evmBuf);
            int evm = (evmBuf[0] << 8) | evmBuf[1];
            if (evm > 0 && constel < 3 && hier < 4)
                t.SnrDb = Math.Max(0, SnrConstDb[constel][hier] - 10.0 * Math.Log10(evm));

            return t;
        }
    }

    public void Dispose()
    {
        lock (_ioLock)
        {
            if (_opened)
            {
                try { _tuner?.Standby(); } catch { }
                try { EnsureBiasTeeOff(); } catch { }
                try { PowerControl(false); } catch { }
                try { EnsureBiasTeeOff(); } catch { }
                _opened = false;
            }
            _usb?.Dispose();
            _usb = null;
        }
    }
}
