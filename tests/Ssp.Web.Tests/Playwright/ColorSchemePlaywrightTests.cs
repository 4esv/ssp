using System.Globalization;
using Microsoft.Playwright;

namespace Ssp.Web.Tests.Playwright;

/// <summary>
/// The page wears Axel's tones, warm paper by day and cool slate by night, as the screen prefers. The previews are
/// committed SVGs of black strokes on a transparent background, and an SVG loaded through an img cannot read the
/// page's ink, so a dark page has to turn them light or every circuit vanishes.
/// </summary>
[Collection(PlaywrightCollection.Name)]
public class ColorSchemePlaywrightTests
{
    [PlaywrightFact]
    public Task ByDayThePageIsWarmPaperAndThePreviewsAreBlackStrokes() => Wears(ColorScheme.Light, "rgb(236, 229, 220)", previewsAreLight: false);

    [PlaywrightFact]
    public Task ByNightThePageIsCoolSlateAndThePreviewsAreLight() => Wears(ColorScheme.Dark, "rgb(22, 26, 31)", previewsAreLight: true);

    static async Task Wears(ColorScheme scheme, string ground, bool previewsAreLight)
    {
        var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;
        Assert.Equal(0, Program.Main(new[] { "install", "chromium" }));

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync(new() { ColorScheme = scheme });
        await page.AddInitScriptAsync(HelpSeen.Script);
        await page.GotoAsync(baseUrl);

        // NOTE: Blazor WebAssembly boots after the first paint, so wait for a preview before reading styles.
        await Assertions.Expect(page.Locator("main.app .home li img").First).ToBeVisibleAsync(new() { Timeout = 60_000 });

        Assert.Equal(ground, await page.EvaluateAsync<string>("getComputedStyle(document.body).backgroundColor"));
        var filter = await page.EvaluateAsync<string>("getComputedStyle(document.querySelector('main.app .home li img')).filter");
        Assert.Equal(previewsAreLight, filter != "none");
    }
}
