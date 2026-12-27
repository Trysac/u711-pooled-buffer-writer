namespace Trysac.PooledBufferWriter;

/// <summary>Event data for the <see cref="PooledBufferWriter.LeakDetected"/> event.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1710:Identifiers should have correct suffix", Justification = "BufferLeak is the documented public API name.")]
public sealed class BufferLeak : EventArgs
{
    /// <summary>Initializes a new instance of the <see cref="BufferLeak"/> class.</summary>
    /// <param name="stackTrace">The stack trace captured when the writer was created.</param>
    public BufferLeak(string stackTrace)
    {
        StackTrace = stackTrace;
        Timestamp = DateTime.UtcNow;
    }

    /// <summary>Gets the stack trace captured when the writer was created.</summary>
    public string StackTrace { get; }

    /// <summary>Gets the UTC timestamp when the leak was detected.</summary>
    public DateTime Timestamp { get; }
}
