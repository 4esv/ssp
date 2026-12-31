using Microsoft.Playwright;

namespace Ssp.Web.Tests.Playwright;

// NOTE: bUnit has no focus, so this test looks at document.activeElement in a browser.
[Collection(PlaywrightCollection.Name)]
public class KeyboardFocusPlaywrightTests
{
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    [PlaywrightFact]
    public Task EscapeClosesTheHelpAndEachMenuGivesTheFocusBack() => Core().WaitAsync(Limit);

    static async Task Core()
    {
        var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
        Assert.Equal(0, Program.Main(withDeps ? ["install", "--with-deps", "chromium"] : ["install", "chromium"]));
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 800 } });
        page.SetDefaultTimeout(30_000);
        await ClipPlayerTests.Session.OpenEditor(page);

        // NOTE: The button that opens the help goes away at the first press, and Escape must still close the help.
        var sheet = page.Locator(".shortcut-sheet");
        await page.Locator("button.start-here-button").ClickAsync();
        await Assertions.Expect(sheet.Locator("button").First).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(sheet).ToHaveCountAsync(0);

        var panels = page.Locator("button.dock-panels");
        await panels.ClickAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".dock-panels-menu")).ToHaveCountAsync(0);
        await Assertions.Expect(panels).ToBeFocusedAsync();

        await page.Keyboard.PressAsync("Control+k");
        await Assertions.Expect(page.Locator(".command-palette input")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".command-palette")).ToHaveCountAsync(0);
        await Assertions.Expect(panels).ToBeFocusedAsync();
    }
}
