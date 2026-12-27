using System.Text;
using SpectrumTrace.Importers;

namespace SpectrumTrace.Importers.Tests;

public class CheckedStreamTests {
    /// <summary>The published check value of CRC-32 for the text "123456789".</summary>
    private const uint Crc = 0xCBF43926;

    [Fact]
    public void Content_that_matches_passes_through() => Assert.Equal("123456789", Read(9, Crc));

    [Theory]
    [InlineData(9, Crc + 1)]
    [InlineData(10, Crc)]
    [InlineData(8, Crc)]
    [InlineData(0, 0u)]
    public void Content_that_differs_from_what_was_promised_is_refused(long length, uint crc) =>
        Assert.Throws<InvalidDataException>(() => Read(length, crc));

    [Fact]
    public void Content_beyond_the_promised_size_is_never_handed_out() {
        using CheckedStream stream = new(new MemoryStream(new byte[1000]), 10, 0);

        Assert.Throws<InvalidDataException>(() => stream.Read(new byte[100]));
    }

    private static string Read(long length, uint crc) {
        using StreamReader reader = new(new CheckedStream(new MemoryStream(Encoding.ASCII.GetBytes("123456789")), length, crc));
        return reader.ReadToEnd();
    }
}
