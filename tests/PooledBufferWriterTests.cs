using System.Buffers;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Trysac.PooledBufferWriter.Tests;

public sealed class PooledBufferWriterTests
{
    [Fact]
    public void WritingHelloAndWorldGivesWrittenSequenceOfHelloWorld()
    {
        using var writer = new PooledBufferWriter();
        var span = writer.GetSpan(5);
        Encoding.ASCII.GetBytes("hello", span);
        writer.Advance(5);
        span = writer.GetSpan(6);
        Encoding.ASCII.GetBytes(" world", span);
        writer.Advance(6);

        var sequence = writer.WrittenSequence;
        var bytes = sequence.ToArray();
        Assert.Equal(11, bytes.Length);
        Assert.Equal("hello world", Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public void GrowthAddsSegmentAndCopiesNothingAfterWriting1000000Bytes()
    {
        // Growth adds a segment and copies nothing: after writing 1,000,000 bytes the pool double
        // counts the rents, and the data already written still lives in its first array.
        var pool = new CountingArrayPool();
        var options = new PooledBufferOptions
        {
            Pool = pool,
            InitialSegmentSize = 64,
            MaximumSegmentSize = 1024 * 1024,
            MaxSegments = 32,
        };
        using var writer = new PooledBufferWriter(options);

        var firstSpan = writer.GetSpan(64);
        firstSpan.Fill(0x5A);
        writer.Advance(64);

        int remaining = 1_000_000 - 64;
        byte value = 1;
        while (remaining > 0)
        {
            var span = writer.GetSpan(1);
            int count = Math.Min(span.Length, remaining);
            span[..count].Fill(value);
            writer.Advance(count);
            remaining -= count;
            value++;
        }

        Assert.Equal(1_000_000, writer.WrittenCount);
        // 1,000,000 bytes needed more than one rented array, and nothing was returned yet.
        Assert.True(pool.Rents > 1);
        Assert.Equal(0, pool.Returns);
        // Every segment came from a fresh rent: the pool double sees one rent per segment.
        Assert.Equal(pool.Rents, pool.RentedArrays.Count);
        // The first array was not copied: it still starts with the 64 bytes written at the beginning.
        var first = pool.RentedArrays[0];
        Assert.All(first.AsSpan(0, 64).ToArray(), b => Assert.Equal(0x5A, b));
        Assert.Equal(1_000_000, writer.WrittenSequence.Length);
    }

    [Fact]
    public void GetSpanZeroGivesAtLeastOneByteGetMemoryLargeGivesEnoughNegativeThrows()
    {
        using var writer = new PooledBufferWriter();
        var span0 = writer.GetSpan(0);
        Assert.True(span0.Length >= 1);
        var mem5000 = writer.GetMemory(5000);
        Assert.True(mem5000.Length >= 5000);
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetSpan(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetMemory(-1));
    }

    [Fact]
    public void SizeHintLargerThanMaximumSegmentSizeThrowsArgumentOutOfRangeException()
    {
        using var writer = new PooledBufferWriter(new PooledBufferOptions { InitialSegmentSize = 256, MaximumSegmentSize = 1024 });
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetSpan(4000));
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.GetMemory(4000));

        // A sizeHint within the maximum still returns at least the requested size.
        var span = writer.GetSpan(1024);
        Assert.True(span.Length >= 1024);
        var memory = writer.GetMemory(1024);
        Assert.True(memory.Length >= 1024);
    }

    [Fact]
    public void DiagnosisModeMemoryCanBePinnedAndPinFailsAfterReturn()
    {
        using var writer = new PooledBufferWriter(new PooledBufferOptions
        {
            InitialSegmentSize = 16,
            MaxSegments = 2,
            DiagnosisMode = true,
        });
        Memory<byte> memory = writer.GetMemory(16);
        memory.Span[0] = 0x42;
        MemoryHandle handle = memory.Pin();
        handle.Dispose();

        writer.Clear();

        var ex = Assert.Throws<InvalidOperationException>(() => memory.Pin());
        Assert.Equal("buffer was already returned", ex.Message);
    }

    [Fact]
    public void AdvancePastAvailableThrowsInvalidOperationExceptionWithExactMessage()
    {
        using var writer = new PooledBufferWriter(new PooledBufferOptions { InitialSegmentSize = 16 });
        var span = writer.GetSpan(16);
        var ex = Assert.Throws<InvalidOperationException>(() => writer.Advance(20));
        Assert.Equal("advanced 20 bytes but only 16 were available", ex.Message);
    }

