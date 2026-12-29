// Ported from Adri's local Hauppauge HVR-900H Studio (hauppauge-sdr-tv-radio)
// and Linux drivers/media/usb/tm6000/tm6000-video.c — GPL-2.0+/GPL-3.0.

namespace WinDvb.Core.Drivers.Tm6010;

/// <summary>
/// Demultiplexes TM6010 184-byte isochronous packets (4-byte header ending in 0x47 + 180-byte payload)
/// into YUY2 video frames and 48 kHz 16-bit PCM audio. Pure safe managed C# (zero unsafe / System.Drawing).
/// </summary>
public sealed class Tm6010IsochDemuxer
{
    private const int MsgLen = 180;
    private const int CmdVideo = 1;
    private const int CmdAudio = 2;
    private const int CmdPts = 4;

    private int _width;
    private int _height;
    private byte[] _yuy2Frame = [];
    private byte[] _outBufA = [];
    private byte[] _outBufB = [];
    private bool _outToggle;
    private int _cmd, _size, _pos, _pktsize, _field, _vfield;
    private int _maxYRowF0, _maxYRowF1, _stableActiveH, _growStreak;
    private readonly byte[] _hdrTmp = new byte[4];
    private int _hdrTmpLen;
    private bool _hasOddAudioByte;
    private byte _oddAudioByte;
    private bool _inSync;

    public long VideoPackets { get; private set; }
    public long AudioPackets { get; private set; }
    public long CompletedFrames { get; private set; }

    public event Action<byte[], int, int>? FrameReady;
    public event Action<byte[], int>? AudioReady;

    public Tm6010IsochDemuxer(int width = 720, int height = 576) => Resize(width, height);

    private readonly object _sync = new();

    public void Resize(int width, int height)
    {
        lock (_sync)
        {
            _width = width;
            _height = height;
            _yuy2Frame = new byte[width * height * 2];
            _outBufA = new byte[width * height * 2];
            _outBufB = new byte[width * height * 2];
            for (int i = 0; i < _yuy2Frame.Length; i += 2) { _yuy2Frame[i] = 0x10; _yuy2Frame[i + 1] = 0x80; }
            _cmd = 0; _hdrTmpLen = 0; _hasOddAudioByte = false; _inSync = false;
            _maxYRowF0 = 0; _maxYRowF1 = 0;
            _stableActiveH = Math.Min(height, 500);
            _growStreak = 0;
            VideoPackets = AudioPackets = CompletedFrames = 0;
        }
    }

