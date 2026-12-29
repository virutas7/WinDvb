// Ported from Adri's local Hauppauge HVR-900H Studio (hauppauge-sdr-tv-radio)
// and Linux drivers/media/usb/tm6000/tm6000-core.c — GPL-2.0+/GPL-3.0.

using System.Text;
using WinDvb.Core.Usb;

namespace WinDvb.Core.Drivers.Tm6010;

public enum AnalogVideoStandard
{
    PAL_BG,
    PAL_I,
    PAL_DK,
    PAL_M,
    PAL_Nc,
    SECAM_L,
    SECAM_DK,
    NTSC_M,
    NTSC_J,
    PAL_BG_AU,
    PAL_BG_IT
}

public enum AnalogInputSource
{
    TV_Tuner = 0,
    Composite = 1,
    SVideo = 2
}

public enum AudioMuxSource
{
    SIF1 = 0,
    ADC1 = 1,
    ADC2 = 2
}

public struct Tm6010AnalogStatus
{
    public byte Status1;
    public byte Status2;
    public byte Status3;
    public byte AgcAgain;
    public byte AgcDgain;
    public byte ChromaMag;
    public byte Noise;
    public bool HSyncLock => (Status1 & 0x01) != 0;
    public bool VSyncLock => (Status1 & 0x02) != 0;
    public bool ColorLock => (Status1 & 0x04) != 0;
    public bool SignalPresent => HSyncLock && VSyncLock;
}

public sealed class Tm6010Controller
{
    public const byte USB_DIR_OUT = 0x00;
    public const byte USB_DIR_IN = 0x80;
    public const byte USB_TYPE_VENDOR = 0x40;
    public const byte USB_RECIP_DEVICE = 0x00;

    public const byte REQ_03_SET_GET_MCU_PIN = 3;
    public const byte REQ_04_EN_DISABLE_MCU_INT = 4;
    public const byte REQ_07_SET_GET_AVREG = 7;
    public const byte REQ_08_SET_GET_AVREG_BIT = 8;
    public const byte REQ_16_SET_GET_I2C_WR1_RDN = 16;
    public const byte REQ_35_AFTEK_TUNER_READ = 35;
    public const byte REQ_40_GET_VERSION = 40;
    public const byte REQ_50_SET_START = 50;
    public const byte REQ_51_SET_STOP = 51;

    // Hauppauge HVR-900H (TM6010) GPIOs
    public const ushort GPIO_CLK = 0x0101;
    public const ushort GPIO_IR = 0x0102;
    public const ushort GPIO_DEMOD_RESET = 0x0103;
    public const ushort GPIO_TUNER_RESET = 0x0104;
    public const ushort GPIO_TUNER_ON = 0x0105;
    public const ushort GPIO_DEMOD_ON = 0x0106;
    public const ushort GPIO_DVB_LED = 0x0107;
    public const ushort GPIO_POWER_LED = 0x0301;

    // I2C 8-bit addresses
    public const byte TUNER_ADDR_8BIT = 0xC2; // 7-bit 0x61 (XC3028L)
    public const byte DEMOD_ADDR_8BIT = 0x1E; // 7-bit 0x0F (ZL10353)
    public const byte EEPROM_ADDR_8BIT = 0xA0;

    public LibUsbKDevice Usb { get; }
    public uint ChipVersion { get; private set; }
    public bool IsTm6010 { get; private set; }
    public byte[] Eeprom { get; private set; } = [];
    public bool IsDigitalMode { get; private set; }
    public bool IsRadioMode { get; private set; }
    public AnalogVideoStandard CurrentStandard { get; private set; } = AnalogVideoStandard.PAL_BG;
    public int VideoWidth => 720;
    public int VideoHeight => CurrentStandard is AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J or AnalogVideoStandard.PAL_M ? 480 : 576;

    private readonly Action<string> _log;

    public Tm6010Controller(LibUsbKDevice usb, Action<string>? log = null)
    {
        Usb = usb;
        _log = log ?? (_ => { });
    }

    private readonly object _busLock = new();
    public object BusLock => _busLock;

    public int SetReg(byte req, ushort val, ushort idx)
    {
        lock (_busLock)
            return Usb.ControlTransfer(USB_DIR_OUT | USB_TYPE_VENDOR | USB_RECIP_DEVICE, req, val, idx, null, 0);
    }

