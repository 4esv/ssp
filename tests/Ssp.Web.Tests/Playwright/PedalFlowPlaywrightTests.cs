using Microsoft.Playwright;
using Ssp.Web.Sharing;
using Xunit.Abstractions;

namespace Ssp.Web.Tests.Playwright;

// NOTE: #424: each library pedal opens from the gallery, runs, answers a knob, takes an edit, and shares a link that opens the same
// circuit again, on a 375x812 touch phone and on a 1280x800 desktop. The test shares one browser and runs the ten cases in turn.
// Not covered: the clip, and add and delete of a part. Each is its own step in the issue and waits for its own test.
[Collection(PlaywrightCollection.Name)]
public class PedalFlowPlaywrightTests(PedalFlowPlaywrightTests.BrowserFixture fixture, ITestOutputHelper output) : IClassFixture<PedalFlowPlaywrightTests.BrowserFixture>
{
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    // NOTE: #449: a link to a pedal after a one-value edit opened in 22 s (distortion-rat) to 145 s (fuzz-muff), and the page did not
    // answer while it opened. The editor placed the parts from nothing. Now a netlist with the parts and nodes of a library circuit
    // opens with its hand layout.
    static readonly TimeSpan FewSeconds = TimeSpan.FromSeconds(10);

    public static IEnumerable<object[]> Pedals() =>
        new[] { "clean-boost", "overdrive-808", "distortion-rat", "fuzz-face-si", "fuzz-muff" }.Select(p => new object[] { p });

    // The edit of step 4: the first resistor value changes to 47k (or to 33k when it is 47k).
    static string Edited(string netlist) =>
        new System.Text.RegularExpressions.Regex(@"^(R(?!V|id\b|p\b|out\b)\w*\s+\S+\s+\S+\s+)(\S+)", System.Text.RegularExpressions.RegexOptions.Multiline)
            .Replace(netlist, m => m.Groups[1].Value + (m.Groups[2].Value == "47k" ? "33k" : "47k"), 1);

