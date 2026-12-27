using System.Buffers;

namespace Trysac.PooledBufferWriter;

/// <summary>Options for <see cref="PooledBufferWriter"/>.</summary>
public sealed class PooledBufferOptions
{
    /// <summary>Gets or sets the initial size of the first rented buffer. Must be positive.</summary>
    public int InitialSegmentSize { get; set; } = 256;

    /// <summary>Gets or sets the maximum size a rented buffer may grow to. Must be at least <see cref="InitialSegmentSize"/>.</summary>
    public int MaximumSegmentSize { get; set; } = 1024 * 1024;

    /// <summary>Gets or sets the maximum number of segments the writer may hold before throwing. Must be positive.</summary>
    public int MaxSegments { get; set; } = 32;

    /// <summary>Gets or sets a value indicating whether arrays are filled with zeros before being returned to the pool.</summary>
    public bool ClearOnReturn { get; set; }

    /// <summary>Gets or sets a value indicating whether arrays are filled with <c>0xDD</c> before being returned, to help detect late use.</summary>
    public bool DiagnosisMode { get; set; }

    /// <summary>Gets or sets whether leak detection is enabled.</summary>
    public LeakTracking LeakTracking { get; set; } = LeakTracking.Disabled;

    /// <summary>Gets or sets the <see cref="ArrayPool{T}"/> used for renting and returning buffers.</summary>
    public ArrayPool<byte> Pool { get; set; } = ArrayPool<byte>.Shared;
}
