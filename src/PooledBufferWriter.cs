using System.Buffers;

namespace Trysac.PooledBufferWriter;

/// <summary>
/// An <see cref="IBufferWriter{T}"/> that rents segments from an <see cref="ArrayPool{T}"/>,
/// grows without copying previously written data, and optionally detects leaks and late use.
/// Not thread-safe; intended for use by a single thread at a time.
/// </summary>
public sealed class PooledBufferWriter : IBufferWriter<byte>, IDisposable
{
    private readonly ArrayPool<byte> _pool;
    private readonly int _initialSegmentSize;
    private readonly int _maxSegmentSize;
    private readonly int _maxSegments;
    private readonly bool _clearOnReturn;
    private readonly bool _diagnosisMode;
    private readonly LeakTracking _leakTracking;
    private readonly string? _creationStack;
    private readonly List<BufferSegment> _segments;
    private int _currentSegmentIndex;
    private int _writtenCount;
    private bool _disposed;

    /// <summary>Occurs when a writer with <see cref="LeakTracking.Enabled"/> is collected without being disposed.</summary>
    public static event EventHandler<BufferLeak>? LeakDetected;

    /// <summary>Initializes a new instance using default options.</summary>
    public PooledBufferWriter() : this(new PooledBufferOptions()) { }

    /// <summary>Initializes a new instance with the specified options.</summary>
    /// <param name="options">The configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">One of the numeric options is invalid.</exception>
    public PooledBufferWriter(PooledBufferOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.InitialSegmentSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "InitialSegmentSize must be positive.");
        }

        if (options.MaximumSegmentSize < options.InitialSegmentSize)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaximumSegmentSize must be at least InitialSegmentSize.");
        }

        if (options.MaxSegments <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxSegments must be positive.");
        }

        _pool = options.Pool ?? ArrayPool<byte>.Shared;
        _initialSegmentSize = options.InitialSegmentSize;
        _maxSegmentSize = options.MaximumSegmentSize;
        _maxSegments = options.MaxSegments;
        _clearOnReturn = options.ClearOnReturn;
        _diagnosisMode = options.DiagnosisMode;
        _leakTracking = options.LeakTracking;
        if (_leakTracking == LeakTracking.Enabled)
        {
            _creationStack = Environment.StackTrace;
        }
        _segments = new List<BufferSegment>(1) { new BufferSegment(_pool.Rent(_initialSegmentSize)) };
        _currentSegmentIndex = 0;
    }

    /// <summary>Finalizer used for leak detection when enabled.</summary>
    ~PooledBufferWriter()
    {
        if (!_disposed && _leakTracking == LeakTracking.Enabled)
        {
            LeakDetected?.Invoke(null, new BufferLeak(_creationStack!));
        }
    }

    /// <summary>Gets the total number of bytes written to this writer.</summary>
    public int WrittenCount => _writtenCount;

    /// <summary>Gets the written data as a <see cref="ReadOnlySequence{T}"/> of segments.</summary>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public ReadOnlySequence<byte> WrittenSequence
    {
        get
        {
            ThrowIfDisposed();
            List<BufferSegment> written = [];
            foreach (var segment in _segments)
            {
                if (segment.Offset > 0)
                {
                    written.Add(segment);
                }
            }

            if (written.Count == 0)
            {
                return ReadOnlySequence<byte>.Empty;
            }

            long runningIndex = 0;
            for (int i = 0; i < written.Count; i++)
            {
                written[i].SetSlice(written[i].Offset);
                written[i].SetRunningIndex(runningIndex);
                runningIndex += written[i].Offset;
                written[i].SetNext(i < written.Count - 1 ? written[i + 1] : null);
            }

            var first = written[0];
            var last = written[^1];
            return new ReadOnlySequence<byte>(first, 0, last, last.Offset);
        }
    }

    /// <summary>Advances the write position by <paramref name="count"/> bytes.</summary>
    /// <param name="count">The number of bytes to advance. Must be non-negative and no greater than the available bytes.</param>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is negative.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="count"/> exceeds the available bytes in the current segment.</exception>
    public void Advance(int count)
    {
        ThrowIfDisposed();
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "count must be non-negative.");
        }

        var segment = _segments[_currentSegmentIndex];
        int available = segment.Array.Length - segment.Offset;
        if (count > available)
        {
            throw new InvalidOperationException($"advanced {count} bytes but only {available} were available");
        }

        segment.Offset += count;
        _writtenCount += count;
    }

    /// <summary>Returns a <see cref="Memory{T}"/> to write to, with at least the requested size.</summary>
    /// <param name="sizeHint">The minimum size requested. If 0, at least 1 byte is provided.</param>
    /// <returns>A <see cref="Memory{T}"/> over the available portion of the current segment.</returns>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sizeHint"/> is negative or exceeds the configured maximum segment size.</exception>
    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        ThrowIfDisposed();
        if (sizeHint < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeHint), "sizeHint must be non-negative.");
        }

        if (sizeHint == 0)
        {
            sizeHint = 1;
        }

        if (sizeHint > _maxSegmentSize)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeHint), $"sizeHint must not exceed MaximumSegmentSize ({_maxSegmentSize}).");
        }

        EnsureCurrentSegmentHasFreeSpace(sizeHint);
        var segment = _segments[_currentSegmentIndex];
        int available = segment.Array.Length - segment.Offset;
        if (_diagnosisMode)
        {
            return segment.CreateCheckedMemory(segment.Offset, available);
        }

        return segment.Array.AsMemory(segment.Offset, available);
    }

    /// <summary>Returns a <see cref="Span{T}"/> to write to, with at least the requested size.</summary>
    /// <param name="sizeHint">The minimum size requested. If 0, at least 1 byte is provided.</param>
    /// <returns>A <see cref="Span{T}"/> over the available portion of the current segment.</returns>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="sizeHint"/> is negative or exceeds the configured maximum segment size.</exception>
    public Span<byte> GetSpan(int sizeHint = 0)
    {
        ThrowIfDisposed();
        if (sizeHint < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeHint), "sizeHint must be non-negative.");
        }

        if (sizeHint == 0)
        {
            sizeHint = 1;
        }

        if (sizeHint > _maxSegmentSize)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeHint), $"sizeHint must not exceed MaximumSegmentSize ({_maxSegmentSize}).");
        }

        EnsureCurrentSegmentHasFreeSpace(sizeHint);
        var segment = _segments[_currentSegmentIndex];
        return segment.Array.AsSpan(segment.Offset, segment.Array.Length - segment.Offset);
    }

    /// <summary>Copies all written data to the specified stream synchronously.</summary>
    /// <param name="destination">The stream to write to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public void CopyTo(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ThrowIfDisposed();
        foreach (var segment in _segments)
        {
            if (segment.Offset > 0)
            {
                destination.Write(segment.Array, 0, segment.Offset);
            }
        }
    }

    /// <summary>Copies all written data to the specified stream asynchronously.</summary>
    /// <param name="destination">The stream to write to.</param>
    /// <param name="cancellationToken">A cancellation token to observe.</param>
    /// <returns>A task representing the asynchronous copy operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="destination"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public async Task CopyToAsync(Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ThrowIfDisposed();
        foreach (var segment in _segments)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (segment.Offset > 0)
            {
                await destination.WriteAsync(segment.Array.AsMemory(0, segment.Offset), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Asynchronously writes all segments to the destination stream, respecting cancellation.</summary>
    /// <param name="destination">The stream to write to.</param>
    /// <param name="cancellationToken">A cancellation token to observe.</param>
    /// <returns>A task representing the asynchronous copy operation.</returns>
    public Task ToStreamAsync(Stream destination, CancellationToken cancellationToken = default)
        => CopyToAsync(destination, cancellationToken);

    /// <summary>
    /// Copies all written bytes to a newly rented array and transfers ownership to the returned
    /// <see cref="IMemoryOwner{T}"/>. The writer is cleared and left usable.
    /// </summary>
    /// <returns>An <see cref="IMemoryOwner{T}"/> owning the copied data.</returns>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public IMemoryOwner<byte> Detach()
    {
        ThrowIfDisposed();
        int length = _writtenCount;
        byte[] rented = _pool.Rent(Math.Max(1, length));
        var owner = new PooledMemoryOwner(rented, length, _pool, _clearOnReturn, _diagnosisMode);
        int offset = 0;
        foreach (var segment in _segments)
        {
            if (segment.Offset > 0)
            {
                Buffer.BlockCopy(segment.Array, 0, rented, offset, segment.Offset);
                offset += segment.Offset;
            }
        }
        Clear();
        return owner;
    }

    /// <summary>
    /// Clears all written data and returns all but the first segment to the pool.
    /// The first segment is kept and its write position reset, so subsequent writes reuse it.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The writer has been disposed.</exception>
    public void Clear()
    {
        ThrowIfDisposed();
        if (_segments.Count > 1)
        {
            for (int i = 1; i < _segments.Count; i++)
            {
                ReturnSegment(_segments[i]);
            }
            _segments.RemoveRange(1, _segments.Count - 1);
        }
        _segments[0].NextVersion();
        _segments[0].Offset = 0;
        _currentSegmentIndex = 0;
        _writtenCount = 0;
    }

    /// <summary>Returns all rented buffers to the pool and marks the writer as disposed.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        for (int i = 0; i < _segments.Count; i++)
        {
            ReturnSegment(_segments[i]);
        }
        _segments.Clear();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    private void EnsureCurrentSegmentHasFreeSpace(int sizeHint)
    {
        var segment = _segments[_currentSegmentIndex];
        int available = segment.Array.Length - segment.Offset;
        if (available >= sizeHint)
        {
            return;
        }

        if (_segments.Count >= _maxSegments)
        {
            throw new InvalidOperationException($"Maximum number of segments ({_maxSegments}) exceeded.");
        }

        int newSize = Math.Min(Math.Max(_initialSegmentSize, segment.Array.Length * 2), _maxSegmentSize);
        if (newSize < sizeHint)
        {
            // Callers guarantee sizeHint <= _maxSegmentSize, so the new segment satisfies the request.
            newSize = sizeHint;
        }

        var newSegment = new BufferSegment(_pool.Rent(newSize));
        _segments.Add(newSegment);
        _currentSegmentIndex = _segments.Count - 1;
    }

    private void ReturnSegment(BufferSegment segment)
    {
        segment.NextVersion();
        if (_diagnosisMode)
        {
            Array.Fill(segment.Array, (byte)0xDD);
        }
        else if (_clearOnReturn)
        {
            Array.Clear(segment.Array, 0, segment.Array.Length);
        }
        _pool.Return(segment.Array);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private sealed class BufferSegment : ReadOnlySequenceSegment<byte>
    {
        private readonly List<DiagnosisMemoryManager> _managers = [];
        private int _version;

        public BufferSegment(byte[] array)
        {
            Array = array;
            Offset = 0;
        }

        public byte[] Array { get; }

        public int Offset { get; set; }

        public void SetSlice(int length) => Memory = Array.AsMemory(0, length);

        public void SetNext(ReadOnlySequenceSegment<byte>? next) => Next = next;

        public void SetRunningIndex(long runningIndex) => RunningIndex = runningIndex;

        public Memory<byte> CreateCheckedMemory(int offset, int length)
        {
            var manager = new DiagnosisMemoryManager(this, _version, offset, length);
            _managers.Add(manager);
            return manager.Memory;
        }

        public void NextVersion()
        {
            _version++;
            foreach (var manager in _managers)
            {
                ((IDisposable)manager).Dispose();
            }
            _managers.Clear();
        }

        public void ThrowIfVersionChanged(int version)
        {
            if (_version != version)
            {
                throw new InvalidOperationException("buffer was already returned");
            }
        }
    }

    private sealed class DiagnosisMemoryManager : MemoryManager<byte>
    {
        private readonly BufferSegment _segment;
        private readonly int _version;
        private readonly int _offset;
        private readonly int _length;

        public DiagnosisMemoryManager(BufferSegment segment, int version, int offset, int length)
        {
            _segment = segment;
            _version = version;
            _offset = offset;
            _length = length;
        }

        public override Span<byte> GetSpan()
        {
            _segment.ThrowIfVersionChanged(_version);
            return _segment.Array.AsSpan(_offset, _length);
        }

        public override MemoryHandle Pin(int elementIndex = 0)
        {
            _segment.ThrowIfVersionChanged(_version);
            if ((uint)elementIndex > (uint)_length)
            {
                throw new ArgumentOutOfRangeException(nameof(elementIndex));
            }

            return _segment.Array.AsMemory(_offset + elementIndex, _length - elementIndex).Pin();
        }

        public override void Unpin()
        {
        }

        protected override void Dispose(bool disposing)
        {
        }
    }

    private sealed class PooledMemoryOwner : IMemoryOwner<byte>
    {
        private byte[]? _array;
        private readonly int _length;
        private readonly ArrayPool<byte> _pool;
        private readonly bool _clearOnReturn;
        private readonly bool _diagnosisMode;
        private bool _disposed;

        public PooledMemoryOwner(byte[] array, int length, ArrayPool<byte> pool, bool clearOnReturn, bool diagnosisMode)
        {
            _array = array;
            _length = length;
            _pool = pool;
            _clearOnReturn = clearOnReturn;
            _diagnosisMode = diagnosisMode;
        }

        public Memory<byte> Memory
        {
            get
            {
                var array = _array;
                ObjectDisposedException.ThrowIf(_disposed || array == null, this);
                return array.AsMemory(0, _length);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            var array = _array;
            _array = null;
            _disposed = true;
            if (array != null)
            {
                if (_diagnosisMode)
                {
                    Array.Fill(array, (byte)0xDD);
                }
                else if (_clearOnReturn)
                {
                    Array.Clear(array, 0, array.Length);
                }

                _pool.Return(array);
            }
        }
    }
}
