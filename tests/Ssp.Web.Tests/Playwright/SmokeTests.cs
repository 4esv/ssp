using Microsoft.Playwright;

namespace Ssp.Web.Tests.Playwright;

[Collection(PlaywrightCollection.Name)]
public class SmokeTests
{
    [PlaywrightFact]
    public async Task PublishedSiteShowsEngineVersions()
    {
        var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;
        var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
        var install = withDeps ? new[] { "install", "--with-deps", "chromium" } : new[] { "install", "chromium" };
        Assert.Equal(0, Program.Main(install));

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync();
        await page.GotoAsync(baseUrl);

        // NOTE: The shortcut sheet of the editor has the versions. The link is in the page that the app made, so the app has started.
        await page.Locator("main.app a.go[href=editor]").ClickAsync(new() { Timeout = 60_000 });
        await page.Locator("button.start-here-button").ClickAsync(new() { Timeout = 60_000 });

        await Assertions.Expect(page.Locator(".shortcut-sheet .versions")).ToContainTextAsync("SpiceSharp 3.2.3");
    }
}
