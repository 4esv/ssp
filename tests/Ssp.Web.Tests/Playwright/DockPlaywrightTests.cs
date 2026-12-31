using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace Ssp.Web.Tests.Playwright;

[Collection(PlaywrightCollection.Name)]
public class DockPlaywrightTests
{
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    [PlaywrightFact]
    public Task HideAndRestoreTakeOneClickEach() => HideAndRestoreCore().WaitAsync(Limit);

    [PlaywrightFact]
    public Task FloatDragAndDockAsTab() => FloatDragAndDockCore().WaitAsync(Limit);

    [PlaywrightFact]
    public Task ATabDragsAndItsDockMenuMovesThePanel() => DockMenuCore().WaitAsync(Limit);

    static async Task DockMenuCore()
    {
        var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
        var install = withDeps ? new[] { "install", "--with-deps", "chromium" } : new[] { "install", "chromium" };
        Assert.Equal(0, Program.Main(install));

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 800 } });
        await page.AddInitScriptAsync(HelpSeen.Script);
        page.SetDefaultTimeout(30_000);

        await ClipPlayerTests.Session.OpenEditor(page);
        var tab = page.Locator(".dock-tab[data-panel=knobs]");
        await tab.WaitForAsync(new() { Timeout = 60_000 });
        await Assertions.Expect(tab).ToHaveCSSAsync("cursor", "grab");
        // NOTE: Only the tab that shows has the two controls, so the strip is words.
        await Assertions.Expect(page.Locator(".dock-menu-btn[data-panel=knobs]")).ToBeHiddenAsync();
        await tab.ClickAsync();

        // NOTE: By keyboard: the menu opens with the focus on Left, Escape gives the focus back, and Enter on Left docks the panel.
        var open = page.Locator(".dock-menu-btn[data-panel=knobs]");
        var menu = page.Locator(".dock-menu");
        var left = menu.Locator("button", new() { HasTextString = "Left" });
        await open.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(left).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(menu).ToHaveCountAsync(0);
        await Assertions.Expect(open).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(left).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        var layout = page.Locator(".dock-layout");
        await Assertions.Expect(layout).ToHaveAttributeAsync("data-tree", new Regex(@"^row\(0\.33 tabs\(knobs\*\), "));
        await Assertions.Expect(tab).ToBeFocusedAsync();
        await Assertions.Expect(menu).ToHaveCountAsync(0);

        // NOTE: By mouse: a press outside the menu closes it, and Tab Beside puts the panel in the group of the schematic.
        await open.ClickAsync();
        await tab.ClickAsync();
        await Assertions.Expect(menu).ToHaveCountAsync(0);
        await open.ClickAsync();
        await menu.Locator("button", new() { HasTextString = "Tab Beside Schematic" }).ClickAsync();
        await Assertions.Expect(layout).ToHaveAttributeAsync("data-tree", new Regex(@"tabs\(schematic, knobs\*\)"));
    }

    static async Task FloatDragAndDockCore()
    {
        var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
        var install = withDeps ? new[] { "install", "--with-deps", "chromium" } : new[] { "install", "chromium" };
        Assert.Equal(0, Program.Main(install));

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 900 } });
        await page.AddInitScriptAsync(HelpSeen.Script);
        page.SetDefaultTimeout(30_000);

        await ClipPlayerTests.Session.OpenEditor(page);
        await page.Locator(".dock-tab[data-panel=text]").WaitForAsync(new() { Timeout = 60_000 });
        var tabs = page.Locator(".dock-tab");
        var before = await tabs.CountAsync();

        await page.Locator(".dock-tab[data-panel=text]").ClickAsync();
        await page.Locator(".dock-menu-btn[data-panel=text]").ClickAsync();
        await page.Locator(".dock-menu button", new() { HasTextString = "In a Window" }).ClickAsync();
        var bar = page.Locator(".dock-float-bar[data-panel=text]");
        await bar.WaitForAsync();
        Assert.Equal(before - 1, await tabs.CountAsync());
        var schematicBox = (await page.Locator(".dock-panel[data-panel=schematic]").BoundingBoxAsync())!;
        var started = (await bar.BoundingBoxAsync())!;
        Assert.True(started.X >= schematicBox.X + schematicBox.Width - 1 || started.Y >= schematicBox.Y + schematicBox.Height - 1,
            "The floating window starts over the schematic.");

        // NOTE: Drag the bar by the title to the middle of the schematic group, then release.
        await page.Mouse.MoveAsync((float)(started.X + 20), (float)(started.Y + started.Height / 2));
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync((float)(schematicBox.X + schematicBox.Width / 2), (float)(schematicBox.Y + schematicBox.Height / 2), new() { Steps = 8 });
        await page.ScreenshotAsync(new() { Path = Path.Combine(Path.GetTempPath(), "dock-float-1280.png") });
        await page.Mouse.UpAsync();

        await Assertions.Expect(page.Locator(".dock-float-bar")).ToHaveCountAsync(0);
        // NOTE: The schematic is no longer alone in its group, so it has a tab too.
        await Assertions.Expect(tabs).ToHaveCountAsync(before + 1);
        var group = page.Locator(".dock-tabs", new() { Has = page.Locator(".dock-tab[data-panel=schematic]") });
        await Assertions.Expect(group.Locator(".dock-tab")).ToHaveCountAsync(2);
    }

    static async Task HideAndRestoreCore()
    {
        var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
        var install = withDeps ? new[] { "install", "--with-deps", "chromium" } : new[] { "install", "chromium" };
        Assert.Equal(0, Program.Main(install));

        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 900 } });
        await page.AddInitScriptAsync(HelpSeen.Script);
        page.SetDefaultTimeout(30_000);

        await ClipPlayerTests.Session.OpenEditor(page);
        await page.Locator(".dock-tab[data-panel=text]").WaitForAsync(new() { Timeout = 60_000 });
        var schematic = page.Locator(".dock-panel[data-panel=schematic]");
        var before = (await schematic.BoundingBoxAsync())!.Width;

        // NOTE: The side strip has two groups, so the room stays with it until the last tab is hidden.
        await Hide("text", "Netlist");
        await Assertions.Expect(page.Locator(".dock-panel[data-panel=text]")).ToHaveCountAsync(0);

        await page.Locator("button.dock-panels").ClickAsync();
        await page.Locator(".dock-open[data-panel=text]").ClickAsync();
        await Assertions.Expect(page.Locator(".dock-panel[data-panel=text]")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".dock-panels-menu")).ToHaveCountAsync(0);

        foreach (var (panel, title) in new[] { ("text", "Netlist"), ("knobs", "Knobs"), ("clip", "Listen"), ("plots", "Plots"), ("results", "Results") })
        {
            await Hide(panel, title);
        }

        var after = (await schematic.BoundingBoxAsync())!.Width;
        Assert.True(after > before, $"The schematic was {before} px wide and is {after} px wide.");
        await page.ScreenshotAsync(new() { Path = Path.Combine(Path.GetTempPath(), "dock-hidden-1280.png") });

        await page.Locator("button.dock-panels").ClickAsync();
        await page.Locator(".dock-open[data-panel=text]").ClickAsync();
        Assert.True((await schematic.BoundingBoxAsync())!.Width < after);

        await page.SetViewportSizeAsync(390, 800);
        await page.ScreenshotAsync(new() { Path = Path.Combine(Path.GetTempPath(), "dock-390.png") });

        async Task Hide(string panel, string title)
        {
            await page.Locator($".dock-tab[data-panel={panel}]").ClickAsync();
            await page.Locator($".dock-close[aria-label='Hide {title}']").ClickAsync();
        }
    }
}
