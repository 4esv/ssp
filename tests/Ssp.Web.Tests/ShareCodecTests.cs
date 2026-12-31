using System.Text;
using Ssp.Web.Library;
using Ssp.Web.Sharing;

namespace Ssp.Web.Tests;

public class ShareCodecTests
{
    static string Fixture(string name) => File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "fixtures", name));

    [Fact]
    public void RoundTripGivesEqualText()
    {
        var netlist = Fixture("divider-basic.cir");

        Assert.Equal(netlist, ShareCodec.Decode(ShareCodec.Encode(netlist)));
    }

    [Fact]
    public void RoundTripKeepsNonAsciiText()
    {
        const string netlist = "* 10 µF ±5 %\nC1 in out 10u\n";

        Assert.Equal(netlist, ShareCodec.Decode(ShareCodec.Encode(netlist)));
    }

    [Fact]
    public void HashIsUrlSafe()
    {
        var hash = ShareCodec.Encode(Fixture("opamp-buffer.cir"));

        Assert.Matches("^[A-Za-z0-9_-]+$", hash);
    }

    [Fact]
    public void TwoKilobyteNetlistFitsInFourKilobyteHash()
    {
        // NOTE: Real netlist text, joined from all .cir fixtures and cut to 2 kB.
        var text = new StringBuilder();
        foreach (var path in Directory.GetFiles(Path.Combine(RepoPaths.Root, "circuits", "fixtures"), "*.cir").Order(StringComparer.Ordinal))
        {
            text.Append(File.ReadAllText(path));
        }
        Assert.True(text.Length >= 2048, $"Fixtures give only {text.Length} chars.");
        var netlist = text.ToString(0, 2048);

        var hash = ShareCodec.Encode(netlist);

        Assert.True(hash.Length <= 4096, $"Hash is {hash.Length} chars.");
        Assert.Equal(netlist, ShareCodec.Decode(hash));
    }

    [Theory]
    [InlineData("not base64!")]
    [InlineData("AAAA")]
    [InlineData("x")]
    public void BadHashThrowsFormatException(string hash)
    {
        Assert.Throws<FormatException>(() => ShareCodec.Decode(hash));
    }

    [Fact]
    public void CutHashThrowsFormatException()
    {
        var hash = ShareCodec.Encode(Fixture("opamp-buffer.cir"));

        // NOTE: A link can be cut at any length when a user copies it.
        for (var length = 0; length < hash.Length; length++)
        {
            Assert.Throws<FormatException>(() => ShareCodec.Decode(hash[..length]));
        }
    }

    // NOTE: A link must open for as long as someone keeps it, so this text is fixed. Do not encode it again.
    [Fact]
    public void ALinkFromAnEarlierReleaseOpens()
    {
        const string link = "eNrTUiguLrAqySzJSVXwz0lRyMnMy-YKM1TIzFMwUDDkCgKz8ktLFAyzuYKMwCwDBaNsLj1XPxcuADqQERc";

        Assert.Equal("* ssp:title Old link\nV1 in 0 1\nR1 in out 1k\nR2 out 0 2k\n.END\n", ShareCodec.Decode(link));
    }

    [Fact]
    public void EveryLibraryCircuitComesBackEqual()
    {
        Assert.NotEmpty(CircuitLibrary.All);
        Assert.All(CircuitLibrary.All, c => Assert.Equal(c.Netlist, ShareCodec.Decode(ShareCodec.Encode(c.Netlist))));
    }

    // NOTE: Deflate makes a run of one character about 1000 times smaller, so a short link can fill the memory of the browser.
    [Fact]
    public void ALinkWithMoreTextThanANetlistSaysSo()
    {
        var link = ShareCodec.Encode(new string('*', ShareCodec.MaxText + 1));

        var error = Assert.Throws<FormatException>(() => ShareCodec.Decode(link));

        Assert.Contains("too large", error.Message);
        var most = new string('*', ShareCodec.MaxText);
        Assert.Equal(most, ShareCodec.Decode(ShareCodec.Encode(most)));
    }
}