    [Fact]
    public void DisposeReturnsEachArrayOnceAndSecondDisposeIsNoOp()
    {
        var pool = new CountingArrayPool();
        var options = new PooledBufferOptions { Pool = pool, InitialSegmentSize = 32, MaxSegments = 2 };
        var writer = new PooledBufferWriter(options);
        var span = writer.GetSpan(32);
        writer.Advance(32);
        span = writer.GetSpan(1);
        writer.Advance(1);
        writer.Dispose();
        writer.Dispose(); // second no-op

        Assert.Equal(pool.Rents, pool.Returns);
        Assert.Equal(0, pool.Pending);
    }

    [Fact]
    public void UseAfterDisposeThrowsObjectDisposedException()
    {
        var writer = new PooledBufferWriter();
        writer.Dispose();
        Assert.Throws<ObjectDisposedException>(() => writer.GetSpan());
        Assert.Throws<ObjectDisposedException>(() => writer.GetMemory());
        Assert.Throws<ObjectDisposedException>(() => writer.Advance(1));
        Assert.Throws<ObjectDisposedException>(() => writer.WrittenSequence);
        Assert.Throws<ObjectDisposedException>(() => writer.CopyTo(new MemoryStream()));
        Assert.Throws<ObjectDisposedException>(() => writer.Detach());
        Assert.Throws<ObjectDisposedException>(() => writer.Clear());
    }

    [Fact]
    public void ClearKeepsFirstSegmentAndReturnsOthersClearOnReturnFillsZeros()
    {
        // clearOnReturn: true fills the returned arrays with zeros, byte 0x00.
        var pool = new CountingArrayPool();
        var options = new PooledBufferOptions { Pool = pool, InitialSegmentSize = 16, MaxSegments = 3, ClearOnReturn = true };
        using var writer = new PooledBufferWriter(options);

        var span = writer.GetSpan(16);
        span.Fill(0xAB);
        writer.Advance(16);
        span = writer.GetSpan(32);
        span.Fill(0xCD);
        writer.Advance(32);
        span = writer.GetSpan(64);
        span.Fill(0xEF);
        writer.Advance(64);

        Assert.Equal(3, pool.Rents);
        writer.Clear();

        Assert.Equal(0, writer.WrittenCount);
        Assert.Equal(0, writer.WrittenSequence.Length);
        // The first segment is kept, the two others were returned once each.
        Assert.Equal(3, pool.Rents);
        Assert.Equal(2, pool.Returns);
        Assert.Equal(1, pool.Pending);

        var returnedArrays = pool.GetReturnedArrays();
        Assert.Equal(2, returnedArrays.Count);
        Assert.All(returnedArrays, arr => Assert.All(arr, b => Assert.Equal((byte)0x00, b)));
    }

    [Fact]
    public void LeakTrackingEnabledRaisesEventOnCollectionWithoutDisposeWithCreationStack()
    {
        BufferLeak? received = null;
        using var signal = new ManualResetEventSlim(false);
        EventHandler<BufferLeak> handler = (_, e) =>
        {
            received = e;
            signal.Set();
        };
        PooledBufferWriter.LeakDetected += handler;
        try
        {
            var options = new PooledBufferOptions { LeakTracking = LeakTracking.Enabled };
            CreateWriterWithoutDispose(options);

            // Force GC so the undisposed writer is collected and finalized.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.True(signal.Wait(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            PooledBufferWriter.LeakDetected -= handler;
        }

        Assert.NotNull(received);
        Assert.Contains("CreateWriterWithoutDispose", received!.StackTrace);
    }

    [Fact]
    public void DiagnosisModeFillsReturnedArraysWith0xDDAndVersionCheckThrowsAfterReturn()
    {
        var pool = new CountingArrayPool();
        var options = new PooledBufferOptions { Pool = pool, InitialSegmentSize = 16, MaxSegments = 2, DiagnosisMode = true };
        using var writer = new PooledBufferWriter(options);
        var span = writer.GetSpan(16);
        span.Fill(0x11);
        writer.Advance(16);
        var staleMemory = writer.GetMemory();
        staleMemory.Span.Fill(0x22);
        writer.Advance(16);

        writer.Clear(); // returns the second segment and fills its array with 0xDD

        var returnedArrays = pool.GetReturnedArrays();
        Assert.Single(returnedArrays);
        Assert.All(returnedArrays, arr => Assert.All(arr, b => Assert.Equal(0xDD, b)));

        // The old memory points to an array that was already returned: the version check throws.
        var ex = Assert.Throws<InvalidOperationException>(() => staleMemory.Span[0]);
        Assert.Equal("buffer was already returned", ex.Message);
    }

