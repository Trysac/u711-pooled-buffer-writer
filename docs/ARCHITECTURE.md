# Architecture

`PooledBufferWriter` implements `IBufferWriter<byte>`. It stores written data in a linked list of `BufferSegment` objects, each backed by an array rented from `ArrayPool<byte>`. Writes go into the current segment. When more room is needed, a new segment is rented and appended; bytes already written stay in their original arrays and are not copied.

The writer is single-threaded by contract. It tracks the written count, the current segment offset, and segment versions. `WrittenSequence` exposes the written bytes as a `ReadOnlySequence<byte>` over the segment chain.

## Growth and segments

- `InitialSegmentSize` sets the first rented array size.
- `MaximumSegmentSize` bounds a segment; a `sizeHint` above it throws `ArgumentOutOfRangeException`.
- `MaxSegments` bounds the segment count; exceeding it throws `InvalidOperationException`.
- `GetSpan`/`GetMemory` return space in the current segment. `Advance` moves the write position within the span/memory that was returned.
- `Clear` keeps the first segment, returns the others to the pool, and resets the first segment's write position.

## Buffer ownership and disposal

- `Dispose` returns every rented array to the configured `ArrayPool<byte>` once, marks the writer disposed, and suppresses finalization. A second `Dispose` does nothing.
- After disposal, API calls that need the writer throw `ObjectDisposedException`.
- `ClearOnReturn` optionally fills arrays with `0x00` before returning them.
- `DiagnosisMode` optionally fills arrays with `0xDD` before returning them and causes stale memory obtained before the return to throw `InvalidOperationException` with `buffer was already returned`.
- `Detach` copies all written bytes into a newly rented array, returns an `IMemoryOwner<byte>` owning that copy, clears the writer, and leaves it usable.

## Leak tracking

With `LeakTracking.Enabled`, the writer captures a stack trace at construction. If the writer is finalized without `Dispose`, the finalizer raises the static `PooledBufferWriter.LeakDetected` event with a `BufferLeak` containing that stack trace and a UTC timestamp. Leak tracking is diagnostic; it does not make disposal deterministic.

## Stream copies

`CopyTo`, `CopyToAsync`, and `ToStreamAsync` walk the written segments in order and write them to the destination stream. `ToStreamAsync` and `CopyToAsync` observe the supplied `CancellationToken`. A null stream throws `ArgumentNullException`; a disposed writer throws `ObjectDisposedException`.