    public void ProcessPacket(byte[] data, int offset, int length)
    {
        List<(byte[] pcm, int len)>? pendingAudio = null;
        byte[]? pendingFrame = null;
        int pfW = 0, pfH = 0;

        lock (_sync)
        {
            int ptr = offset;
            int endp = offset + length;
            int lineWidth = _width * 2;
            int frameSize = _yuy2Frame.Length;

        while (ptr < endp)
        {
            if (_cmd == 0)
            {
                uint header;
                if (_hdrTmpLen > 0)
                {
                    int need = 4 - _hdrTmpLen;
                    if (endp - ptr < need)
                    {
                        Array.Copy(data, ptr, _hdrTmp, _hdrTmpLen, endp - ptr);
                        _hdrTmpLen += endp - ptr;
                        return;
                    }
                    Array.Copy(data, ptr, _hdrTmp, _hdrTmpLen, need);
                    ptr += need;
                    _hdrTmpLen = 0;
                    header = (uint)(_hdrTmp[0] | (_hdrTmp[1] << 8) | (_hdrTmp[2] << 16) | (_hdrTmp[3] << 24));
                    int tmpCmd = (int)((header >> 21) & 0x7);
                    if ((header >> 24) != 0x47 || tmpCmd is < 1 or > 4)
                    {
                        _inSync = false; _hasOddAudioByte = false;
                        continue;
                    }
                }
                else
                {
                    if (ptr + 3 >= endp)
                    {
                        _hdrTmpLen = endp - ptr;
                        Array.Copy(data, ptr, _hdrTmp, 0, _hdrTmpLen);
                        return;
                    }

                    if (_inSync)
                    {
                        header = (uint)(data[ptr] | (data[ptr + 1] << 8) | (data[ptr + 2] << 16) | (data[ptr + 3] << 24));
                        int curCmd = (int)((header >> 21) & 0x7);
                        if ((header >> 24) == 0x47 && curCmd is >= 1 and <= 4) ptr += 4;
                        else { _inSync = false; _hasOddAudioByte = false; }
                    }
                    else header = 0;

                    if (!_inSync)
                    {
                        bool found = false;
                        while (ptr < endp - 3)
                        {
                            if (data[ptr + 3] == 0x47)
                            {
                                int candCmd = (data[ptr + 2] >> 5) & 0x7;
                                if (candCmd is >= 1 and <= 4 && (ptr + 187 >= endp || data[ptr + 187] == 0x47))
                                {
                                    found = true;
                                    break;
                                }
                            }
                            ptr++;
                        }
                        if (!found)
                        {
                            _hdrTmpLen = endp - ptr;
                            Array.Copy(data, ptr, _hdrTmp, 0, _hdrTmpLen);
                            return;
                        }
                        header = (uint)(data[ptr] | (data[ptr + 1] << 8) | (data[ptr + 2] << 16) | (data[ptr + 3] << 24));
                        ptr += 4;
                        _inSync = true;
                        _hasOddAudioByte = false;
                    }
                }

                int size = (int)((header & 0x7E) << 1);
                if (size > 0) size -= 4;
                if (size > MsgLen) size = MsgLen;

                int block = (int)((header >> 7) & 0xF);
                int field = (int)((header >> 11) & 0x1);
                int line = (int)((header >> 12) & 0x1FF);
                int cmd = (int)((header >> 21) & 0x7);

                _cmd = cmd;
                _size = size;
                _field = field;
                _pktsize = MsgLen;

                if (cmd == CmdVideo)
                {
                    VideoPackets++;
                    if (_vfield != field && field == 1)
                    {
                        CompletedFrames++;
                        int bothMax = Math.Min(_maxYRowF0, _maxYRowF1);
                        if (bothMax >= 476)
                        {
                            int candH = Math.Min(_height, bothMax & ~1);
                            if (candH < _stableActiveH) { _stableActiveH = candH; _growStreak = 0; }
                            else if (candH > _stableActiveH) { if (++_growStreak >= 4) { _stableActiveH = candH; _growStreak = 0; } }
                            else _growStreak = 0;
                        }
                        int outH = Math.Max(Math.Min(_height, 480), Math.Min(_height, _stableActiveH));
                        if (FrameReady != null)
                        {
                            int outBytes = outH * lineWidth;
                            byte[] dst = _outToggle ? _outBufA : _outBufB;
                            _outToggle = !_outToggle;
                            if (dst.Length != outBytes) dst = new byte[outBytes];
                            pendingFrame = dst;
                            pfW = _width; pfH = outH;
                            Buffer.BlockCopy(_yuy2Frame, 0, pendingFrame, 0, outBytes);
                        }
                        _maxYRowF0 = 0; _maxYRowF1 = 0;
                    }
                    _vfield = field;
                    int yRow = (line << 1) - field - 1;
                    if (yRow >= 0 && yRow < _height)
                    {
                        if (field == 0) { if (yRow > _maxYRowF0) _maxYRowF0 = yRow; }
                        else { if (yRow > _maxYRowF1) _maxYRowF1 = yRow; }
                    }
                    _pos = yRow * lineWidth + block * MsgLen;
                    if (_pos < 0 || _pos + _size > frameSize) _cmd = 5;
                }
                else if (cmd == CmdAudio)
                {
                    AudioPackets++;
                    _size = MsgLen;
                    _pos = 0;
                }
                else if (cmd == CmdPts)
                {
                    _size = MsgLen;
                }
            }

            int avail = endp - ptr;
            int cpy = Math.Min(avail, _size);
            if (cpy > 0)
            {
                if (_cmd == CmdVideo)
                {
                    if (_pos >= 0 && _pos + cpy <= frameSize)
                        Buffer.BlockCopy(data, ptr, _yuy2Frame, _pos, cpy);
                }
                else if (_cmd == CmdAudio)
                {
                    int total = cpy + (_hasOddAudioByte ? 1 : 0);
                    int pairs = total / 2;
                    if (pairs > 0)
                    {
                        byte[] pcm = new byte[pairs * 2];
                        int srcIdx = ptr, dstIdx = 0;
                        if (_hasOddAudioByte)
                        {
                            pcm[0] = data[srcIdx++];
                            pcm[1] = _oddAudioByte;
                            dstIdx = 2;
                            _hasOddAudioByte = false;
                        }
                        while (dstIdx + 1 < pcm.Length)
                        {
                            byte hi = data[srcIdx++], lo = data[srcIdx++];
                            pcm[dstIdx++] = lo; pcm[dstIdx++] = hi;
                        }
                        if (srcIdx < ptr + cpy)
                        {
                            _oddAudioByte = data[srcIdx];
                            _hasOddAudioByte = true;
                        }
                        pendingAudio ??= new List<(byte[], int)>(2);
                        pendingAudio.Add((pcm, pcm.Length));
                    }
                    else if (cpy == 1)
                    {
                        _oddAudioByte = data[ptr];
                        _hasOddAudioByte = true;
                    }
                }
            }

            if (ptr + _pktsize > endp)
            {
                _pos += cpy;
                _size -= cpy;
                _pktsize -= endp - ptr;
                ptr = endp;
            }
            else
            {
                ptr += _pktsize;
                _cmd = 0;
            }
        }
        }

        if (pendingFrame != null)
            FrameReady?.Invoke(pendingFrame, pfW, pfH);
        if (pendingAudio != null)
        {
            var acb = AudioReady;
            if (acb != null)
                foreach (var (pcm, len) in pendingAudio) acb(pcm, len);
        }
    }