    public int GetReg(byte req, ushort val, ushort idx)
    {
        lock (_busLock)
        {
            byte[] buf = new byte[1];
            int rc = Usb.ControlTransfer(USB_DIR_IN | USB_TYPE_VENDOR | USB_RECIP_DEVICE, req, val, idx, buf, 1);
            return rc < 0 ? rc : buf[0];
        }
    }

    public int SetRegMask(byte req, ushort val, byte newVal, byte mask)
    {
        lock (_busLock)
        {
            int cur = GetReg(req, val, 0);
            if (cur < 0) return cur;
            byte merged = (byte)((cur & ~mask) | (newVal & mask));
            return merged == (byte)cur ? 0 : SetReg(req, val, merged);
        }
    }

    public uint GetReg32(byte req, ushort val, ushort idx)
    {
        lock (_busLock)
        {
            byte[] buf = new byte[4];
            int rc = Usb.ControlTransfer(USB_DIR_IN | USB_TYPE_VENDOR | USB_RECIP_DEVICE, req, val, idx, buf, 4);
            return rc < 0 ? 0u : (uint)(buf[3] | (buf[2] << 8) | (buf[1] << 16) | (buf[0] << 24));
        }
    }

    public int I2cReset(int delayMs)
    {
        lock (_busLock)
        {
            int rc = SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_CLK, 0);
            if (rc < 0) return rc;
            Thread.Sleep(delayMs);
            rc = SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_CLK, 1);
            Thread.Sleep(delayMs);
            return rc;
        }
    }

    public void I2cFlush()
    {
        lock (_busLock)
        {
            SetReg(REQ_50_SET_START, 0, 0);
            SetReg(REQ_51_SET_STOP, 0, 0);
        }
    }

    public int I2cWrite(byte addr8, byte[] data, int offset, int length)
    {
        if (length < 1) return -1;
        lock (_busLock)
        {
            byte reg = data[offset];
            int payLen = length - 1;
            byte[] pay = new byte[payLen];
            if (payLen > 0) Array.Copy(data, offset + 1, pay, 0, payLen);

            int rc = Usb.ControlTransfer(
                USB_DIR_OUT | USB_TYPE_VENDOR | USB_RECIP_DEVICE,
                REQ_16_SET_GET_I2C_WR1_RDN,
                (ushort)(addr8 | (reg << 8)),
                0, pay, payLen);

            int sleepMs = Math.Max(1, ((payLen * 250) + 1200) / 1000);
            Thread.Sleep(sleepMs);
            return rc;
        }
    }

    public int I2cWriteReg8(byte addr8, byte reg, byte val) => I2cWrite(addr8, [reg, val], 0, 2);

    public int I2cReadReg8(byte addr8, byte reg)
    {
        lock (_busLock)
        {
            // Linux tm6000-i2c.c workaround for ZL10353 even-register read quirk
            if (addr8 == DEMOD_ADDR_8BIT && (reg % 2 == 0))
            {
                byte[] b = new byte[2];
                byte r = (byte)(reg - 1);
                int rc = Usb.ControlTransfer(
                    USB_DIR_IN | USB_TYPE_VENDOR | USB_RECIP_DEVICE,
                    REQ_16_SET_GET_I2C_WR1_RDN,
                    (ushort)(addr8 | (r << 8)), 0, b, 2);
                return rc < 0 ? rc : b[1];
            }
            else
            {
                byte[] b = new byte[1];
                int rc = Usb.ControlTransfer(
                    USB_DIR_IN | USB_TYPE_VENDOR | USB_RECIP_DEVICE,
                    REQ_16_SET_GET_I2C_WR1_RDN,
                    (ushort)(addr8 | (reg << 8)), 0, b, 1);
                return rc < 0 ? rc : b[0];
            }
        }
    }

    public int I2cReadReg16(byte addr8, ushort reg, out ushort value)
    {
        value = 0;
        lock (_busLock)
        {
            byte[] ureg = [(byte)(reg & 0xFF)];
            int rc = Usb.ControlTransfer(
                USB_DIR_OUT | USB_TYPE_VENDOR | USB_RECIP_DEVICE,
                REQ_16_SET_GET_I2C_WR1_RDN,
                (ushort)(addr8 | (reg & 0xFF00)), 0, ureg, 1);
            if (rc < 0) return rc;
            Thread.Sleep(2);

            byte[] ibuf = new byte[2];
            rc = Usb.ControlTransfer(
                USB_DIR_IN | USB_TYPE_VENDOR | USB_RECIP_DEVICE,
                REQ_35_AFTEK_TUNER_READ, reg, 0, ibuf, 2);
            if (rc < 0) return rc;

            if (addr8 == TUNER_ADDR_8BIT) I2cFlush();
            value = (ushort)((ibuf[0] << 8) | ibuf[1]);
            return 0;
        }
    }

    public void TunerResetCallback(int cmd, int arg)
    {
        if (cmd == 0)
        {
            if (arg == 0)
            {
                SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_TUNER_RESET, 0x01); Thread.Sleep(60);
                SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_TUNER_RESET, 0x00); Thread.Sleep(75);
                SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_TUNER_RESET, 0x01); Thread.Sleep(60);
            }
            else if (arg == 1)
            {
                SetReg(REQ_04_EN_DISABLE_MCU_INT, 0x02, 0x01); Thread.Sleep(10);
            }
            else if (arg == 2)
            {
                I2cReset(100);
            }
        }
        else if (cmd == 1)
        {
            SetReg(REQ_04_EN_DISABLE_MCU_INT, 0x02, (ushort)arg); Thread.Sleep(10);
            I2cReset(10);
        }
        else if (cmd == 2)
        {
            I2cFlush();
        }
    }

    public bool Initialize()
    {
        Usb.SetAltSetting(Usb.IsocInEndpoint != null ? Usb.IsocInEndpoint.AltSetting : (byte)1);

        ChipVersion = GetReg32(REQ_40_GET_VERSION, 0, 0);
        if (ChipVersion == 0)
        {
            _log("[TM6010] ChipVersion=0, resetting USB device...");
            Usb.ResetDevice();
            Thread.Sleep(600);
            if (Usb.IsocInEndpoint != null) Usb.SetAltSetting(Usb.IsocInEndpoint.AltSetting);
            ChipVersion = GetReg32(REQ_40_GET_VERSION, 0, 0);
        }
        IsTm6010 = (ChipVersion & 0xFF) == 0xF4;

        byte[,] initTab =
        {
            { 0x07, 0xC0, 0x00 }, { 0x07, 0xC4, 0xA0 }, { 0x07, 0xC6, 0x40 },
            { 0x07, 0xCA, 0x31 }, { 0x07, 0xCC, 0xE1 }, { 0x07, 0xE0, 0x03 },
            { 0x07, 0xFE, 0x7F },
            { 0x08, 0xE2, 0xF0 }, { 0x08, 0xE3, 0xF4 }, { 0x08, 0xE4, 0xF8 },
            { 0x08, 0xE6, 0x00 }, { 0x08, 0xEA, 0xF2 }, { 0x08, 0xEB, 0xF0 },
            { 0x08, 0xEC, 0xC2 }, { 0x08, 0xF0, 0x60 }, { 0x08, 0xF1, 0xFC },
            { 0x07, 0x3F, 0x01 },
            { 0x07, 0x00, 0x00 }, { 0x07, 0x01, 0x07 }, { 0x07, 0x02, 0x5F },
            { 0x07, 0x03, 0x00 }, { 0x07, 0x05, 0x64 }, { 0x07, 0x07, 0x01 },
            { 0x07, 0x08, 0x82 }, { 0x07, 0x09, 0x36 }, { 0x07, 0x0A, 0x50 },
            { 0x07, 0x0C, 0x6A }, { 0x07, 0x11, 0xC9 }, { 0x07, 0x12, 0x07 },
            { 0x07, 0x13, 0x3B }, { 0x07, 0x14, 0x47 }, { 0x07, 0x15, 0x6F },
            { 0x07, 0x17, 0xCD }, { 0x07, 0x18, 0x1E }, { 0x07, 0x19, 0x8B },
            { 0x07, 0x1A, 0xA2 }, { 0x07, 0x1B, 0xE9 }, { 0x07, 0x1C, 0x1C },
            { 0x07, 0x1D, 0xCC }, { 0x07, 0x1E, 0xCC }, { 0x07, 0x1F, 0xCD },
            { 0x07, 0x20, 0x3C }, { 0x07, 0x21, 0x3C }, { 0x07, 0x2D, 0x48 },
            { 0x07, 0x2E, 0x88 }, { 0x07, 0x30, 0x22 }, { 0x07, 0x31, 0x61 },
            { 0x07, 0x32, 0x74 }, { 0x07, 0x33, 0x1C }, { 0x07, 0x34, 0x74 },
            { 0x07, 0x35, 0x1C }, { 0x07, 0x36, 0x7A }, { 0x07, 0x37, 0x26 },
            { 0x07, 0x38, 0x40 }, { 0x07, 0x39, 0x0A }, { 0x07, 0x42, 0x55 },
            { 0x07, 0x51, 0x11 }, { 0x07, 0x55, 0x01 }, { 0x07, 0x57, 0x02 },
            { 0x07, 0x58, 0x35 }, { 0x07, 0x59, 0xA0 }, { 0x07, 0x80, 0x15 },
            { 0x07, 0x82, 0x42 }, { 0x07, 0xC1, 0xD0 }, { 0x07, 0xC3, 0x88 },
            { 0x07, 0x3F, 0x00 },
            { 0x05, 0x18, 0x00 },
            { 0x07, 0xDC, 0xAA }, { 0x07, 0xDD, 0x30 }, { 0x07, 0xDE, 0x20 },
            { 0x07, 0xDF, 0xD0 }, { 0x04, 0x02, 0x00 }, { 0x07, 0xD8, 0x0F },
            { 0x07, 0xE5, 0xFE }, { 0x07, 0xDA, 0xFF }
        };

        for (int i = 0; i < initTab.GetLength(0); i++)
        {
            if (SetReg(initTab[i, 0], initTab[i, 1], initTab[i, 2]) < 0)
                return false;
        }
        Thread.Sleep(5);

        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_TUNER_ON, 0x01); Thread.Sleep(15);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_DEMOD_ON, 0x00); Thread.Sleep(15);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_DEMOD_RESET, 0x00); Thread.Sleep(50);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_DEMOD_RESET, 0x01); Thread.Sleep(15);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_DEMOD_ON, 0x01); Thread.Sleep(15);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_IR, 0x01); Thread.Sleep(15);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_POWER_LED, 0x00); Thread.Sleep(15);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_DVB_LED, 0x01); Thread.Sleep(15);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_DEMOD_ON, 0x00); Thread.Sleep(15);

        for (int i = 0; i < 2; i++)
        {
            SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_TUNER_RESET, 0x00); Thread.Sleep(10);
            SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_TUNER_RESET, 0x01);
        }
        Thread.Sleep(50);
        return true;
    }

    public string ReadEepromSummary()
    {
        Eeprom = new byte[128];
        var sb = new StringBuilder();
        for (int i = 0; i < Eeprom.Length; i++)
        {
            int v = I2cReadReg8(EEPROM_ADDR_8BIT, (byte)i);
            if (v < 0) break;
            Eeprom[i] = (byte)v;
            if (v is >= 32 and <= 126) sb.Append((char)v);
        }
        return sb.ToString();
    }

    public void InitDigitalMode()
    {
        IsDigitalMode = true;
        IsRadioMode = false;
        SetRegMask(REQ_07_SET_GET_AVREG, 0xCC, 0x00, 0x60);
        SetRegMask(REQ_07_SET_GET_AVREG, 0xC0, 0x40, 0x40);
        SetReg(REQ_07_SET_GET_AVREG, 0xFE, 0x28);
        SetReg(REQ_08_SET_GET_AVREG_BIT, 0xE2, 0xFC);
        SetReg(REQ_08_SET_GET_AVREG_BIT, 0xE6, 0xFF);
        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_DVB_LED, 0x00);
    }

    public void InitAnalogMode(AnalogVideoStandard std, AnalogInputSource input, bool radioMode = false, AudioMuxSource amux = AudioMuxSource.SIF1)
    {
        IsDigitalMode = false;
        IsRadioMode = radioMode;
        CurrentStandard = std;

        SetRegMask(REQ_07_SET_GET_AVREG, 0xCC, 0x00, 0x60);
        SetRegMask(REQ_07_SET_GET_AVREG, 0xC0, 0x00, 0x40);
        Usb.SetAltSetting(0);
        Thread.Sleep(20);
        if (Usb.IsocInEndpoint != null) Usb.SetAltSetting(Usb.IsocInEndpoint.AltSetting);

        byte active = 0x40;
        if (!radioMode) active |= 0x20;
        SetRegMask(REQ_07_SET_GET_AVREG, 0xCC, active, 0x60);
        SetRegMask(REQ_07_SET_GET_AVREG, 0xCC, 0x01, 0x03);
        Thread.Sleep(20);

        SetStandard(std, input, radioMode, amux);
        SetReg(REQ_07_SET_GET_AVREG, 0xCC, (byte)(radioMode ? 0xC1 : 0xE1));
        SetVbi();
        SetAudioBitrate48k();
        if (radioMode && amux == AudioMuxSource.SIF1)
        {
            SetRegMask(0x08, 0xF0, 0x03, 0x0F);
            SetRegMask(0x07, 0x07, 0x30, 0xF0);
            SetVolume(8, AudioMuxSource.SIF1);
        }
        else
        {
            SetVolume(amux is AudioMuxSource.ADC1 or AudioMuxSource.ADC2 ? 15 : 0, amux);
        }

        SetReg(REQ_03_SET_GET_MCU_PIN, GPIO_DVB_LED, 0x01);
    }

    public void SetStandard(AnalogVideoStandard std, AnalogInputSource input, bool radioMode, AudioMuxSource amux)
    {
        CurrentStandard = std;
        byte reg07Fe = 0x8A;
        byte reg08F1 = 0xFC;
        byte reg08E2 = 0xF0;
        byte reg08E6 = 0x0F;

        if (input == AnalogInputSource.Composite)
        {
            SetReg(0x08, 0xE3, 0xF4); SetReg(0x08, 0xEA, 0xF1); SetReg(0x08, 0xEB, 0xE0);
            SetReg(0x08, 0xEC, 0xC2); SetReg(0x08, 0xED, 0xE8);
            reg07Fe |= 0x01;
        }
        else if (input == AnalogInputSource.SVideo)
        {
            SetReg(0x08, 0xE3, 0xFC); SetReg(0x08, 0xE4, 0xF8);
            reg08E6 = 0x00;
            SetReg(0x08, 0xEA, 0xF2); SetReg(0x08, 0xEB, 0xF0);
            SetReg(0x08, 0xEC, 0xC2); SetReg(0x08, 0xED, 0xE0);
        }
        else
        {
            SetReg(0x08, 0xE3, 0xF8); SetReg(0x08, 0xEA, 0xF1); SetReg(0x08, 0xEB, 0xF0);
            SetReg(0x08, 0xEC, 0xC2); SetReg(0x08, 0xED, 0xE8);
            reg07Fe |= 0x01;
        }

        byte[,] stdRegs = GetStdRegs(std, input == AnalogInputSource.SVideo);
        for (int i = 0; i < stdRegs.GetLength(0); i++)
            SetReg(0x07, stdRegs[i, 0], stdRegs[i, 1]);

        if (amux == AudioMuxSource.ADC1)
        {
            SetReg(0x08, 0xE4, 0xF8);
            SetRegMask(0x08, 0xF0, 0x00, 0x0F);
            SetRegMask(0x07, 0x07, 0x10, 0xF0);
        }
        else if (amux == AudioMuxSource.ADC2)
        {
            SetReg(0x08, 0xE4, 0xF8);
            SetRegMask(0x08, 0xF0, 0x08, 0x0F);
            SetRegMask(0x07, 0x07, 0x10, 0xF0);
        }
        else
        {
            reg08E2 |= 0x02;
            reg08E6 = 0x08;
            reg07Fe |= 0x40;
            reg08F1 |= 0x02;
            SetReg(0x08, 0xE4, 0xF3);
            SetRegMask(0x08, 0xF0, (byte)(radioMode ? 0x03 : 0x02), 0x0F);
            SetRegMask(0x07, 0x07, 0x30, 0xF0);
        }

        SetReg(0x08, 0xE2, reg08E2);
        SetReg(0x08, 0xE6, reg08E6);
        SetReg(0x08, 0xF1, reg08F1);
        SetReg(0x07, 0xFE, reg07Fe);

        if (amux == AudioMuxSource.SIF1) SetAudioStd(std, radioMode);
        Thread.Sleep(40);
    }

    private static byte[,] GetStdRegs(AnalogVideoStandard std, bool svideo) => std switch
    {
        AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J => new byte[,]
        {
            {0x3F, 0x01}, {0x00, (byte)(svideo ? 0x01 : 0x00)}, {0x01, 0x0F}, {0x02, 0x5F},
            {0x03, (byte)(svideo ? 0x03 : 0x00)}, {0x07, (byte)(svideo ? 0x30 : 0x31)},
            {0x18, 0x1E}, {0x19, 0x8B}, {0x1A, 0xA2}, {0x1B, 0xE9},
            {0x1C, 0x1C}, {0x1D, 0xCC}, {0x1E, 0xCC}, {0x1F, 0xCD},
            {0x2E, 0x88}, {0x30, 0x22}, {0x31, 0x61}, {0x33, 0x1C}, {0x35, 0x1C},
            {0x82, 0x42}, {0x83, 0x6F}, {0x04, 0xDD}, {0x0D, 0xFF}, {0x3F, 0x00}
        },
        AnalogVideoStandard.SECAM_L => new byte[,]
        {
            {0x3F, 0x01}, {0x00, (byte)(svideo ? 0x39 : 0x38)}, {0x01, 0x0E}, {0x02, 0x5F},
            {0x03, (byte)(svideo ? 0x03 : 0x02)}, {0x07, 0x31},
            {0x18, 0x24}, {0x19, 0x92}, {0x1A, 0xE8}, {0x1B, 0xED},
            {0x1C, 0x1C}, {0x1D, 0xCC}, {0x1E, 0xCC}, {0x1F, 0xCD},
            {0x2E, 0x8C}, {0x30, 0x2C}, {0x31, 0xC1}, {0x33, 0x2C}, {0x35, 0x18},
            {0x82, 0x42}, {0x83, 0xFF}, {0x0D, 0xFF}, {0x3F, 0x00}
        },
        AnalogVideoStandard.PAL_M => new byte[,]
        {
            {0x3F, 0x01}, {0x00, (byte)(svideo ? 0x05 : 0x04)}, {0x01, 0x0E}, {0x02, 0x5F},
            {0x03, (byte)(svideo ? 0x04 : 0x00)}, {0x07, 0x31},
            {0x18, 0x1E}, {0x19, 0x83}, {0x1A, 0x0A}, {0x1B, 0xE0},
            {0x1C, 0x1C}, {0x1D, 0xCC}, {0x1E, 0xCC}, {0x1F, 0xCD},
            {0x2E, 0x88}, {0x30, 0x20}, {0x31, 0x61}, {0x33, 0x0C}, {0x35, 0x1C},
            {0x82, 0x52}, {0x83, 0x6F}, {0x04, 0xDC}, {0x0D, 0xFF}, {0x3F, 0x00}
        },
        _ => new byte[,]
        {
            {0x3F, 0x01}, {0x00, (byte)(svideo ? 0x33 : 0x32)}, {0x01, 0x0E}, {0x02, 0x7F},
            {0x03, (byte)(svideo ? 0x04 : 0x02)}, {0x07, (byte)(svideo ? 0x30 : 0x31)},
            {0x18, 0x25}, {0x19, 0xD5}, {0x1A, 0x63}, {0x1B, 0x50},
            {0x1C, 0x1C}, {0x1D, 0xCC}, {0x1E, 0xCC}, {0x1F, 0xCD},
            {0x2E, 0x8C}, {0x30, 0x2C}, {0x31, 0xC1}, {0x33, 0x1C}, {0x35, 0x1C},
            {0x82, 0x52}, {0x83, 0x6F}, {0x04, 0xDE}, {0x0D, 0xFF}, {0x3F, 0x00}
        }
    };

    private void SetAudioStd(AnalogVideoStandard std, bool radioMode)
    {
        if (radioMode)
        {
            SetReg(0x08, 0x01, 0x00); SetReg(0x08, 0x02, 0x04); SetReg(0x08, 0x03, 0x00);
            SetReg(0x08, 0x04, 0x80); SetReg(0x08, 0x05, 0x0C); SetReg(0x08, 0x06, 0x03);
            SetReg(0x08, 0x07, 0x08); SetReg(0x08, 0x08, 0x08); SetReg(0x08, 0x09, 0x18);
            SetReg(0x08, 0x0A, 0x91); SetReg(0x08, 0x0C, 0x0A); SetReg(0x08, 0x0D, 0x40);
            SetReg(0x08, 0x10, 0x00); SetReg(0x08, 0x11, 0x00); SetReg(0x08, 0x1E, 0x13);
            SetReg(0x08, 0x01, 0x80); SetReg(0x08, 0xF1, 0xFE); SetReg(0x07, 0xFE, 0xFF);
            return;
        }

        byte areg05 = std switch
        {
            AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J or AnalogVideoStandard.PAL_M or AnalogVideoStandard.PAL_Nc => 0x23,
            AnalogVideoStandard.SECAM_L => 0x01,
            AnalogVideoStandard.PAL_DK or AnalogVideoStandard.SECAM_DK => 0x09,
            _ => 0x11
        };

        SetReg(0x08, 0x01, 0x00); SetReg(0x08, 0x02, 0x04); SetReg(0x08, 0x03, 0x00);
        SetReg(0x08, 0x04, 0xA0); SetReg(0x08, 0x05, areg05); SetReg(0x08, 0x06, 0x02);
        SetReg(0x08, 0x07, 0x00); SetReg(0x08, 0x08, 0x00); SetReg(0x08, 0x09, 0x08);
        SetReg(0x08, 0x0A, 0x91); SetReg(0x08, 0x0B, 0x20); SetReg(0x08, 0x0C, 0x12);
        SetReg(0x08, 0x0D, 0x20); SetReg(0x08, 0x0E, 0xF0); SetReg(0x08, 0x0F, 0x80);
        SetReg(0x08, 0x10, 0xC0); SetReg(0x08, 0x11, 0x80); SetReg(0x08, 0x12, 0x12);
        SetReg(0x08, 0x13, 0xFE); SetReg(0x08, 0x14, 0x20); SetReg(0x08, 0x15, 0x14);
        SetReg(0x08, 0x16, 0xFE); SetReg(0x08, 0x17, 0x01); SetReg(0x08, 0x18, 0xA0);
        SetReg(0x08, 0x19, 0x32); SetReg(0x08, 0x1A, 0x64); SetReg(0x08, 0x1B, 0x20);
        SetReg(0x08, 0x1C, 0x00); SetReg(0x08, 0x1D, 0x00); SetReg(0x08, 0x1E, 0x13);
        SetReg(0x08, 0x1F, 0x00); SetReg(0x08, 0x20, 0x00); SetReg(0x08, 0x01, 0x80);
        SetReg(0x08, 0x07, 0x00); SetReg(0x08, 0x08, 0x00); SetReg(0x08, 0x0A, 0x91);
    }

    public void ConfigureFmSifAudio(bool stereo = true, int gainVol = 8)
    {
        SetRegMask(REQ_07_SET_GET_AVREG, 0xCC, 0x61, 0x63);
        SetReg(0x08, 0xE2, 0xF2); SetReg(0x08, 0xE6, 0x08); SetReg(0x08, 0xE4, 0xF3);
        SetReg(0x08, 0xF0, 0x63); SetRegMask(0x07, 0x07, 0x30, 0xF0);
        SetReg(0x08, 0xF1, 0xFE); SetReg(0x07, 0xFE, 0xFF);

        byte v = (byte)(gainVol & 0x0F);
        SetReg(0x08, 0x01, 0x00); SetReg(0x08, 0x02, 0x04); SetReg(0x08, 0x03, 0x00);
        SetReg(0x08, 0x04, 0xA0); SetReg(0x08, 0x05, 0x0C); SetReg(0x08, 0x06, (byte)(stereo ? 0x03 : 0x00));
        SetReg(0x08, 0x07, v); SetReg(0x08, 0x08, v); SetReg(0x08, 0x09, 0x18);
        SetReg(0x08, 0x0A, 0x91); SetReg(0x08, 0x0C, 0x0A); SetReg(0x08, 0x0D, 0x40);
        SetReg(0x08, 0x10, 0x00); SetReg(0x08, 0x11, 0x00); SetReg(0x08, 0x1E, 0x13);
        SetReg(0x08, 0x01, 0x80);
        Thread.Sleep(25);
        SetRegMask(REQ_07_SET_GET_AVREG, 0xCC, 0x41, 0x63);
    }

    public void RetriggerTvAudio(AnalogVideoStandard std)
    {
        // Hardware PAL-B/G 5.5 MHz A2 FM SIF demodulator with -14 dB headroom (zero clipping)
        byte r05 = std switch
        {
            AnalogVideoStandard.PAL_DK or AnalogVideoStandard.SECAM_DK => 0x09, // 6.5 MHz FM
            AnalogVideoStandard.SECAM_L => 0x0A, // 6.5 MHz AM
            AnalogVideoStandard.PAL_I => 0x07, // 6.0 MHz FM
            AnalogVideoStandard.NTSC_M or AnalogVideoStandard.NTSC_J or AnalogVideoStandard.PAL_M or AnalogVideoStandard.PAL_Nc => 0x23, // 4.5 MHz FM
            _ => 0x05 // PAL-B/G 5.5 MHz FM
        };
        SetReg(0x08, 0x01, 0x00);
        SetReg(0x08, 0xF0, 0x62);
        SetReg(0x08, 0x04, 0xA0);
        SetReg(0x08, 0x05, r05);
        SetReg(0x08, 0x06, 0x00); // Clean Mono (prevents stereo subcarrier clipping on weak RF)
        SetReg(0x08, 0x10, 0x00);
        SetReg(0x08, 0x11, 0x00);
        SetReg(0x08, 0x07, 0x4E); // -14 dB headroom
        SetReg(0x08, 0x08, 0x4E);
        SetReg(0x08, 0x09, 0x14);
        SetReg(0x08, 0x0A, 0x91);
        SetReg(0x08, 0x1E, 0x13);
        SetReg(0x08, 0x01, 0x80);
    }

    public void ForceColorOn()
    {
        SetReg(0x07, 0x0C, 0x6A);
        SetReg(0x07, 0x0D, 0xFF);
    }

    private void SetVbi()
    {
        SetReg(0x07, 0x3F, 0x01);
        SetReg(0x07, 0x41, 0x27);
        SetReg(0x07, 0x42, 0x55);
        for (ushort r = 0x43; r <= 0x52; r++) SetReg(0x07, r, 0x66);
        SetReg(0x07, 0x53, 0x00); SetReg(0x07, 0x54, 0x00); SetReg(0x07, 0x55, 0x01);
        SetReg(0x07, 0x56, 0x00); SetReg(0x07, 0x57, 0x02); SetReg(0x07, 0x58, 0x35);
        SetReg(0x07, 0x59, 0xA0); SetReg(0x07, 0x5A, 0x11); SetReg(0x07, 0x5B, 0x4C);
        SetReg(0x07, 0x40, 0x01); SetReg(0x07, 0x3F, 0x00);
    }

    public void SetAudioBitrate48k()
    {
        SetReg(0x08, 0x0A, 0x91);
        SetRegMask(0x08, 0xF0, 0x60, 0xF0);
    }

    public void SetVolume(int vol, AudioMuxSource amux)
    {
        if (amux == AudioMuxSource.SIF1)
        {
            byte v = (byte)(vol & 0x0F);
            if (vol < 0) v |= 0x40;
            SetReg(0x08, 0x07, v); SetReg(0x08, 0x08, v);
            SetRegMask(0x08, 0x0A, 0x00, 0x08);
        }
        else
        {
            byte v = (byte)((vol + 0x10) & 0x1F);
            SetReg(0x08, 0xF2, v); SetReg(0x08, 0xF3, v);
        }
    }

    public void SetColorControls(byte brightness, byte contrast, byte saturation, byte hue)
    {
        SetReg(0x07, 0x09, brightness);
        SetReg(0x07, 0x08, contrast);
        SetReg(0x07, 0x0A, saturation);
        SetReg(0x07, 0x0B, hue);
    }

    public Tm6010AnalogStatus ReadAnalogStatus()
    {
        var s = new Tm6010AnalogStatus();
        int v;
        if ((v = GetReg(0x07, 0x3A, 0)) >= 0) s.Status1 = (byte)v;
        if ((v = GetReg(0x07, 0x3B, 0)) >= 0) s.Status2 = (byte)v;
        if ((v = GetReg(0x07, 0x3C, 0)) >= 0) s.Status3 = (byte)v;
        if ((v = GetReg(0x07, 0x78, 0)) >= 0) s.AgcAgain = (byte)v;
        if ((v = GetReg(0x07, 0x79, 0)) >= 0) s.AgcDgain = (byte)v;
        if ((v = GetReg(0x07, 0x7A, 0)) >= 0) s.ChromaMag = (byte)v;
        if ((v = GetReg(0x07, 0x7F, 0)) >= 0) s.Noise = (byte)v;
        return s;
    }
}
