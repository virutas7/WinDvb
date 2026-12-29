// Ported from Adri's local Hauppauge HVR-900H Studio (hauppauge-sdr-tv-radio)
// and Linux drivers/media/tuners/tuner-xc2028.c — GPL-2.0+/GPL-3.0.

using System.Text;

namespace WinDvb.Core.Drivers.Tm6010;

public struct Xc3028Status
{
    public ushort Lock;
    public ushort Snr;
    public int AfcHz;
    public ushort AdcEnv;
    public ushort HSyncFreq;
    public ushort FrameLines;
}

public sealed class Xc3028Tuner
{
    public const uint BASE = 1u << 0;
    public const uint F8MHZ = 1u << 1;
    public const uint MTS = 1u << 2;
    public const uint D2620 = 1u << 3;
    public const uint D2633 = 1u << 4;
    public const uint DTV6 = 1u << 5;
    public const uint QAM = 1u << 6;
    public const uint DTV7 = 1u << 7;
    public const uint DTV78 = 1u << 8;
    public const uint DTV8 = 1u << 9;
    public const uint FM = 1u << 10;
    public const uint INPUT1 = 1u << 11;
    public const uint LCD = 1u << 12;
    public const uint NOGD = 1u << 13;
    public const uint INIT1 = 1u << 14;
    public const uint ATSC = 1u << 16;
    public const uint INPUT2 = 1u << 28;
    public const uint SCODE = 1u << 29;
    public const uint HAS_IF = 1u << 30;

    public const uint BASE_TYPES = BASE | F8MHZ | MTS | FM | INPUT1 | INPUT2 | INIT1;
    public const uint DTV_TYPES = D2620 | D2633 | DTV6 | QAM | DTV7 | DTV78 | DTV8 | ATSC;
    public const uint STD_SPECIFIC_TYPES = MTS | FM | LCD | NOGD;
    public const uint SCODE_TYPES = SCODE | MTS;

    public const ulong V4L2_STD_PAL_B = 0x00000001UL;
    public const ulong V4L2_STD_PAL_B1 = 0x00000002UL;
    public const ulong V4L2_STD_PAL_G = 0x00000004UL;
    public const ulong V4L2_STD_PAL_I = 0x00000010UL;
    public const ulong V4L2_STD_PAL_D = 0x00000020UL;
    public const ulong V4L2_STD_PAL_D1 = 0x00000040UL;
    public const ulong V4L2_STD_PAL_K = 0x00000080UL;
    public const ulong V4L2_STD_PAL_M = 0x00000100UL;
    public const ulong V4L2_STD_PAL_Nc = 0x00000400UL;
    public const ulong V4L2_STD_NTSC_M = 0x00001000UL;
    public const ulong V4L2_STD_SECAM_L = 0x00400000UL;
    public const ulong V4L2_STD_PAL_BG = V4L2_STD_PAL_B | V4L2_STD_PAL_B1 | V4L2_STD_PAL_G;
    public const ulong V4L2_STD_PAL_DK = V4L2_STD_PAL_D | V4L2_STD_PAL_D1 | V4L2_STD_PAL_K;
    public const ulong V4L2_STD_AM = 1UL << 36;

    public const ushort XREG_FREQ_ERROR = 0x0001;
    public const ushort XREG_LOCK = 0x0002;
    public const ushort XREG_VERSION = 0x0004;
    public const ushort XREG_PRODUCT_ID = 0x0008;
    public const ushort XREG_HSYNC_FREQ = 0x0010;
    public const ushort XREG_FRAME_LINES = 0x0020;
    public const ushort XREG_SNR = 0x0040;
    public const ushort XREG_ADC_ENV = 0x0100;
    public const byte XREG_RF_FREQ = 0x02;

    private sealed class FirmwareImage
    {
        public uint Type;
        public ulong StdId;
        public ushort IntFreq;
        public byte[] Data = [];
    }