    /// <summary>
    /// Safe managed BT.601 YUY2 (Y0 U Y1 V) to BGRA32 conversion for WPF WriteableBitmap.
    /// </summary>
    public static void ConvertYuy2ToBgra32(ReadOnlySpan<byte> yuy2, byte[] bgraOut, int width, int height, bool swapUv = false)
    {
        int pixels = width * height;
        int needed = pixels * 4;
        if (bgraOut.Length < needed) return;

        int srcIdx = 0, dstIdx = 0;
        int pairs = Math.Min(yuy2.Length / 4, pixels / 2);
        for (int i = 0; i < pairs; i++)
        {
            int y0 = yuy2[srcIdx] - 16;
            int u = (swapUv ? yuy2[srcIdx + 3] : yuy2[srcIdx + 1]) - 128;
            int y1 = yuy2[srcIdx + 2] - 16;
            int v = (swapUv ? yuy2[srcIdx + 1] : yuy2[srcIdx + 3]) - 128;
            srcIdx += 4;

            int c0 = 298 * y0;
            int c1 = 298 * y1;
            int rv = 409 * v;
            int guv = -100 * u - 208 * v;
            int bu = 516 * u;

            int b0 = (c0 + bu + 128) >> 8;
            int g0 = (c0 + guv + 128) >> 8;
            int r0 = (c0 + rv + 128) >> 8;
            bgraOut[dstIdx] = (byte)(b0 < 0 ? 0 : (b0 > 255 ? 255 : b0));
            bgraOut[dstIdx + 1] = (byte)(g0 < 0 ? 0 : (g0 > 255 ? 255 : g0));
            bgraOut[dstIdx + 2] = (byte)(r0 < 0 ? 0 : (r0 > 255 ? 255 : r0));
            bgraOut[dstIdx + 3] = 255;

            int b1 = (c1 + bu + 128) >> 8;
            int g1 = (c1 + guv + 128) >> 8;
            int r1 = (c1 + rv + 128) >> 8;
            bgraOut[dstIdx + 4] = (byte)(b1 < 0 ? 0 : (b1 > 255 ? 255 : b1));
            bgraOut[dstIdx + 5] = (byte)(g1 < 0 ? 0 : (g1 > 255 ? 255 : g1));
            bgraOut[dstIdx + 6] = (byte)(r1 < 0 ? 0 : (r1 > 255 ? 255 : r1));
            bgraOut[dstIdx + 7] = 255;
            dstIdx += 8;
        }
    }

    public static (bool Passed, string Summary) RunSelfTest()
    {
        var demux = new Tm6010IsochDemuxer(16, 4);
        int audioBytes = 0;
        byte[] lastAudio = [];
        demux.AudioReady += (pcm, len) => { audioBytes += len; lastAudio = pcm; };

        // Build two 184-byte audio packets (header 0x47, cmd=2 -> bits 21..23 = 2) with BE 0x1234 sample
        byte[] stream = new byte[184 * 2];
        for (int p = 0; p < 2; p++)
        {
            int o = p * 184;
            uint hdr = (0x47u << 24) | (CmdAudio << 21);
            stream[o + 0] = (byte)(hdr & 0xFF);
            stream[o + 1] = (byte)((hdr >> 8) & 0xFF);
            stream[o + 2] = (byte)((hdr >> 16) & 0xFF);
            stream[o + 3] = (byte)((hdr >> 24) & 0xFF);
            stream[o + 4] = 0x12; // BE hi
            stream[o + 5] = 0x34; // BE lo
        }
        demux.ProcessPacket(stream, 0, stream.Length);
        bool audioOk = demux.AudioPackets == 2 && audioBytes == 360 && lastAudio.Length >= 2 && lastAudio[0] == 0x34 && lastAudio[1] == 0x12;

        // Verify BT.601 neutral gray (Y=128, U=128, V=128) -> ~130 RGB
        byte[] yuy2 = [128, 128, 128, 128];
        byte[] bgra = new byte[8];
        ConvertYuy2ToBgra32(yuy2, bgra, 2, 1);
        bool yuy2Ok = bgra[0] is >= 126 and <= 134 && bgra[1] is >= 126 and <= 134 && bgra[2] is >= 126 and <= 134 && bgra[3] == 255;

        bool fwOk = EmbeddedFirmware.TryLoad("xc3028L-v36.fw") != null && EmbeddedFirmware.TryLoad("xc3028-v27.fw") != null;
        string beStr = lastAudio.Length >= 2 ? $"{lastAudio[0]:X2}{lastAudio[1]:X2}" : "EMPTY";
        return (audioOk && yuy2Ok && fwOk, $"AudioPkts={demux.AudioPackets}/2, BE2LE={beStr}, BT601={bgra[2]},{bgra[1]},{bgra[0]}, FW={fwOk}");
    }
}