    [Fact]
    public async Task ToStreamAsyncWritesSegmentsInOrderAndStopsOnCancellation()
    {
        using var writer = new PooledBufferWriter(new PooledBufferOptions { InitialSegmentSize = 16 });
        var span = writer.GetSpan(16);
        span.Fill(1);
        writer.Advance(16);
        span = writer.GetSpan(16);
        span.Fill(2);
        writer.Advance(16);

        using var ms = new MemoryStream();
        await writer.ToStreamAsync(ms);
        var bytes = ms.ToArray();
        Assert.Equal(32, bytes.Length);
        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(1, bytes[i]);
        }

        for (int i = 16; i < 32; i++)
        {
            Assert.Equal(2, bytes[i]);
        }

        // Cancellation: when token already cancelled, should throw before writing
        var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => writer.ToStreamAsync(new MemoryStream(), cts.Token));
    }

    [Fact]
    public void DetachTransfersOwnershipAndLeavesWriterEmpty()
    {
        using var writer = new PooledBufferWriter();
        var span = writer.GetSpan(10);
        Encoding.ASCII.GetBytes("hello", span);
        writer.Advance(5);

        // Detach() gives the ownership to an IMemoryOwner<byte>.
        IMemoryOwner<byte> owner = writer.Detach();
        Assert.Equal(5, owner.Memory.Length);
        Assert.Equal("hello", Encoding.ASCII.GetString(owner.Memory.Span));
        Assert.Equal(0, writer.WrittenCount);
        Assert.Equal(0, writer.WrittenSequence.Length);
        owner.Dispose();
    }

    [Fact]
    public void Utf8JsonWriterWritesAndParsesBack()
    {
        using var writer = new PooledBufferWriter();
        using (var jsonWriter = new Utf8JsonWriter(writer))
        {
            jsonWriter.WriteStartObject();
            jsonWriter.WriteNumber("id", 1);
            jsonWriter.WriteEndObject();
            jsonWriter.Flush();
        }

        var sequence = writer.WrittenSequence;
        var json = Encoding.UTF8.GetString(sequence.ToArray());
        Assert.Equal("""{"id":1}""", json);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("id").GetInt32());
    }

    [Fact]
    public void Property1000CyclesOfWriteAndClearAllocatesLessThan1024BytesAfterWarmup()
    {
        using var writer = new PooledBufferWriter(new PooledBufferOptions { InitialSegmentSize = 256 });
        // Warm-up
        for (int i = 0; i < 10; i++)
        {
            writer.Clear();
            var span = writer.GetSpan(10);
            span.Fill((byte)i);
            writer.Advance(10);
        }

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) // 1,000 cycles of write on a reset writer
        {
            writer.Clear();
            var span = writer.GetSpan(10);
            span.Fill((byte)i);
            writer.Advance(10);
        }

        long allocatedAfter = GC.GetAllocatedBytesForCurrentThread();
        long allocated = allocatedAfter - allocatedBefore;
        Assert.True(allocated < 1024, $"1,000 cycles allocated {allocated} bytes, expected less than 1,024");
    }

    private static void CreateWriterWithoutDispose(PooledBufferOptions options)
    {
        _ = new PooledBufferWriter(options);
    }

    private sealed class CountingArrayPool : ArrayPool<byte>
    {
        private readonly List<byte[]> _returnedArrays = [];

        public int Rents { get; private set; }

        public int Returns { get; private set; }

        public int Pending => Rents - Returns;

        public List<byte[]> RentedArrays { get; } = [];

        public override byte[] Rent(int minimumLength)
        {
            Rents++;
            var array = new byte[minimumLength];
            RentedArrays.Add(array);
            return array;
        }

        public override void Return(byte[] array, bool clearArray = false)
        {
            if (clearArray)
            {
                Array.Clear(array, 0, array.Length);
            }

            Returns++;
            _returnedArrays.Add(array);
        }

        public List<byte[]> GetReturnedArrays() => _returnedArrays;
    }
}
