using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Core;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

public class LiveRunTests : BunitContext
{
    // NOTE: #399: the host runs a real solve, which can take more than the 1 s bUnit default on a slow runner.
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    readonly ManualTimeProvider time = new();
    readonly GatedHost host = new();

    public LiveRunTests()
    {
        Services.AddSingleton<TimeProvider>(time);
        Services.AddSingleton<ISimulationHost>(host);
    }

    static string Fixture(string name) => File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "fixtures", name));

    sealed class GatedHost : ISimulationHost
    {
        readonly InProcessSimulationHost inner = new();
        public int Runs;
        public TaskCompletionSource? Gate;

        public async Task<RunResult> Run(string netlist, RunOptions options)
        {
            Interlocked.Increment(ref Runs);
            var gate = Gate;
            if (gate is not null) await gate.Task;
            return await inner.Run(netlist, options);
        }

        public Task<double[]> Render(string netlist, double[] input, int sampleRate, int oversample) => inner.Render(netlist, input, sampleRate, oversample);
        public Task<SweepResult> Sweep(string netlist, string reference, IReadOnlyList<double> values, RunOptions options) => inner.Sweep(netlist, reference, values, options);
        public Task<IReadOnlyList<string>> Versions() => inner.Versions();
    }

    async Task<IRenderedComponent<Editor>> Page(string netlist)
    {
        var page = Render<Editor>();
        await Type(page, netlist);
        return page;
    }

    // NOTE: #486: Input returns before the page has the text when the renderer is busy. The debounce timer then starts after the
    // test moves the clock, and nothing fires it. Wait until the page has the text.
    static Task Type(IRenderedComponent<Editor> page, string netlist) => page.Find("textarea").InputAsync(netlist);

    static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task OneRunForABurstOfEdits()
    {
        var page = await Page(Fixture("divider-basic.cir"));
        await Type(page, "* a\n" + Fixture("divider-basic.cir"));
        time.Advance(TimeSpan.FromMilliseconds(200));
        await Type(page, "* ab\n" + Fixture("divider-basic.cir"));
        time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(0, host.Runs);

        time.Advance(Debounce);

        page.WaitForAssertion(() => Assert.Equal(1, host.Runs), Wait);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".voltages tbody tr")), Wait);
        Assert.Equal(["1 V", "667 mV"], page.FindAll(".schematic-pins .net-voltage").Select(l => l.TextContent));
    }

    // NOTE: #486: the renderer can still be busy with the last render when the debounce ends. The run then starts after Advance returns.
    [Fact]
    public async Task ARunThatStartsLateFinishes()
    {
        var page = await Page(Fixture("divider-basic.cir"));
        using var busy = new ManualResetEventSlim();
        using var free = new ManualResetEventSlim();
        var render = Task.Run(() => page.InvokeAsync(() =>
        {
            busy.Set();
            free.Wait();
        }));
        busy.Wait();
        time.Advance(Debounce);
        free.Set();
        await render;

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".voltages tbody tr")), Wait);
    }

    [Fact]
    public async Task StaleWhileSolving()
    {
        var page = await Page(Fixture("divider-basic.cir"));
        Assert.Single(page.FindAll(".live-state.stale"));
        host.Gate = new TaskCompletionSource();

        time.Advance(Debounce);
        page.WaitForAssertion(() => Assert.Equal(1, host.Runs), Wait);
        Assert.Single(page.FindAll(".live-state.stale"));

        host.Gate.SetResult();
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".live-state.stale")), Wait);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".voltages tbody tr")), Wait);
    }

    [Fact]
    public async Task FailedSolveKeepsLastGoodResultStale()
    {
        var page = await Page(Fixture("divider-basic.cir"));
        time.Advance(Debounce);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".voltages tbody tr")), Wait);
        var good = page.Find(".voltages").TextContent;

        await Type(page, "R1 in\n");
        time.Advance(Debounce);

        // The page is stale from the edit, so only the failed-solve marker shows that the solve finished.
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".live-failed")), Wait);
        page.WaitForAssertion(() => Assert.Single(page.FindAll(".live-state.stale")), Wait);
        // This compares with a snapshot taken before the edit, so one read is enough.
        Assert.Equal(good, page.Find(".voltages").TextContent);
    }
}