    private readonly Tm6010Controller _tm;
    private readonly Action<string> _log;
    private readonly List<FirmwareImage> _images = [];
    private const int MaxI2cLen = 64;

    public string FirmwareName { get; private set; } = "";
    public ushort FirmVersion { get; private set; }
    public ushort HwModel { get; private set; }
    public ushort HwVersion { get; private set; }
    public uint CurrentFreqHz { get; private set; }
    public bool IsActive { get; private set; }

    private uint _curFwType;
    private ulong _curFwStdReq;
    private ushort _curIntFreq;

    public Xc3028Tuner(Tm6010Controller tm, Action<string>? log = null)
    {
        _tm = tm;
        _log = log ?? (_ => { });
    }

    public bool LoadDefaultFirmware()
    {
        string userFwDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinDvb", "firmware");
        string[] fileCandidates = [Path.Combine(userFwDir, "xc3028L-v36.fw"), Path.Combine(userFwDir, "xc3028-v27.fw")];
        foreach (string path in fileCandidates)
        {
            if (File.Exists(path) && LoadFirmwareBytes(File.ReadAllBytes(path), Path.GetFileName(path)))
                return true;
        }

        byte[]? embedded = EmbeddedFirmware.TryLoad("xc3028L-v36.fw");
        if (embedded != null && LoadFirmwareBytes(embedded, "xc3028L-v36.fw"))
            return true;

        embedded = EmbeddedFirmware.TryLoad("xc3028-v27.fw");
        return embedded != null && LoadFirmwareBytes(embedded, "xc3028-v27.fw");
    }

    public bool LoadFirmwareBytes(byte[] raw, string name)
    {
        if (raw.Length < 36) return false;
        _images.Clear();
        string headerName = Encoding.ASCII.GetString(raw, 0, 32).TrimEnd('\0');
        FirmVersion = BitConverter.ToUInt16(raw, 32);
        ushort nArray = BitConverter.ToUInt16(raw, 34);
        FirmwareName = name;

        int p = 36;
        for (int n = 0; n < nArray && p < raw.Length; n++)
        {
            if (p + 16 > raw.Length) break;
            uint type = BitConverter.ToUInt32(raw, p); p += 4;
            ulong id = BitConverter.ToUInt64(raw, p); p += 8;
            ushort intFreq = 0;
            if ((type & HAS_IF) != 0)
            {
                if (p + 2 > raw.Length) break;
                intFreq = BitConverter.ToUInt16(raw, p); p += 2;
            }
            if (p + 4 > raw.Length) break;
            uint size = BitConverter.ToUInt32(raw, p); p += 4;
            if (size == 0 || p + (int)size > raw.Length) break;

            byte[] chunk = new byte[size];
            Buffer.BlockCopy(raw, p, chunk, 0, (int)size);
            p += (int)size;
            _images.Add(new FirmwareImage { Type = type, StdId = id, IntFreq = intFreq, Data = chunk });
        }

        _log($"[XC3028] Loaded {FirmwareName} ({headerName}, v{FirmVersion >> 8}.{FirmVersion & 0xFF}, {_images.Count} images)");
        return _images.Count > 0;
    }

    private static int PopCount64(ulong v)
    {
        int c = 0;
        while (v != 0) { v &= v - 1; c++; }
        return c;
    }

