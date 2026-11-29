using System.Text.RegularExpressions;

namespace Ssp.Web.Tests;

/// <summary>
/// The V3 look comes from aesv.io's pinned aesv-ui kit (#1087), linked by sha, never copied here. The shell links
/// it before the app's own sheet, so the app has the last word, and the app stays light where the reader asks for dark.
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

    [Fact]
    public void TheAppStaysLightWhereTheReaderAsksForDark()
    {
        // NOTE: The substrate turns dark under prefers-color-scheme, and ssp is light only (#318).
        Assert.Contains("<html lang=\"en\" data-theme=\"light\">", Index);
    }

    [GeneratedRegex(@"href=""https://aesv\.io/kit/[0-9a-f]{40}/kit/substrate\.css""")]
    private static partial Regex Pin();
}
