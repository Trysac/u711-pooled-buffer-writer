using System.Buffers;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace Trysac.PooledBufferWriter.Tests;

public sealed class PooledBufferWriterPropertiesTests
{
    [Property(MaxTest = 300)]
    public Property RandomWritesClearsReadsMatchMemoryStream()
    {
        // 300 random cases of writes, clears and reads produce the same bytes as a MemoryStream.
        return Prop.ForAll(
            ArbMap.Default.ArbFor<int[]>(),
            values =>
            {
                using var writer = new PooledBufferWriter(new PooledBufferOptions { InitialSegmentSize = 64, MaxSegments = 32 });
                using var ms = new MemoryStream();
                foreach (int value in values)
                {
                    switch ((int)((uint)value % 3))
                    {
                        case 0:
                            int count = (int)(((uint)value >> 8) % 128) + 1;
                            var span = writer.GetSpan(count);
                            byte[] data = GenerateBytes(count, value);
                            data.AsSpan().CopyTo(span);
                            writer.Advance(count);
                            ms.Write(data);
                            break;
                        case 1:
                            writer.Clear();
                            ms.SetLength(0);
                            break;
                        default:
                            var expected = ms.ToArray();
                            var actual = writer.WrittenSequence.ToArray();
                            if (!expected.AsSpan().SequenceEqual(actual))
                            {
                                return false;
                            }

                            break;
                    }
                }

                return true;
            });
    }

    private static byte[] GenerateBytes(int count, int seed)
    {
        var bytes = new byte[count];
        var random = new Random(seed);
        random.NextBytes(bytes);
        return bytes;
    }
}
