namespace Trysac.PooledBufferWriter;

/// <summary>Controls leak detection behaviour of <see cref="PooledBufferWriter"/>.</summary>
public enum LeakTracking
{
    /// <summary>Leak detection is disabled.</summary>
    Disabled,
    /// <summary>Leak detection is enabled; a static event is raised when a writer is collected without being disposed.</summary>
    Enabled
}