    [PlaywrightTheory]
    [MemberData(nameof(Pedals))]
    public async Task A_shared_link_of_an_edited_pedal_opens_in_a_few_seconds(string pedal)
    {
        var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;
        var edited = Edited(File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "library", pedal + ".cir")));
        // NOTE: The app loads once before the clock starts, so the time is the open of the link and not the download.
        var (warm, warmPage, _) = await Open(false, baseUrl + "gallery");
        await warmPage.Locator("main.app li img").First.WaitForAsync();
        await warm.DisposeAsync();

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (context, page, errors) = await Open(false, baseUrl + "editor#" + ShareCodec.Encode(edited));
        await using var _ = context;
        await page.Locator("rect.part").First.WaitForAsync(new() { Timeout = 180_000, State = WaitForSelectorState.Attached });
        // NOTE: The page answers: a script runs only when the main thread is free.
        await page.EvaluateAsync("() => new Promise(r => setTimeout(r, 0))");
        clock.Stop();
        output.WriteLine($"{pedal}: the edited link opened in {clock.Elapsed.TotalSeconds:0.0} s.");
        await Assertions.Expect(page.Locator("textarea[aria-label=Netlist]")).ToHaveValueAsync(edited);
        Assert.True(errors.Count == 0, $"{pedal}: console errors: {string.Join(" | ", errors)}");
        Assert.True(clock.Elapsed < FewSeconds, $"{pedal}: the edited link opened in {clock.Elapsed.TotalSeconds:0.0} s, more than {FewSeconds.TotalSeconds} s.");
    }

    public static IEnumerable<object[]> Cases() =>
        from pedal in new[] { "clean-boost", "overdrive-808", "distortion-rat", "fuzz-face-si", "fuzz-muff" }
        from device in new[] { "phone", "desktop" }
        select new object[] { pedal, device };

    /// <summary>Runs only when SSP_BASE_URL names a served copy of the published site.</summary>
    public sealed class PlaywrightTheoryAttribute : TheoryAttribute
    {
        public PlaywrightTheoryAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)))
                Skip = $"{PlaywrightFactAttribute.BaseUrlVariable} is not set. Run scripts/playwright.sh.";
        }
    }

    public sealed class BrowserFixture : IAsyncLifetime
    {
        public IPlaywright? Playwright { get; private set; }
        public IBrowser? Browser { get; private set; }

        public async Task InitializeAsync()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable))) return;
            var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
            Assert.Equal(0, Microsoft.Playwright.Program.Main(withDeps ? ["install", "--with-deps", "chromium"] : ["install", "chromium"]));
            Playwright = await Microsoft.Playwright.Playwright.CreateAsync();
            Browser = await Playwright.Chromium.LaunchAsync();
        }

        public async Task DisposeAsync()
        {
            if (Browser is not null) await Browser.DisposeAsync();
            Playwright?.Dispose();
        }
    }

    [PlaywrightTheory]
    [MemberData(nameof(Cases))]
    public Task The_pedal_flow_works(string pedal, string device) => Core(pedal, device == "phone").WaitAsync(Limit);

    [PlaywrightFact]
    public async Task The_address_bar_keeps_the_link_after_Share_following_an_edit()
    {
        var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;
        var (context, page, _) = await Open(false, baseUrl + "gallery");
        await using var _ = context;
        await page.Locator("ul.gallery li[data-file='clean-boost.cir'] a").ClickAsync();
        await page.Locator("rect.part").First.WaitForAsync();
        await page.Locator(".dock-tab[data-panel=text]").ClickAsync();
        var area = page.Locator("textarea[aria-label=Netlist]");
        var edited = (await area.InputValueAsync()).Replace("\n", "\n* edited\n", StringComparison.Ordinal);
        await area.FillAsync(edited);
        await page.Locator("button.export-toggle").ClickAsync();
        await page.Locator("button.share").ClickAsync();
        await Assertions.Expect(page.Locator(".toolbar-status")).ToHaveTextAsync("Link copied.");
        // NOTE: The save of the edit lands 500 ms after it. Wait past it.
        await Task.Delay(2000);
        Assert.Equal(edited, ShareCodec.Decode(page.Url[(page.Url.IndexOf('#') + 1)..]));
    }

    async Task<(IBrowserContext Context, IPage Page, List<string> Errors)> Open(bool phone, string url)
    {
        var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;
        var context = await fixture.Browser!.NewContextAsync(phone
            ? new() { HasTouch = true, IsMobile = true, ViewportSize = new() { Width = 375, Height = 812 } }
            : new() { ViewportSize = new() { Width = 1280, Height = 800 } });
        await context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, m) => { if (m.Type == "error") errors.Add("console: " + m.Text); };
        page.PageError += (_, e) => errors.Add("page: " + e);
        await page.AddInitScriptAsync(HelpSeen.Script);
        page.SetDefaultTimeout(60_000);
        // NOTE: The test server has no fallback to the app shell, so a route that the app owns serves the shell.
        foreach (var route in new[] { "editor", "gallery" })
            await page.RouteAsync(baseUrl + route, async r => await r.FulfillAsync(new() { Response = await r.FetchAsync(new() { Url = baseUrl }) }));
        await page.GotoAsync(url);
        return (context, page, errors);
    }

    async Task Core(string pedal, bool phone)
    {
        var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;
        var tag = $"{pedal}/{(phone ? "phone" : "desktop")}";
        var shots = Environment.GetEnvironmentVariable("SSP_SHOTS");
        var (context, page, errors) = await Open(phone, baseUrl + "gallery");
        await using var _ = context;

        async Task Press(ILocator target)
        {
            if (phone) await target.TapAsync(); else await target.ClickAsync();
        }

        // NOTE: A phone opens a panel over the canvas from the bar, and a desktop has the panel as a tab.
        async Task Panel(string id)
        {
            if (phone)
            {
                var button = page.Locator($".panel-bar button[data-panel={id}]");
                if (await button.GetAttributeAsync("aria-pressed") != "true") await button.TapAsync();
                await Assertions.Expect(button).ToHaveAttributeAsync("aria-pressed", "true");
            }
            else await page.Locator($".dock-tab[data-panel={id}]").ClickAsync();
        }

        async Task AssertClean(string step)
        {
            Assert.True(await page.Locator("#blazor-error-ui").IsHiddenAsync(), $"{tag}: #blazor-error-ui shows after {step}.");
            Assert.True(errors.Count == 0, $"{tag}: console errors after {step}: {string.Join(" | ", errors)}");
        }

        async Task RunAndCheck(string step)
        {
            await Press(page.Locator("button.run"));
            await Panel("results");
            await page.Locator(".dock-panel[data-panel=results] table.voltages tbody tr").First.WaitForAsync();
            Assert.Equal(0, await page.Locator(".dock-panel[data-panel=results] .run-failed, .run-errors").CountAsync());
            Assert.Equal(0, await page.Locator(".dock-panel[data-panel=results] li.error").CountAsync());
            await AssertClean(step);
        }

        // NOTE: The signature of the frequency plot: the path of each curve.
        async Task<string> Plot()
        {
            await Panel("plots");
            var paths = page.Locator(".dock-panel[data-panel=plots] section.bode svg path");
            await paths.First.WaitForAsync();
            return string.Join("|", await paths.EvaluateAllAsync<string[]>("ps => ps.map(p => p.getAttribute('d') ?? '')"));
        }

        // 1. Open the pedal from the gallery.
        await Press(page.Locator($"ul.gallery li[data-file='{pedal}.cir'] a"));
        await page.Locator(".schematic[data-view]").WaitForAsync();
        await page.Locator("rect.part").First.WaitForAsync();
        Assert.EndsWith("editor#" + pedal, page.Url);
        var library = File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "library", pedal + ".cir"));
        await Assertions.Expect(page.Locator("textarea[aria-label=Netlist]")).ToHaveValueAsync(library);
        await AssertClean("opening from the gallery");

        // 2. Run.
        await RunAndCheck("Run");
        var rows = await page.Locator(".dock-panel[data-panel=results] table.voltages tbody tr").CountAsync();
        Assert.True(rows > 0, $"{tag}: the results table is empty.");

        // 3. Turn each knob and the plot changes.
        await Panel("knobs");
        var sliders = page.Locator(".dock-panel[data-panel=knobs] .knob input[type=range]");
        var count = await sliders.CountAsync();
        Assert.True(count > 0, $"{tag}: the pedal shows no knob.");
        for (var i = 0; i < count; i++)
        {
            var before = await Plot();
            await Panel("knobs");
            var slider = page.Locator(".dock-panel[data-panel=knobs] .knob input[type=range]").Nth(i);
            var at = double.Parse(await slider.InputValueAsync(), System.Globalization.CultureInfo.InvariantCulture);
            var to = at < 0.5 ? 0.9 : 0.1;
            await slider.EvaluateAsync("(s, v) => { s.value = v; s.dispatchEvent(new Event('input', { bubbles: true })); }", to);
            var changed = false;
            for (var wait = 0; wait < 60 && !changed; wait++)
            {
                await Task.Delay(250);
                changed = await Plot() != before;
                if (!changed) await Panel("knobs");
            }
            output.WriteLine($"{tag}: knob {i + 1} of {count} {at:0.##} -> {to}: plot changed {changed}");
            Assert.True(changed, $"{tag}: knob {i + 1} of {count}, moved from {at} to {to}, leaves the frequency plot as it was.");
        }
        await AssertClean("the knobs");

        // 4. Edit a value, then Run again.
        await Panel("text");
        var area = page.Locator("textarea[aria-label=Netlist]");
        var text = await area.InputValueAsync();
        var edited = new System.Text.RegularExpressions.Regex(@"^(R(?!V|id\b|p\b|out\b)\w*\s+\S+\s+\S+\s+)(\S+)", System.Text.RegularExpressions.RegexOptions.Multiline)
            .Replace(text, m => m.Groups[1].Value + (m.Groups[2].Value == "47k" ? "33k" : "47k"), 1);
        Assert.NotEqual(text, edited);
        await area.FillAsync(edited);
        await Assertions.Expect(area).ToHaveValueAsync(edited);
        await RunAndCheck("the edit and Run");
        if (shots is not null) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"pedal-flow-{pedal}-{(phone ? "phone" : "desktop")}.png") });

        // 5. Copy the share link, open it in a fresh context, and the same circuit loads.
        await Press(page.Locator("button.export-toggle"));
        await Press(page.Locator("button.share"));
        await Assertions.Expect(page.Locator(".toolbar-status")).ToHaveTextAsync("Link copied.");
        var link = await page.EvaluateAsync<string>("() => navigator.clipboard.readText()");
        Assert.StartsWith(baseUrl + "editor#", link);
        var shared = ShareCodec.Decode(link[(link.IndexOf('#') + 1)..]);
        Assert.Equal(edited, shared);
        var (other, fresh, freshErrors) = await Open(phone, link);
        await using var __ = other;
        await fresh.Locator("rect.part").First.WaitForAsync(new() { Timeout = 30_000, State = WaitForSelectorState.Attached });
        if (phone) await fresh.Locator(".panel-bar button[data-panel=text]").TapAsync();
        await Assertions.Expect(fresh.Locator("textarea[aria-label=Netlist]")).ToHaveValueAsync(edited);
        await Assertions.Expect(fresh.Locator("#blazor-error-ui")).ToBeHiddenAsync();
        Assert.True(freshErrors.Count == 0, $"{tag}: console errors in the fresh context: {string.Join(" | ", freshErrors)}");
    }
}
