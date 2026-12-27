# Project record

## Objective

`PooledBufferWriter` is an `IBufferWriter<byte>` over `ArrayPool<byte>` with segments, no copy on growth, safe return of buffers, and a mode that finds leaks and late use.

## Scope

- Public API in namespace `Trysac.PooledBufferWriter`: `PooledBufferWriter`, `PooledBufferOptions`, `LeakTracking`, `BufferLeak`.
- Segmented `ArrayPool<byte>` storage: growth appends a new segment and does not copy existing bytes.
- Safe buffer return on `Dispose`, including idempotent second disposal.
- `Clear` and `ClearOnReturn`; diagnosis mode (`0xDD` poisoning plus version check for stale spans).
- Optional leak tracking (`LeakTracking.Enabled`) through a finalizer and the static `PooledBufferWriter.LeakDetected` event.
- `WrittenSequence`, `WrittenCount`, `CopyTo`, `CopyToAsync`, `ToStreamAsync`, and `Detach`.

## Out of scope

- Native memory.
- A pool of its own; the writer uses the supplied or shared `ArrayPool<byte>`.
- Use from several threads at once; the writer is not thread-safe.
- String builders.
- Dependencies beyond the .NET base library.

## Timeline

| Date | Event                                                 |
| ---- | ----------------------------------------------------- |
| 2026 | Repository created from the factory utility template. |

## Effort metrics

Measured values only; a value that has not been measured stays "pending measurement".

| Metric                  | Value               |
| ----------------------- | ------------------- |
| Tokens (input / output) | 1815109 / 137247    |
| Hours (human)           | pending measurement |
| Cost (USD)              | 0.1754              |
