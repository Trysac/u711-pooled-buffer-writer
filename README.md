# Trysac.PooledBufferWriter

`PooledBufferWriter` is an `IBufferWriter<byte>` that rents segments from `ArrayPool<byte>`, appends new segments when it grows instead of copying what was already written, and returns every rented array when disposed. It also offers optional leak detection and a diagnosis mode that poisons returned arrays and rejects stale spans.

**Not thread-safe** — use one writer from one thread at a time.

## Installation

The package is not yet published. Install directly from the repository:

```bash
dotnet add <YourProject.csproj> reference src/Library.csproj
# or, after a local pack:
dotnet pack src/Library.csproj -c Release -o artifacts
dotnet add <YourProject.csproj> package Trysac.PooledBufferWriter --version 0.1.0 --source ./artifacts
```

## Usage

```csharp
using Trysac.PooledBufferWriter;
using System.Text;
using var writer = new PooledBufferWriter();
var span = writer.GetSpan(5);
Encoding.ASCII.GetBytes("hello", span);
writer.Advance(5);
span = writer.GetSpan(6);
Encoding.ASCII.GetBytes(" world", span);
writer.Advance(6);
Console.WriteLine(Encoding.ASCII.GetString(writer.WrittenSequence.ToArray()));
```

## Public API

Namespace `Trysac.PooledBufferWriter`; assembly/package `Trysac.PooledBufferWriter`. No dependency beyond the .NET base library.

Types:

- `PooledBufferWriter : IBufferWriter<byte>, IDisposable` — segmented writer over an `ArrayPool<byte>`.
  - Constructors: `PooledBufferWriter()` (default options) and `PooledBufferWriter(PooledBufferOptions options)`.
  - `GetSpan(int sizeHint)` / `GetMemory(int sizeHint)` — return available space in the current segment. A `sizeHint` of `0` gives at least 1 byte. Negative hints throw `ArgumentOutOfRangeException`; hints above `MaximumSegmentSize` throw `ArgumentOutOfRangeException`; a disposed writer throws `ObjectDisposedException`.
  - `Advance(int count)` — commits `count` bytes. Negative counts throw `ArgumentOutOfRangeException`; advancing past the available memory throws `InvalidOperationException` (for example, `advanced 20 bytes but only 16 were available`); a disposed writer throws `ObjectDisposedException`.
  - `WrittenCount` — total bytes written.
  - `WrittenSequence` — written data as `ReadOnlySequence<byte>` over the segments. A disposed writer throws `ObjectDisposedException`.
  - `CopyTo(Stream)` / `CopyToAsync(Stream, CancellationToken)` / `ToStreamAsync(Stream, CancellationToken)` — copy written data to a stream. Null destinations throw `ArgumentNullException`; a disposed writer throws `ObjectDisposedException`. `ToStreamAsync` observes cancellation.
  - `Detach()` — copies all written bytes into a newly rented array and returns an `IMemoryOwner<byte>` that owns the copy; the writer is cleared and remains usable. A disposed writer throws `ObjectDisposedException`.
  - `Clear()` — clears written data, returns all but the first segment to the pool, and resets the first segment for reuse. A disposed writer throws `ObjectDisposedException`.
  - `Dispose()` — returns all rented buffers to the pool, marks the writer disposed, and suppresses the finalizer. Calling it more than once does nothing.
  - `event EventHandler<BufferLeak> LeakDetected` — static event; raised when a writer with `LeakTracking.Enabled` is collected without being disposed. The `BufferLeak` carries the construction stack trace and a UTC timestamp.
- `PooledBufferOptions` — `InitialSegmentSize` (must be positive), `MaximumSegmentSize` (must be at least `InitialSegmentSize`), `MaxSegments` (must be positive), `ClearOnReturn` (zero-fill arrays before return), `DiagnosisMode` (fill with `0xDD` before return and version-check stale spans), `LeakTracking` (`Disabled` or `Enabled`), `Pool` (`ArrayPool<byte>` to use).
- `LeakTracking` — `Disabled` or `Enabled`.
- `BufferLeak : EventArgs` — `StackTrace` and `Timestamp`.

Limits and behavior:

- Not thread-safe; a single writer is intended for one thread at a time.
- Growth adds a segment from the pool and does not copy previously written data.
- `MaxSegments` bounds the number of segments; exceeding it throws `InvalidOperationException`.
- In diagnosis mode, returned arrays are filled with `0xDD`, and an old span whose version has changed throws `InvalidOperationException` with `buffer was already returned`.
- `ClearOnReturn` fills returned arrays with `0x00` before they go back to the pool.
- Leak tracking uses a finalizer and a static event; it is diagnostic, not a deterministic disposal mechanism.

## Security

See [docs/SECURITY.md](docs/SECURITY.md) for the threat model and limits.

## How to verify

Run from the repository root:

```bash
dotnet restore Library.sln --locked-mode
dotnet build Library.sln
dotnet test Library.sln
```
