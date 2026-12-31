using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

/// <summary>What the editor says while a circuit is not finished: plain words, and the next step on the sheet.</summary>
public class UnfinishedCircuitTests : BunitContext
{
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
    readonly ManualTimeProvider time = new();

    public UnfinishedCircuitTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<TimeProvider>(time);
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
    }

    IRenderedComponent<Editor> Type(string netlist)
    {
        var page = Render<Editor>();
        Edit(page, netlist);
        return page;
    }

    void Edit(IRenderedComponent<Editor> page, string netlist)
    {
        page.Find("textarea").Input(netlist);
        time.Advance(TimeSpan.FromMilliseconds(100));
        time.Advance(TimeSpan.FromMilliseconds(250));
    }

    [Theory]
    [InlineData("")]
    [InlineData("* schematic\n")]
    public void AnEmptySheetIsNotAFailure(string netlist)
    {
        var page = Type(netlist);

        Assert.Equal("", page.Find(".live-state").TextContent);
        Assert.Empty(page.FindAll(".live-failed"));

        page.Find("button.run").Click();
        page.WaitForAssertion(() => Assert.Contains("Nothing to run yet. Tap a part in the palette to start.", page.Find(".run-errors").TextContent), Wait);
        Assert.DoesNotContain("title line", page.Markup);
    }

    [Theory]
    [InlineData("* t\nV1 in a DC 0 AC 1\nR1 in out 1k\nR2 out a 2k\n", "Choose Ground, then tap a pin.")]
    [InlineData("* t\n* ssp:output out\nR1 in out 1k\nR2 out 0 2k\nR3 in 0 1k\n", "The circuit has no input. Add a Jack in from the palette.")]
    [InlineData("* t\nV1 in 0 DC 0 AC 1\nR1 in 0 1k\n", "Tap the pin where the sound comes out, then tap Jack out.")]
    [InlineData("* t\n* ssp:input in\n* ssp:output out\nV1 in 0 DC 0 AC 1\nR1 in a 4k\nR2 a 0 1k\n", "The pin of the Jack out is gone.")]
    [InlineData("* t\n* ssp:input in\n* ssp:output out\nV2 vcc 0 9\nR1 vcc out 4k\nR2 out 0 1k\n", "The pin of the Jack in is gone.")]
    [InlineData("* t\nV1 in 0 DC 0 AC 1\nC1 in out 1u\nC2 out 0 1u\n", "C1 pin 2 has no path to ground for direct current.")]
    public void AnUnfinishedCircuitSaysTheNextStep(string netlist, string says)
    {
        var page = Type(netlist);

        page.WaitForAssertion(() => Assert.Contains(says, page.Find(".live-failed").TextContent), Wait);
        Assert.Equal("Not ready", page.Find(".live-state").TextContent);
        Assert.DoesNotContain("last good run", page.Find(".live-failed").TextContent);
        // NOTE: A problem that is marked on a part has its own line on the canvas. Any other one shows in full over the canvas.
        if (page.FindAll(".problem-item").Count == 0) Assert.Contains(says, page.Find(".schematic-hint").TextContent);

        page.Find("button.run").Click();
        page.WaitForAssertion(() => Assert.Contains(says, page.Find(".run-errors").TextContent), Wait);
        Assert.DoesNotContain("ssp:", page.Find(".run-errors").TextContent);
    }

    [Fact]
    public void AnEditTakesAwayTheErrorsOfTheLastRun()
    {
        var page = Type("* t\nR1 in out 1k\n");
        page.Find("button.run").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".run-errors")), Wait);

        page.Find("textarea").Input("* t\nR1 in out 1k\nR2 out 0 1k\n");

        Assert.Empty(page.FindAll(".run-errors"));
    }
}
