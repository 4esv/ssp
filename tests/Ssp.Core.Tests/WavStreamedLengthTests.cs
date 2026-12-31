using System.Buffers.Binary;
using Ssp.Core.Audio;

namespace Ssp.Core.Tests;

/// <summary>A tool that writes a WAV file to a pipe does not know the length. It writes a size that is larger than the file.</summary>
public class WavStreamedLengthTests
{
    [Theory]
    [InlineData(0xFFFFFFFF)]
    [InlineData(0x7FFFF000)]
    public void ReadsToTheEndOfTheFile(uint size)
    {
        double[] samples = [0, 0.25, -0.5, 0.75];
        using var stream = new MemoryStream();
        Wav.Write(stream, new WavData(48_000, [samples]), 16);
        BinaryPrimitives.WriteUInt32LittleEndian(stream.GetBuffer().AsSpan(40), size);
        stream.Position = 0;

        var before = GC.GetAllocatedBytesForCurrentThread();
        var wav = Wav.Read(stream);

        Assert.Equal(samples, Assert.Single(wav.Channels));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 1_000_000, $"The read of 8 bytes of audio took {allocated} bytes of memory.");
    }
}
