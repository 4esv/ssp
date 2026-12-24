using Microsoft.Playwright;

namespace Ssp.Web.Tests.Playwright;

// NOTE: #460: about 25 parts do not fit on a phone, so the palette has a search box and groups. Both lead to the op-amp with no scroll,
// and one tap adds it.
public partial class TouchPlaywrightTests
{
    [PlaywrightFact]
    public Task A_finger_finds_the_opamp_by_search_and_by_group() => GroupsCore().WaitAsync(Limit);

    async Task GroupsCore()
    {
        await using var phone = await Phone.Open();
        var page = phone.Page;
        await page.SetViewportSizeAsync(375, 812);
        await page.Locator("button[data-action=new]").TapAsync();
        var opamp = page.Locator(".palette-item[data-kind=opamp5]");
        var find = page.GetByRole(AriaRole.Searchbox, new() { Name = "Find a part" });
        await Assertions.Expect(opamp).ToBeHiddenAsync();

        async Task InView(ILocator target, string name)
        {
            await target.WaitForAsync();
            var box = (await target.BoundingBoxAsync())!;
            output.WriteLine($"{name}: {box.X:0},{box.Y:0} {box.Width:0.#} x {box.Height:0.#}");
            Assert.True(box.X >= 0 && box.X + box.Width <= 375 && box.Y >= 0 && box.Y + box.Height <= 812, $"{name} is not in view.");
            Assert.True(box.Width >= Finger - 0.5 && box.Height >= Finger - 0.5, $"{name} is {box.Width:0.#} x {box.Height:0.#} px.");
        }

        async Task Add(string how, int count)
        {
            await InView(opamp, "Op-amp by " + how);
            await opamp.TapAsync();
            await page.Locator($"svg.schematic-pins rect.part[data-ref=X{count}]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        }

        async Task Shot(string name) => output.WriteLine($"SHOT {name} {Convert.ToBase64String(await page.ScreenshotAsync(new() { Type = ScreenshotType.Jpeg, Quality = 60, Scale = ScreenshotScale.Css }))}");
        await Shot("open");
        await InView(find, "search box");
        await find.FillAsync("op-amp");
        await Assertions.Expect(page.Locator(".palette-item[data-kind]:visible")).ToHaveCountAsync(1);
        await Add("search", 1);
        await Shot("search");

        var ics = page.GetByRole(AriaRole.Button, new() { Name = "ICs", Exact = true });
        await InView(ics, "ICs");
        await ics.TapAsync();
        await Assertions.Expect(find).ToHaveValueAsync("");
        await Assertions.Expect(ics).ToHaveAttributeAsync("aria-pressed", "true");
        await Add("group", 2);

        var canvas = (await page.Locator(".schematic-editor .schematic").BoundingBoxAsync())!;
        output.WriteLine($"canvas {canvas.Width:0} x {canvas.Height:0}");
        await Shot("group");
        await page.SetViewportSizeAsync(812, 375);
        await page.WaitForTimeoutAsync(500);
        await Shot("landscape");
        await page.SetViewportSizeAsync(1456, 797);
        await page.WaitForTimeoutAsync(500);
        await Shot("wide");
        await find.FillAsync("zzz");
        await Shot("none");
        await page.SetViewportSizeAsync(375, 812);
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > 375"), "The page scrolls sideways.");
    }
}
