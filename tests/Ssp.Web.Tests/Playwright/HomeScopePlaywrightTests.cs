using Microsoft.Playwright;

namespace Ssp.Web.Tests.Playwright;

[Collection(PlaywrightCollection.Name)]
public class HomeScopePlaywrightTests
{
    [PlaywrightFact]
    public async Task ChangingTheWaveformKeepsThePositionInTheClip()
    {
        var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;
        var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
        Assert.Equal(0, Program.Main(withDeps ? ["install", "--with-deps", "chromium"] : ["install", "chromium"]));
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync(new()
        {
            ViewportSize = new() { Width = 375, Height = 812 },
            HasTouch = true, IsMobile = true, ReducedMotion = ReducedMotion.Reduce,
        });
        await page.GotoAsync(baseUrl);
        var panel = page.Locator("main.app .hear");
        await Assertions.Expect(panel.Locator("img.wave")).ToBeVisibleAsync(new() { Timeout = 60_000 });
        var guitar = panel.Locator("[data-view=guitar]");
        await Assertions.Expect(guitar).ToBeVisibleAsync();
        await guitar.ClickAsync();
        var position = panel.Locator("input[type=range]");
        await Assertions.Expect(position).ToBeEnabledAsync();
        var pedal = panel.Locator("[data-sound=overdrive]");
        await pedal.ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('.hear input[type=range]').valueAsNumber > 100");
        await pedal.ClickAsync();
        await Assertions.Expect(pedal).ToHaveAttributeAsync("aria-pressed", "false");

        var trace = panel.Locator("canvas[role=img]");
        await position.FillAsync("450");
        var before = await trace.EvaluateAsync<string>("c => c.toDataURL()");
        await position.FillAsync("1250");
        Assert.NotEqual(before, await trace.EvaluateAsync<string>("c => c.toDataURL()"));
        await position.PressAsync("ArrowRight");
        await Assertions.Expect(position).ToHaveValueAsync("1251");
        await panel.Locator("[data-view=note]").ClickAsync();
        await Assertions.Expect(panel.Locator("img.wave")).ToBeVisibleAsync();
        await guitar.ClickAsync();
        await Assertions.Expect(position).ToHaveValueAsync("1251");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        var loop = panel.Locator("[data-loop]");
        await loop.CheckAsync();
        var paused = await trace.EvaluateAsync<string>("c => c.toDataURL()");
        await pedal.ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('.hear input[type=range]').valueAsNumber !== 1251");
        Assert.True(await position.EvaluateAsync<int>("e => e.valueAsNumber") > 1251);
        // Reduced motion keeps the trace still until a pause or a seek.
        Assert.Equal(paused, await trace.EvaluateAsync<string>("c => c.toDataURL()"));

        await position.FillAsync("2850");
        await page.WaitForFunctionAsync("() => document.querySelector('.hear input[type=range]').valueAsNumber < 1500");
        await loop.UncheckAsync();
        await pedal.ClickAsync();
        Assert.InRange(await position.EvaluateAsync<int>("e => e.valueAsNumber"), 1, 2999);
    }
}
