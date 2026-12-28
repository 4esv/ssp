using System.Text.Json;
using Microsoft.Playwright;
using Ssp.Core.Audio;
using Xunit.Abstractions;

namespace Ssp.Web.Tests.Playwright;

/// <summary>Plays a clip through the circuit in the editor of the published site.</summary>
/// <remarks>
/// NOTE: The browser renders at about 0.29x real time (docs/benchmarks.md). The tests use a short upload where they can.
/// </remarks>
[Collection(PlaywrightCollection.Name)]
public class ClipPlayerTests(ITestOutputHelper output)
{
    internal const int UploadFrames = 11_025;
    internal const int UploadRate = 44_100;
    internal const string Output = "() => globalThis.sspClipBuffer ? { length: globalThis.sspClipBuffer.length, rate: globalThis.sspClipBuffer.sampleRate } : null";

    static int CabFrames => Wav.Read(File.OpenRead(Path.Combine(RepoPaths.Root, "models", "ir", "cab-1x12.wav"))).Channels[0].Length;

    [PlaywrightFact]
    public async Task RunPlaysTheBundledClipAfterTheAnalyses()
    {
        var clip = Wav.Read(File.OpenRead(Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "Audio", "clip.wav")));
        await using var session = await Session.Start(output);

        await Session.Fill(session.Page, Clipper);
        await session.Page.GetByRole(AriaRole.Button, new() { Name = "Run", Exact = true }).ClickAsync();
        await session.Page.Locator(".dock-tab[data-panel=results]").ClickAsync();
        await Assertions.Expect(session.Page.Locator("table.voltages")).ToBeVisibleAsync(new() { Timeout = 120_000 });
        await session.Page.WaitForFunctionAsync("() => globalThis.sspClipBuffer", null, new() { Timeout = 180_000 });