    private int SeekFirmware(uint type, ref ulong id)
    {
        if ((type & ~SCODE) == 0 && id == 0) id = V4L2_STD_PAL_BG;

        uint typeMask = 0;
        if ((type & BASE) != 0) typeMask = BASE_TYPES;
        else if ((type & SCODE) != 0) { type &= SCODE_TYPES; typeMask = SCODE_TYPES & ~HAS_IF; }
        else if ((type & DTV_TYPES) != 0) typeMask = DTV_TYPES;
        else if ((type & STD_SPECIFIC_TYPES) != 0) typeMask = STD_SPECIFIC_TYPES;

        type &= typeMask;
        if ((type & SCODE) == 0) typeMask = ~0u;

        for (int i = 0; i < _images.Count; i++)
        {
            if (type == (_images[i].Type & typeMask) && id == _images[i].StdId)
            {
                id = _images[i].StdId;
                return i;
            }
        }

        int bestIdx = -1, bestBits = 0;
        for (int i = 0; i < _images.Count; i++)
        {
            if (type != (_images[i].Type & typeMask)) continue;
            ulong match = id & _images[i].StdId;
            if (match == 0) continue;
            if ((id & match) == id) { id = _images[i].StdId; return i; }
            int bits = PopCount64(match);
            if (bits > bestBits) { bestBits = bits; bestIdx = i; }
        }
        if (bestIdx >= 0) { id = _images[bestIdx].StdId; return bestIdx; }
        return -1;
    }

    private bool UploadFirmwareImage(uint type, ref ulong id)
    {
        int idx = SeekFirmware(type, ref id);
        if (idx < 0) return false;
        byte[] data = _images[idx].Data;
        int p = 0, endp = data.Length;
        byte[] buf = new byte[MaxI2cLen];

        while (p < endp)
        {
            if (p + 2 > endp) return false;
            ushort size = BitConverter.ToUInt16(data, p);
            p += 2;
            if (size == 0xFFFF) return true;
            if (size == 0) { _tm.TunerResetCallback(0, 0); continue; }
            if (size >= 0xFF00) { if (size == 0xFF00) _tm.TunerResetCallback(1, 0); continue; }
            if ((size & 0x8000) != 0) { Thread.Sleep(size & 0x7FFF); continue; }
            if (p + size > endp) return false;

            buf[0] = data[p++];
            int rem = size - 1;
            if (rem == 0)
            {
                if (_tm.I2cWrite(Tm6010Controller.TUNER_ADDR_8BIT, buf, 0, 1) < 0)
                    return false;
            }
            while (rem > 0)
            {
                int chunk = Math.Min(rem, MaxI2cLen - 1);
                Buffer.BlockCopy(data, p, buf, 1, chunk);
                if (_tm.I2cWrite(Tm6010Controller.TUNER_ADDR_8BIT, buf, 0, chunk + 1) < 0)
                    return false;
                p += chunk;
                rem -= chunk;
            }
            _tm.TunerResetCallback(2, 0);
        }
        return true;
    }

    private bool UploadScode(uint type, ref ulong id, ushort intFreq, int scodeNr)
    {
        int pos = -1;
        if (intFreq == 0) pos = SeekFirmware(type, ref id);
        else
        {
            for (int i = 0; i < _images.Count; i++)
            {
                if (_images[i].IntFreq == intFreq && (_images[i].Type & HAS_IF) != 0)
                {
                    pos = i;
                    break;
                }
            }
        }
        if (pos < 0) return false;

        byte[] data = _images[pos].Data;
        int offset;
        if ((_images[pos].Type & HAS_IF) != 0)
        {
            if (data.Length != 12 * 16 || scodeNr >= 16) return false;
            offset = 12 * scodeNr;
        }
        else
        {
            if (data.Length != 14 * 16 || scodeNr >= 16) return false;
            offset = 14 * scodeNr + 2;
        }

        byte[] hdr = FirmVersion < 0x0202 ? [0x20, 0x00, 0x00, 0x00] : [0xA0, 0x00, 0x00, 0x00];
        if (_tm.I2cWrite(Tm6010Controller.TUNER_ADDR_8BIT, hdr, 0, 4) < 0) return false;
        if (_tm.I2cWrite(Tm6010Controller.TUNER_ADDR_8BIT, data, offset, 12) < 0) return false;
        return _tm.I2cWrite(Tm6010Controller.TUNER_ADDR_8BIT, [0x00, 0x8C], 0, 2) >= 0;
    }

