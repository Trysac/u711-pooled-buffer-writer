# Segmented IBufferWriter over ArrayPool with leak detection

Status: accepted (generated, pending human review)

## Context

A writer that rents from ArrayPool can leak memory and corrupt data if arrays are not returned correctly. A segmented design avoids copying on growth but complicates tracking.

## Decision

Implement PooledBufferWriter as a segmented writer that maintains a list of rented arrays, each a ReadOnlySequenceSegment. Provide options for pool configuration, clear-on-return, diagnosis filling, and leak detection via finalizer and static event.

## Consequences

The writer is not thread-safe and requires users to dispose it or enable leak tracking. Detach copies data into a new array; Clear reuses the first segment to minimize allocations.