        var buffer = await session.Page.EvaluateAsync<JsonElement>(Output);
        Assert.Equal(clip.Channels[0].Length + CabFrames - 1, buffer.GetProperty("length").GetInt32());
        Assert.Equal(clip.SampleRate, buffer.GetProperty("rate").GetInt32());
    }

    [PlaywrightFact]
    public async Task UploadedWavIsRenderedAndPlayed()
    {
        await using var session = await Session.Start(output);
        // NOTE: The netlist and the player are tabs of one strip.
        await Session.Fill(session.Page, Clipper);
        await session.Page.Locator(".dock-tab[data-panel=clip]").ClickAsync();

        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player .sample-select").SelectOptionAsync("__load");
        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player input[type=file]").SetInputFilesAsync(new FilePayload
        {
            Name = "sine.wav",
            MimeType = "audio/wav",
            Buffer = Sine(),
        });
        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player button.clip-play").ClickAsync();
        await session.Page.WaitForFunctionAsync("() => globalThis.sspClipBuffer", null, new() { Timeout = 180_000 });

        var buffer = await session.Page.EvaluateAsync<JsonElement>(Output);
        Assert.Equal(UploadFrames + CabFrames - 1, buffer.GetProperty("length").GetInt32());
        Assert.Equal(UploadRate, buffer.GetProperty("rate").GetInt32());
    }

    [PlaywrightFact]
    public async Task SecondPlayOfAnUnchangedCircuitStartsAudioWithin200Ms()
    {
        await using var session = await Session.Start(output);
        // NOTE: The page records the time of each click and of each AudioBufferSourceNode.start call on one clock.
        await session.Page.EvaluateAsync("""
            () => {
                globalThis.sspClicks = [];
                globalThis.sspStarts = [];
                document.addEventListener('click', () => globalThis.sspClicks.push(performance.now()), true);
                const start = AudioBufferSourceNode.prototype.start;
                AudioBufferSourceNode.prototype.start = function (...args) {
                    globalThis.sspStarts.push(performance.now());
                    return start.apply(this, args);
                };
            }
            """);
        await Session.Fill(session.Page, Clipper);
        await session.Page.Locator(".dock-tab[data-panel=clip]").ClickAsync();
        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player .sample-select").SelectOptionAsync("__load");
        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player input[type=file]").SetInputFilesAsync(new FilePayload
        {
            Name = "sine.wav",
            MimeType = "audio/wav",
            Buffer = Sine(),
        });
        var play = session.Page.Locator(".dock-panel[data-panel=clip] .clip-player button.clip-play");

        await play.ClickAsync();
        await session.Page.WaitForFunctionAsync("() => globalThis.sspStarts.length >= 1", null, new() { Timeout = 180_000 });
        await session.Page.WaitForFunctionAsync("() => !document.querySelector('.dock-panel[data-panel=clip] .clip-play').disabled");
        await play.ClickAsync();
        await session.Page.WaitForFunctionAsync("() => globalThis.sspStarts.length >= 2", null, new() { Timeout = 10_000 });

        var times = await session.Page.EvaluateAsync<JsonElement>("() => ({ clicks: globalThis.sspClicks.slice(-2), starts: globalThis.sspStarts })");
        var clicks = times.GetProperty("clicks").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        var starts = times.GetProperty("starts").EnumerateArray().Select(e => e.GetDouble()).ToArray();
        var first = starts[0] - clicks[0];
        var second = starts[1] - clicks[1];
        output.WriteLine($"first Play: {first:0} ms, second Play: {second:0} ms");

        Assert.True(second < 200, $"The second Play started audio after {second:0} ms. The first took {first:0} ms.");
    }

    [PlaywrightFact]
    public async Task DownloadIsAWavFileThatWavReadAccepts()
    {
        await using var session = await Session.Start(output);
        // NOTE: The netlist and the player are tabs of one strip.
        await Session.Fill(session.Page, Clipper);
        await session.Page.Locator(".dock-tab[data-panel=clip]").ClickAsync();
        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player .sample-select").SelectOptionAsync("__load");
        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player input[type=file]").SetInputFilesAsync(new FilePayload
        {
            Name = "sine.wav",
            MimeType = "audio/wav",
            Buffer = Sine(),
        });
        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player button.clip-play").ClickAsync();
        await session.Page.WaitForFunctionAsync("() => globalThis.sspClipBuffer", null, new() { Timeout = 180_000 });

        var download = await session.Page.RunAndWaitForDownloadAsync(
            () => session.Page.Locator(".dock-panel[data-panel=clip] .clip-player .clip-download").ClickAsync());
        var path = await download.PathAsync();
        var wav = Wav.Read(File.OpenRead(path!));

        Assert.EndsWith(".wav", download.SuggestedFilename);
        Assert.Equal(UploadRate, wav.SampleRate);
        Assert.Equal(UploadFrames + CabFrames - 1, wav.Channels[0].Length);
        Assert.Contains(wav.Channels[0], sample => sample != 0);
    }

    [PlaywrightFact]
    public async Task TheSweepThroughTheRcLowPassFallsAboveTheCorner()
    {
        await using var session = await Session.Start(output);
        // NOTE: The starter has no ssp:input node, and a render needs one. The test adds the two directives to the RC low-pass.
        var starter = File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "fixtures", "rc-lowpass.cir"));
        await Session.Fill(session.Page, "* ssp:input in\n* ssp:output out\n" + starter);
        await session.Page.Locator(".dock-tab[data-panel=clip]").ClickAsync();
        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player .sample-select").SelectOptionAsync("sweep");
        Assert.Equal("Sweep 20 Hz-20 kHz (2 s)", await session.Page.Locator(".dock-panel[data-panel=clip] .sample-select option:checked").InnerTextAsync());

        await session.Page.Locator(".dock-panel[data-panel=clip] .clip-player button.clip-play").ClickAsync();
        try
        {
            await session.Page.WaitForFunctionAsync("() => globalThis.sspClipBuffer", null, new() { Timeout = 90_000 });
        }
        catch (TimeoutException)
        {
            Assert.Fail("No output in 90 s. Status: " + await session.Page.Locator(".dock-panel[data-panel=clip] .clip-status").InnerTextAsync());
        }
        var rate = (await session.Page.EvaluateAsync<JsonElement>(Output)).GetProperty("rate").GetInt32();
        var samples = (await session.Page.EvaluateAsync<double[]>("() => Array.from(globalThis.sspClipBuffer.getChannelData(0))"));

        // NOTE: The sweep is logarithmic over 2 s, so the time of a frequency is 2 s * ln(f / 20) / ln(1000).
        double Level(double hz)
        {
            var centre = (int)(rate * 2.0 * Math.Log(hz / 20) / Math.Log(1000));
            var window = samples.Skip(centre - rate / 40).Take(rate / 20).ToArray();
            return 20 * Math.Log10(Math.Sqrt(window.Sum(x => x * x) / window.Length));
        }
        var below = Level(500);
        var above = Level(8000);
        output.WriteLine($"500 Hz {below:0.0} dB, 8 kHz {above:0.0} dB, corner 1.59 kHz");

        Assert.True(below - above > 10, $"The output at 8 kHz is {below - above:0.0} dB below the output at 500 Hz. The corner is 1.59 kHz.");
    }

    static string Clipper => File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "fixtures", "clipper-bjt-si.cir"));

    internal static byte[] Sine()
    {
        var samples = new double[UploadFrames];
        for (var i = 0; i < samples.Length; i++) samples[i] = 0.3 * Math.Sin(2 * Math.PI * 440 * i / UploadRate);
        using var stream = new MemoryStream();
        Wav.Write(stream, new WavData(UploadRate, [samples]), 16);
        return stream.ToArray();
    }

    internal sealed class Session : IAsyncDisposable
    {
        readonly IPlaywright playwright;
        readonly IBrowser browser;
        public IPage Page { get; }

        Session(IPlaywright playwright, IBrowser browser, IPage page) => (this.playwright, this.browser, Page) = (playwright, browser, page);

        public static async Task<Session> Start(ITestOutputHelper output, string[]? browserArgs = null)
        {
            var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
            var install = withDeps ? new[] { "install", "--with-deps", "chromium" } : new[] { "install", "chromium" };
            Assert.Equal(0, Microsoft.Playwright.Program.Main(install));

            var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
            var browser = await playwright.Chromium.LaunchAsync(new() { Args = browserArgs });
            var page = await browser.NewPageAsync(new() { ViewportSize = new() { Width = 1280, Height = 900 } });
            await page.AddInitScriptAsync(HelpSeen.Script);
            page.Console += (_, message) => output.WriteLine("console: " + message.Text);
            page.PageError += (_, error) => output.WriteLine("page error: " + error);
            await OpenEditor(page);
            return new Session(playwright, browser, page);
        }

        /// <summary>Shows a panel on a desktop: its tab, or its line in the Panels menu when the panel is closed.</summary>
        public static async Task Panel(IPage page, string id)
        {
            var tab = page.Locator($".dock-tab[data-panel={id}]");
            if (await tab.CountAsync() == 0)
            {
                await page.Locator("button.dock-panels").ClickAsync();
                await page.Locator($".dock-open[data-panel={id}]").ClickAsync();
            }
            else await tab.ClickAsync();
        }

        /// <summary>Puts a netlist in the Netlist panel.</summary>
        public static async Task Fill(IPage page, string netlist)
        {
            await Panel(page, "text");
            await page.Locator("textarea[aria-label=Netlist]").FillAsync(netlist);
        }

        /// <summary>Opens the editor of the served site and waits for the dock layout.</summary>
        public static async Task OpenEditor(IPage page)
        {
            var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;

            // NOTE: The test server has no fallback to index.html, so the test serves it for the editor route.
            await page.RouteAsync(baseUrl + "editor", async route =>
                await route.FulfillAsync(new() { Response = await route.FetchAsync(new() { Url = baseUrl }) }));
            // NOTE: #486: the load event waits for each file of the page, also the stylesheet from another site. Do not wait for it here,
            // because a file that stalls then fails the test before the retry below. One reload gets the files again.
            await page.GotoAsync(baseUrl + "editor", new() { WaitUntil = WaitUntilState.Commit });
            try
            {
                await page.Locator(".dock-layout").WaitForAsync(new() { Timeout = 30_000 });
            }
            catch (TimeoutException)
            {
                await page.ReloadAsync(new() { WaitUntil = WaitUntilState.Commit });
                await page.Locator(".dock-layout").WaitForAsync(new() { Timeout = 60_000 });
            }
        }

        public async ValueTask DisposeAsync()
        {
            await browser.DisposeAsync();
            playwright.Dispose();
        }
    }
}