    private bool CheckAndLoadFirmware(uint type, ulong std, ushort intFreq)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            bool baseSame = IsActive && (((BASE | type) & BASE_TYPES) == (_curFwType & BASE_TYPES));
            if (!baseSame)
            {
                _curFwType = 0; _curFwStdReq = 0; _curIntFreq = 0; IsActive = false;
                _tm.TunerResetCallback(0, 0);
                ulong std0 = 0;
                if (!UploadFirmwareImage(BASE | type, ref std0)) { Thread.Sleep(50); continue; }
                std0 = 0;
                if (!UploadFirmwareImage(BASE | INIT1 | type, ref std0))
                {
                    std0 = 0;
                    UploadFirmwareImage((BASE | INIT1 | type) & ~F8MHZ, ref std0);
                }
            }

            bool stdSame = baseSame && _curFwType == (BASE | type) && _curFwStdReq == std && _curIntFreq == intFreq;
            if (!stdSame)
            {
                ulong id = std;
                if (!UploadFirmwareImage(type, ref id))
                {
                    id = std;
                    if (!UploadFirmwareImage(type & ~F8MHZ, ref id)) { Thread.Sleep(50); continue; }
                }

                if ((type & FM) == 0)
                {
                    ulong scId = id;
                    if (!UploadScode(type | SCODE, ref scId, intFreq, 0) && (type & MTS) != 0)
                    {
                        ulong scIdFallback = id;
                        UploadScode((type & ~MTS) | SCODE, ref scIdFallback, intFreq, 0);
                    }
                }
            }

