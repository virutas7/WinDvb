using System.Collections.Concurrent;

namespace WinDvb.Core.Ts;

/// <summary>
/// Thread-safe, bounded in-memory MPEG-TS stream consumed by LibVLCSharp.Shared.StreamMediaInput.
/// Feeds aligned 188-byte packets directly in RAM with zero HTTP or TCP socket overhead.
/// </summary>
public sealed class LiveTsPipeStream : Stream
{
    private readonly BlockingCollection<byte[]> _queue = new(new ConcurrentQueue<byte[]>(), 96);
    private byte[]? _current;
    private int _currentOffset;
    private volatile bool _closed;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public void Enqueue(byte[] alignedChunk, int length)
    {
        if (_closed || length <= 0) return;

        var copy = new byte[length];
        Array.Copy(alignedChunk, 0, copy, 0, length);

        // Drop oldest chunks if the consumer lags behind so latency stays minimal and USB never stalls
        try
        {
            while (!_closed && !_queue.TryAdd(copy))
            {
                if (!_queue.TryTake(out _))
                    break;
            }
        }
        catch (InvalidOperationException) { }
    }

    public void ClosePipe()
    {
        if (_closed) return;
        _closed = true;
        try { _queue.CompleteAdding(); } catch { }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_closed || count <= 0) return 0;

        int written = 0;
        while (written < count)
        {
            if (_current != null && _currentOffset < _current.Length)
            {
                int avail = _current.Length - _currentOffset;
                int toCopy = Math.Min(avail, count - written);
                Array.Copy(_current, _currentOffset, buffer, offset + written, toCopy);
                _currentOffset += toCopy;
                written += toCopy;
                if (_currentOffset >= _current.Length)
                {
                    _current = null;
                    _currentOffset = 0;
                }
                // Return immediately once we have some data so LibVLC stays responsive
                if (written > 0 && _queue.Count == 0)
                    return written;
                continue;
            }

            if (written > 0)
                return written;

            if (_closed || _queue.IsCompleted)
                return 0;

            try
            {
                if (_queue.TryTake(out var next, 250))
                {
                    _current = next;
                    _currentOffset = 0;
                }
                else if (_closed || _queue.IsCompleted)
                {
                    return 0;
                }
            }
            catch (InvalidOperationException)
            {
                return 0;
            }
        }
        return written;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        ClosePipe();
        if (disposing)
        {
            try { while (_queue.TryTake(out _)) { } } catch { }
        }
        base.Dispose(disposing);
    }
}
