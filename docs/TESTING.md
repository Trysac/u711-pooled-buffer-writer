# Testing

## Running

```sh
dotnet test Library.sln
```

## Policy

- Tests exercise the public API and assert observable effects: returned values, thrown exceptions and their messages.
- The property test uses FsCheck `[Property]` and compares random write/clear/read sequences with `MemoryStream`.
- The suite includes acceptance cases for segment growth without copying, bounds checks, disposal and use-after-dispose, `Clear`/`clearOnReturn`, leak detection forced with `GC.Collect`, diagnosis-mode poisoning and version checks, stream copying, `Detach`, and `Utf8JsonWriter` output.
- Tests use no network and no remote service.

## Tiers

The repository contains a single local test project, `tests/Library.Tests.csproj`, with two test files:

- `tests/PooledBufferWriterTests.cs` — example-based tests for the public API and acceptance behaviour.
- `tests/PooledBufferWriterPropertiesTests.cs` — FsCheck property tests that compare random write/clear/read sequences with `MemoryStream` (300 cases).

No separate conformance tier or external-tool test setup is present in the repository.

## Layout

- `tests/Library.Tests.csproj` — test project.
- `tests/PooledBufferWriterTests.cs` — unit/acceptance tests.
- `tests/PooledBufferWriterPropertiesTests.cs` — property-based tests.
