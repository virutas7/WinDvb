using System.Runtime.InteropServices;

namespace WinDvb.Core.Radio;

/// <summary>
/// Zero-dependency native Windows PCM audio output via winmm.dll (48 kHz 16-bit stereo).
/// Uses a ring of pre-pinned wave headers for click-free low-latency radio playback.
/// </summary>
public sealed class WinMmAudioOut : IDisposable
{
    private const int BufferCount = 16;
    private const int WAVE_MAPPER = -1;
    private const int WAVE_FORMAT_PCM = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    private const uint WHDR_DONE = 0x00000001;
    private const uint WHDR_PREPARED = 0x00000002;

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr hWaveOut, int uDeviceID, ref WAVEFORMATEX lpFormat, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);
    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr hWaveOut, IntPtr lpWaveOutHdr, uint uSize);
    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr hWaveOut);
    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr hWaveOut);

    private IntPtr _hWaveOut;
    private readonly IntPtr[] _hdrPtrs = new IntPtr[BufferCount];
    private readonly byte[][] _buffers = new byte[BufferCount][];
    private readonly GCHandle[] _bufHandles = new GCHandle[BufferCount];
    private int _nextIdx;
    private readonly object _lock = new();
    private bool _disposed;
    private volatile float _volume = 0.85f;
    private volatile bool _muted;

    public float Volume
    {
        get => _volume;
        set => _volume = Math.Clamp(value, 0f, 1.5f);
    }

    public bool Muted
    {
        get => _muted;
        set => _muted = value;
    }

    public bool IsOpen => _hWaveOut != IntPtr.Zero;

    public WinMmAudioOut(int sampleRate = 48000, int channels = 2, int maxBytesPerChunk = 16384)
    {
        var fmt = new WAVEFORMATEX
        {
            wFormatTag = WAVE_FORMAT_PCM,
            nChannels = (ushort)channels,
            nSamplesPerSec = (uint)sampleRate,
            wBitsPerSample = 16,
            nBlockAlign = (ushort)(channels * 2),
            nAvgBytesPerSec = (uint)(sampleRate * channels * 2),
            cbSize = 0
        };

        int rc = waveOutOpen(out _hWaveOut, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
        if (rc != 0)
        {
            _hWaveOut = IntPtr.Zero;
            return;
        }

        int hdrSize = Marshal.SizeOf<WAVEHDR>();
        for (int i = 0; i < BufferCount; i++)
        {
            _buffers[i] = new byte[maxBytesPerChunk];
            _bufHandles[i] = GCHandle.Alloc(_buffers[i], GCHandleType.Pinned);
            _hdrPtrs[i] = Marshal.AllocHGlobal(hdrSize);
            var hdr = new WAVEHDR
            {
                lpData = _bufHandles[i].AddrOfPinnedObject(),
                dwBufferLength = (uint)maxBytesPerChunk,
                dwFlags = WHDR_DONE
            };
            Marshal.StructureToPtr(hdr, _hdrPtrs[i], false);
        }
    }

    public void WriteStereoFloats(ReadOnlySpan<float> interleavedLr)
    {
        if (_disposed || _hWaveOut == IntPtr.Zero || interleavedLr.Length == 0) return;

        lock (_lock)
        {
            if (_disposed || _hWaveOut == IntPtr.Zero) return;

            int byteLen = interleavedLr.Length * 2;
            int idx = _nextIdx;
            IntPtr hdrPtr = _hdrPtrs[idx];
            var hdr = Marshal.PtrToStructure<WAVEHDR>(hdrPtr);

            // Wait cleanly if this ring slot is still playing (keeps 48 kHz audio cadence rock-solid)
            int spins = 0;
            while ((hdr.dwFlags & WHDR_DONE) == 0 && (hdr.dwFlags & WHDR_PREPARED) != 0 && spins < 12)
            {
                Thread.Sleep(3);
                hdr = Marshal.PtrToStructure<WAVEHDR>(hdrPtr);
                spins++;
            }
            if ((hdr.dwFlags & WHDR_DONE) == 0 && (hdr.dwFlags & WHDR_PREPARED) != 0)
                return;

            uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
            if ((hdr.dwFlags & WHDR_PREPARED) != 0)
                waveOutUnprepareHeader(_hWaveOut, hdrPtr, hdrSize);

            if (byteLen > _buffers[idx].Length)
                byteLen = _buffers[idx].Length;

            byte[] dst = _buffers[idx];
            float vol = _muted ? 0f : _volume;
            int samples = byteLen / 2;
            for (int i = 0; i < samples; i++)
            {
                float s = interleavedLr[i] * vol;
                if (s > 0.99f) s = 0.99f;
                else if (s < -0.99f) s = -0.99f;
                short pcm = (short)(s * 32767f);
                dst[i * 2] = (byte)(pcm & 0xFF);
                dst[i * 2 + 1] = (byte)((pcm >> 8) & 0xFF);
            }

            hdr = new WAVEHDR
            {
                lpData = _bufHandles[idx].AddrOfPinnedObject(),
                dwBufferLength = (uint)byteLen,
                dwFlags = 0
            };
            Marshal.StructureToPtr(hdr, hdrPtr, false);

            if (waveOutPrepareHeader(_hWaveOut, hdrPtr, hdrSize) == 0)
                waveOutWrite(_hWaveOut, hdrPtr, hdrSize);

            _nextIdx = (idx + 1) % BufferCount;
        }
    }

    public void WritePcm16(ReadOnlySpan<byte> pcm16Le)
    {
        if (_disposed || _hWaveOut == IntPtr.Zero || pcm16Le.Length < 2) return;

        lock (_lock)
        {
            if (_disposed || _hWaveOut == IntPtr.Zero) return;

            int byteLen = Math.Min(pcm16Le.Length & ~1, _buffers[_nextIdx].Length);
            int idx = _nextIdx;
            IntPtr hdrPtr = _hdrPtrs[idx];
            var hdr = Marshal.PtrToStructure<WAVEHDR>(hdrPtr);

            int spins = 0;
            while ((hdr.dwFlags & WHDR_DONE) == 0 && (hdr.dwFlags & WHDR_PREPARED) != 0 && spins < 8)
            {
                Thread.Sleep(2);
                hdr = Marshal.PtrToStructure<WAVEHDR>(hdrPtr);
                spins++;
            }
            if ((hdr.dwFlags & WHDR_DONE) == 0 && (hdr.dwFlags & WHDR_PREPARED) != 0)
                return;

            uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
            if ((hdr.dwFlags & WHDR_PREPARED) != 0)
                waveOutUnprepareHeader(_hWaveOut, hdrPtr, hdrSize);

            byte[] dst = _buffers[idx];
            float vol = _muted ? 0f : _volume;
            for (int i = 0; i + 1 < byteLen; i += 2)
            {
                short s = (short)(pcm16Le[i] | (pcm16Le[i + 1] << 8));
                int scaled = (int)(s * vol);
                if (scaled > 32767) scaled = 32767;
                else if (scaled < -32768) scaled = -32768;
                dst[i] = (byte)(scaled & 0xFF);
                dst[i + 1] = (byte)((scaled >> 8) & 0xFF);
            }

            hdr = new WAVEHDR
            {
                lpData = _bufHandles[idx].AddrOfPinnedObject(),
                dwBufferLength = (uint)byteLen,
                dwFlags = 0
            };
            Marshal.StructureToPtr(hdr, hdrPtr, false);

            if (waveOutPrepareHeader(_hWaveOut, hdrPtr, hdrSize) == 0)
                waveOutWrite(_hWaveOut, hdrPtr, hdrSize);

            _nextIdx = (idx + 1) % BufferCount;
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            if (_hWaveOut != IntPtr.Zero)
                waveOutReset(_hWaveOut);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            if (_hWaveOut != IntPtr.Zero)
            {
                try { waveOutReset(_hWaveOut); } catch { }
                uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
                for (int i = 0; i < BufferCount; i++)
                {
                    if (_hdrPtrs[i] != IntPtr.Zero)
                    {
                        try { waveOutUnprepareHeader(_hWaveOut, _hdrPtrs[i], hdrSize); } catch { }
                        Marshal.FreeHGlobal(_hdrPtrs[i]);
                        _hdrPtrs[i] = IntPtr.Zero;
                    }
                    if (_bufHandles[i].IsAllocated) _bufHandles[i].Free();
                }
                try { waveOutClose(_hWaveOut); } catch { }
                _hWaveOut = IntPtr.Zero;
            }
        }
    }
}
