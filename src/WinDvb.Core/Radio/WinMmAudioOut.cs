using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace WinDvb.Core.Radio;

/// <summary>
/// Zero-dependency native Windows PCM audio output via winmm.dll (48 kHz 16-bit stereo).
/// Uses a ring of pre-pinned wave headers for click-free low-latency radio playback.
/// Small PCM16 packets (e.g. 180 B from TM6010 Isoch) are coalesced off the USB thread into
/// smooth 3840-byte (20 ms) buffers to prevent stuttering and USB microframe drops.
/// </summary>
public sealed class WinMmAudioOut : IDisposable
{
    private const int BufferCount = 16;
    private const int CoalescedBytes = 3840; // 20 ms @ 48 kHz stereo 16-bit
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

    // Non-blocking PCM16 coalescer queue for tiny USB Isoch packets (TM6010 = 180 B / ~0.94 ms)
    private readonly ConcurrentQueue<byte[]> _pcmQueue = new();
    private Thread? _pcmWorker;
    private volatile bool _pcmWorkerRunning;
    private volatile bool _pcmResetRequested;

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
            {
                if (waveOutWrite(_hWaveOut, hdrPtr, hdrSize) != 0)
                {
                    waveOutUnprepareHeader(_hWaveOut, hdrPtr, hdrSize);
                    hdr.dwFlags = WHDR_DONE;
                    Marshal.StructureToPtr(hdr, hdrPtr, false);
                }
            }

            _nextIdx = (idx + 1) % BufferCount;
        }
    }

    /// <summary>
    /// Non-blocking enqueue for raw 16-bit LE stereo PCM chunks (e.g. TM6010 SIF1 180-byte packets).
    /// Coalesced on a background thread into smooth 3840-byte (20 ms) waveOut buffers.
    /// </summary>
    public void WritePcm16(ReadOnlySpan<byte> pcm16Le)
    {
        if (_disposed || _hWaveOut == IntPtr.Zero || pcm16Le.Length < 2) return;

        if (!_pcmWorkerRunning)
        {
            lock (_lock)
            {
                if (!_disposed && !_pcmWorkerRunning)
                {
                    _pcmWorkerRunning = true;
                    _pcmWorker = new Thread(PcmCoalesceLoop)
                    {
                        IsBackground = true,
                        Name = "WinDvb-PcmOut",
                        Priority = ThreadPriority.AboveNormal
                    };
                    _pcmWorker.Start();
                }
            }
        }

        // Prevent runaway latency (~160 ms cap on 180 B packets)
        if (_pcmQueue.Count > 120)
            _pcmQueue.TryDequeue(out _);

        int usable = pcm16Le.Length & ~1;
        byte[] copy = new byte[usable];
        pcm16Le[..usable].CopyTo(copy);
        _pcmQueue.Enqueue(copy);
    }

    private void PcmCoalesceLoop()
    {
        byte[] acc = new byte[CoalescedBytes];
        int accPos = 0;

        while (_pcmWorkerRunning && !_disposed)
        {
            if (_pcmResetRequested)
            {
                _pcmResetRequested = false;
                accPos = 0;
                while (_pcmQueue.TryDequeue(out _)) { }
                continue;
            }

            if (!_pcmQueue.TryDequeue(out byte[]? chunk))
            {
                Thread.Sleep(4);
                continue;
            }

            int srcOff = 0;
            while (srcOff < chunk.Length && _pcmWorkerRunning && !_disposed)
            {
                if (_pcmResetRequested) break;
                int n = Math.Min(CoalescedBytes - accPos, chunk.Length - srcOff);
                Buffer.BlockCopy(chunk, srcOff, acc, accPos, n);
                accPos += n;
                srcOff += n;

                if (accPos >= CoalescedBytes)
                {
                    SubmitPcmBlock(acc, CoalescedBytes);
                    accPos = 0;
                }
            }
        }
    }

    private void SubmitPcmBlock(byte[] pcm16Le, int byteLen)
    {
        if (_disposed || _hWaveOut == IntPtr.Zero || byteLen < 2) return;

        lock (_lock)
        {
            if (_disposed || _hWaveOut == IntPtr.Zero) return;

            int len = Math.Min(byteLen & ~1, _buffers[_nextIdx].Length);
            int idx = _nextIdx;
            IntPtr hdrPtr = _hdrPtrs[idx];
            var hdr = Marshal.PtrToStructure<WAVEHDR>(hdrPtr);

            int spins = 0;
            while ((hdr.dwFlags & WHDR_DONE) == 0 && (hdr.dwFlags & WHDR_PREPARED) != 0 && spins < 20)
            {
                Thread.Sleep(4);
                hdr = Marshal.PtrToStructure<WAVEHDR>(hdrPtr);
                spins++;
            }
            if ((hdr.dwFlags & WHDR_DONE) == 0 && (hdr.dwFlags & WHDR_PREPARED) != 0)
                return;

            uint hdrSize = (uint)Marshal.SizeOf<WAVEHDR>();
            if ((hdr.dwFlags & WHDR_PREPARED) != 0)
                waveOutUnprepareHeader(_hWaveOut, hdrPtr, hdrSize);

            byte[] dst = _buffers[idx];
            if (_muted)
            {
                Array.Clear(dst, 0, len);
            }
            else
            {
                float vol = _volume;
                if (Math.Abs(vol - 1.0f) < 0.01f)
                {
                    Buffer.BlockCopy(pcm16Le, 0, dst, 0, len);
                }
                else
                {
                    for (int i = 0; i + 1 < len; i += 2)
                    {
                        short s = (short)(pcm16Le[i] | (pcm16Le[i + 1] << 8));
                        int scaled = (int)(s * vol);
                        if (scaled > 32767) scaled = 32767;
                        else if (scaled < -32768) scaled = -32768;
                        dst[i] = (byte)(scaled & 0xFF);
                        dst[i + 1] = (byte)((scaled >> 8) & 0xFF);
                    }
                }
            }

            hdr = new WAVEHDR
            {
                lpData = _bufHandles[idx].AddrOfPinnedObject(),
                dwBufferLength = (uint)len,
                dwFlags = 0
            };
            Marshal.StructureToPtr(hdr, hdrPtr, false);

            if (waveOutPrepareHeader(_hWaveOut, hdrPtr, hdrSize) == 0)
            {
                if (waveOutWrite(_hWaveOut, hdrPtr, hdrSize) != 0)
                {
                    waveOutUnprepareHeader(_hWaveOut, hdrPtr, hdrSize);
                    hdr.dwFlags = WHDR_DONE;
                    Marshal.StructureToPtr(hdr, hdrPtr, false);
                }
            }

            _nextIdx = (idx + 1) % BufferCount;
        }
    }

    public void Reset()
    {
        _pcmResetRequested = true;
        while (_pcmQueue.TryDequeue(out _)) { }
        lock (_lock)
        {
            if (_hWaveOut != IntPtr.Zero)
                waveOutReset(_hWaveOut);
        }
    }

    public void Dispose()
    {
        _pcmWorkerRunning = false;
        _pcmResetRequested = true;
        while (_pcmQueue.TryDequeue(out _)) { }
        _pcmWorker?.Join(400);
        _pcmWorker = null;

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