            if (_tm.I2cReadReg16(Tm6010Controller.TUNER_ADDR_8BIT, XREG_VERSION, out ushort ver) == 0 &&
                _tm.I2cReadReg16(Tm6010Controller.TUNER_ADDR_8BIT, XREG_PRODUCT_ID, out ushort model) == 0)
            {
                ushort readFwVer = (ushort)(((ver & 0xF0) << 4) | (ver & 0x0F));
                if ((model == 3028 || model == 2028) && readFwVer == FirmVersion)
                {
                    HwModel = model; HwVersion = ver;
                    _curFwType = BASE | type; _curFwStdReq = std; _curIntFreq = intFreq;
                    IsActive = true;
                    return true;
                }
            }
            Thread.Sleep(50);
        }
        return false;
    }

    private bool SetFreqRaw(uint freqHz, uint offsetHz, bool sendAnalogSoftReset, int settleMs = 100)
    {
        if (sendAnalogSoftReset)
            _tm.I2cWrite(Tm6010Controller.TUNER_ADDR_8BIT, [0x00, 0x00], 0, 2);

        const uint DIV = 15625;
        uint effFreq = freqHz > offsetHz ? freqHz - offsetHz : freqHz;
        uint div = (effFreq + DIV / 2) / DIV;

        byte[] cmd = FirmVersion < 0x0202
            ? [0x00, XREG_RF_FREQ, 0x00, 0x00]
            : [0x80, XREG_RF_FREQ, 0x00, 0x00];
        if (_tm.I2cWrite(Tm6010Controller.TUNER_ADDR_8BIT, cmd, 0, 4) < 0) return false;

        _tm.TunerResetCallback(1, 1);
        Thread.Sleep(10);

        byte[] divBuf = [(byte)(div >> 24), (byte)(div >> 16), (byte)(div >> 8), (byte)div];
        if (_tm.I2cWrite(Tm6010Controller.TUNER_ADDR_8BIT, divBuf, 0, 4) < 0) return false;
        if (settleMs > 0) Thread.Sleep(settleMs);
        CurrentFreqHz = freqHz;
        return true;
    }

    public bool TuneDvbT(uint freqHz, uint bandwidthHz = 8_000_000, uint customOffsetHz = 0, bool useD2620 = false)
    {
        uint type = useD2620 ? D2620 : D2633;
        uint offset = 2_750_000;
        if (bandwidthHz <= 6_000_000) { type |= DTV6 | QAM; offset = 1_750_000; }
        else if (bandwidthHz <= 7_000_000) { type |= DTV7 | F8MHZ; offset = 2_750_000; }
        else { type |= DTV8 | F8MHZ; offset = FirmVersion >= 0x0302 ? 2_900_000u : 2_750_000u; }
        if (customOffsetHz > 0) offset = customOffsetHz;

        ushort demodIf = 4560;
        if (FirmVersion < 0x0302) demodIf += 200;
        return CheckAndLoadFirmware(type, 0, demodIf) && SetFreqRaw(freqHz, offset, false, 100);
    }

    public bool TuneAnalogTv(uint freqHz, AnalogVideoStandard std, int settleMs = 100)
    {
        (ulong v4lStd, uint type) = std switch
        {
            AnalogVideoStandard.PAL_BG or AnalogVideoStandard.PAL_BG_AU or AnalogVideoStandard.PAL_BG_IT => (V4L2_STD_PAL_BG, F8MHZ),
            AnalogVideoStandard.PAL_I => (V4L2_STD_PAL_I, F8MHZ),
            AnalogVideoStandard.PAL_DK or AnalogVideoStandard.SECAM_DK => (V4L2_STD_PAL_DK, F8MHZ),
            AnalogVideoStandard.SECAM_L => (V4L2_STD_SECAM_L | V4L2_STD_AM, F8MHZ),
            AnalogVideoStandard.PAL_M => (V4L2_STD_PAL_M, 0u),
            AnalogVideoStandard.PAL_Nc => (V4L2_STD_PAL_Nc, 0u),
            _ => (V4L2_STD_NTSC_M, 0u) // NTSC_M, NTSC_J
        };
        return CheckAndLoadFirmware(type, v4lStd, 0) && SetFreqRaw(freqHz, 0, true, settleMs);
    }

    public bool TuneFmRadio(uint freqHz, bool useInput1 = false, int settleMs = 80)
    {
        uint type = FM | (useInput1 ? INPUT1 : 0u);
        bool alreadyFm = IsActive && (_curFwType & FM) != 0;
        if (!CheckAndLoadFirmware(type, 0, 0) && !CheckAndLoadFirmware(FM, 0, 0))
            return false;
        if (!alreadyFm && freqHz is < 65_000_000 or > 108_000_000)
            SetFreqRaw(92_900_000, 0, false, 45);
        return SetFreqRaw(freqHz, 0, false, settleMs);
    }

    public bool FastRetune(uint freqHz, int settleMs = 25) =>
        IsActive && SetFreqRaw(freqHz, 0, false, settleMs);

    public bool FastRetuneAnalog(uint freqHz, int settleMs = 40) =>
        IsActive && SetFreqRaw(freqHz, 0, true, settleMs);

    public Xc3028Status ReadStatus()
    {
        var st = new Xc3028Status();
        if (!IsActive) return st;
        if (_tm.I2cReadReg16(Tm6010Controller.TUNER_ADDR_8BIT, XREG_LOCK, out ushort v) == 0) st.Lock = v;
        if (_tm.I2cReadReg16(Tm6010Controller.TUNER_ADDR_8BIT, XREG_SNR, out v) == 0) st.Snr = (ushort)(v & 0x07);
        if (_tm.I2cReadReg16(Tm6010Controller.TUNER_ADDR_8BIT, XREG_FREQ_ERROR, out v) == 0) st.AfcHz = (short)v * 15625;
        if (_tm.I2cReadReg16(Tm6010Controller.TUNER_ADDR_8BIT, XREG_ADC_ENV, out v) == 0) st.AdcEnv = v;
        if (_tm.I2cReadReg16(Tm6010Controller.TUNER_ADDR_8BIT, XREG_HSYNC_FREQ, out v) == 0) st.HSyncFreq = v;
        if (_tm.I2cReadReg16(Tm6010Controller.TUNER_ADDR_8BIT, XREG_FRAME_LINES, out v) == 0) st.FrameLines = v;
        return st;
    }
}
