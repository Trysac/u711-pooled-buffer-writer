# Security

## Defended

- `PooledBufferOptions.ClearOnReturn` fills arrays with `0x00` before returning them to the pool, so a later renter does not see the previous bytes from that writer.
- `PooledBufferOptions.DiagnosisMode` fills returned arrays with `0xDD` and keeps a version check on spans/memory obtained through `GetSpan`/`GetMemory`; using stale memory after the buffer was returned throws `InvalidOperationException` with `buffer was already returned`. The `0xDD` pattern makes late reads visible in diagnostic builds.
- `Dispose` returns each rented array to the `ArrayPool<byte>` once and marks the writer disposed; later calls to `GetSpan`, `GetMemory`, `Advance`, `WrittenSequence`, `CopyTo`, `CopyToAsync`, or `Detach` throw `ObjectDisposedException`.
- With `LeakTracking.Enabled`, a writer collected without `Dispose` raises the static `PooledBufferWriter.LeakDetected` event from the finalizer. `BufferLeak.StackTrace` is the stack captured when the writer was constructed, and `BufferLeak.Timestamp` is the UTC detection time.

## Not defended

- The writer is not thread-safe. Concurrent use can corrupt the segment list or return the same array more than once; callers must serialize access.
- No encryption or access control is provided. Do not store secrets in the writer unless the surrounding system protects them.
- `ClearOnReturn` and `DiagnosisMode` are opt-in; with default options, returned arrays are not cleared by this writer. The `ArrayPool<byte>` may return an array that still contains previous data.
- `DiagnosisMode` is a diagnostic aid, not a secure erase: it writes `0xDD`, not a cryptographic wipe, and only applies to arrays returned by this writer.
- Leak detection depends on finalization and `GC.Collect`; it is not a deterministic guarantee that every leak is reported.
- `Detach` copies data to a newly rented array and transfers ownership to the returned `IMemoryOwner<byte>`. The caller is responsible for disposing that owner and for clearing or protecting the copied data.
- Exceptions and the `LeakDetected` event can include stack traces. Treat that diagnostic information as sensitive if the host treats stack traces as sensitive.
