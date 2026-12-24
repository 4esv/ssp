using System.Text.RegularExpressions;

namespace Ssp.Web.Tests;

/// <summary>
/// The V3 look comes from aesv.io's pinned aesv-ui kit (#1087), linked by sha, never copied here. The shell links
/// it before the app's own sheets, so the app has the last word. css/aesv.css puts Axel's tones on it, by day and by night.
/// </summary>
public sealed partial class PinnedSubstrateTests
{
    static readonly string Index = File.ReadAllText(Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "wwwroot", "index.html"));

    [Fact]
    public void TheShellLinksThePinnedSubstrateBeforeTheAppSheet()
    {
        var pin = Pin().Match(Index);
        Assert.True(pin.Success, "index.html does not link the substrate from aesv.io's pinned kit.");
        Assert.True(pin.Index < Index.IndexOf("href=\"css/app.css\"", StringComparison.Ordinal), "The app sheet comes before the substrate.");
    }

    [GeneratedRegex(@"href=""https://aesv\.io/kit/[0-9a-f]{40}/kit/substrate\.css""")]
    private static partial Regex Pin();
}
