using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Web.Components;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

public class KnobUndoTests : BunitContext
{
    readonly ManualTimeProvider time = new();

    public KnobUndoTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<TimeProvider>(time);
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
    }

    static string Text(IRenderedComponent<Editor> page) => page.Find("textarea").GetAttribute("value")!;

    void Turn(IRenderedComponent<Editor> page, string position)
    {
        page.Find(".knobs input[type=range]").Input(position);
        time.Advance(Knobs.DefaultDebounce + TimeSpan.FromMilliseconds(1));
        page.WaitForAssertion(() => Assert.Contains("* ssp:knob RV1 log " + position, Text(page)), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void ASliderMoveIsOneUndoAndKeepsTheEditsBeforeIt()
    {
        var page = Render<Editor>();
        page.Find("textarea").Input(File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "fixtures", "pot-lowpass.cir")).ReplaceLineEndings("\n"));
        time.Advance(TimeSpan.FromMilliseconds(100));
        var start = Text(page);
        page.Find("button.palette-item[data-kind=\"resistor\"]").Click();
        page.WaitForAssertion(() => Assert.NotEqual(start, Text(page)));
        var edited = Text(page);

        Turn(page, "0.9");
        Turn(page, "0.2");

        page.Find("button.undo").Click();
        Assert.Contains("* ssp:knob RV1 log 0.9", Text(page));
        page.Find("button.undo").Click();
        Assert.Equal(edited, Text(page));
        page.Find("button.undo").Click();
        Assert.Equal(start, Text(page));
        page.Find("button.redo").Click();
        page.Find("button.redo").Click();
        Assert.Contains("* ssp:knob RV1 log 0.9", Text(page));
    }
}
