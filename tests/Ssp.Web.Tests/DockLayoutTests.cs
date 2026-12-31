using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Web.Docking;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

public class DockLayoutTests : BunitContext
{
    const string Key = "ssp.dock.editor.v3";

    const string DefaultTree =
        "row(0.7 tabs(schematic*), 0.3 column(0.38 tabs(clip*, knobs, text), 0.62 tabs(plots*, results))) " +
        "closed(amp, monitor, compare, calculators, dc)";

    // NOTE: The panels that a first circuit needs. The others are in the Panels menu.
    static readonly string[] Shown = ["clip", "knobs", "plots", "results", "schematic", "text"];

    static readonly string[] Panels = ["amp", "calculators", "clip", "compare", "dc", "knobs", "monitor", "plots", "results", "schematic", "text"];

    static IRenderedComponent<Editor> Open(BunitContext context, string? saved)
    {
        context.Services.AddSingleton<TimeProvider>(new ManualTimeProvider());
        context.Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        context.JSInterop.Setup<string?>("localStorage.getItem", Key).SetResult(saved);
        context.JSInterop.SetupVoid("localStorage.setItem", _ => true);
        return context.Render<Editor>();
    }

    static string Tree(IRenderedComponent<Editor> page) => page.Find(".dock-layout").GetAttribute("data-tree")!;

    static IEnumerable<(string Panel, string Style)> Places(IRenderedComponent<Editor> page) =>
        page.FindAll(".dock-panel").Select(p => (p.GetAttribute("data-panel")!, p.GetAttribute("style")!));

    [Fact]
    public void EditorShowsTheFewPanelsOfAFirstCircuitAndOffersTheRest()
    {
        var page = Open(this, null);

        Assert.Equal(Shown, page.FindAll(".dock-panel").Select(p => p.GetAttribute("data-panel")!).Order());
        // NOTE: The schematic is alone in its group, so it has no tab.
        Assert.Equal(Shown.Except(["schematic"]), page.FindAll(".dock-tab").Select(t => t.GetAttribute("data-panel")!).Order());
        Assert.Equal(DefaultTree, Tree(page));
        Assert.Empty(page.FindAll(".dock-panels-menu"));

        page.Find(".dock-panels").Click();

        var offered = page.FindAll(".dock-open");
        Assert.Equal(Panels.Except(Shown), offered.Select(b => b.GetAttribute("data-panel")!).Order());
        Assert.All(offered, b => Assert.False(string.IsNullOrWhiteSpace(b.QuerySelector(".about")!.TextContent)));
    }

    [Fact]
    public void ThePanelsMenuClosesWithEscapeAndWithAPressOnTheLayout()
    {
        var page = Open(this, null);
        page.Find(".dock-panels").Click();
        page.Find(".dock-bar").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(page.FindAll(".dock-panels-menu"));

        page.Find(".dock-panels").Click();
        page.Find(".dock-layout").PointerDown(new PointerEventArgs());
        Assert.Empty(page.FindAll(".dock-panels-menu"));
    }

    static void OpenPanel(IRenderedComponent<Editor> page, string panel)
    {
        page.Find(".dock-panels").Click();
        page.Find($".dock-open[data-panel={panel}]").Click();
    }

    [Fact]
    public void SavedLayoutComesBackAfterReload()
    {
        var page = Open(this, null);

        page.Find(".dock-tab[data-panel=knobs]").KeyDown(new KeyboardEventArgs { Code = "ArrowLeft", AltKey = true, ShiftKey = true });
        page.Find(".dock-close[aria-label='Hide Plots']").Click();

        var tree = Tree(page);
        Assert.StartsWith("row(0.33 tabs(knobs*), ", tree);
        Assert.EndsWith(", plots)", tree);
        var saved = (string)JSInterop.Invocations["localStorage.setItem"].Last().Arguments[1]!;

        using var reload = new BunitContext();
        var reloaded = Open(reload, saved);

        Assert.Equal(tree, Tree(reloaded));
        Assert.Equal(Places(page), Places(reloaded));
        Assert.Empty(reloaded.FindAll(".dock-panel[data-panel=plots]"));
    }

    [Fact]
    public void ClosedPanelOpensAgain()
    {
        var page = Open(this, null);
        Assert.Empty(page.FindAll(".dock-panel[data-panel=compare]"));

        OpenPanel(page, "compare");

        Assert.Single(page.FindAll(".dock-panel[data-panel=compare]"));
        // NOTE: It opens as a tab in the last group, so the schematic keeps its room.
        Assert.Contains("tabs(plots, results, compare*)", Tree(page));
        Assert.Empty(page.FindAll(".dock-panels-menu"));
    }

    [Theory]
    [InlineData("{bad")]
    [InlineData("""{"version":0,"root":null,"closed":[]}""")]
    [InlineData("""{"version":1,"root":{"tabs":["text","schematic"],"active":0},"closed":[]}""")]
    public void BadSavedLayoutGivesDefault(string saved)
    {
        var page = Open(this, saved);

        Assert.Equal(DefaultTree, Tree(page));
        Assert.Equal(Shown, page.FindAll(".dock-panel").Select(p => p.GetAttribute("data-panel")!).Order());
        Assert.Empty(page.FindAll("ul.diagnostics li"));
    }

    [Fact]
    public void ResetLayoutRestoresDefaultAndClearsSaved()
    {
        JSInterop.SetupVoid("localStorage.removeItem", Key).SetVoidResult();
        var page = Open(this, null);
        page.Find(".dock-tab[data-panel=knobs]").KeyDown(new KeyboardEventArgs { Code = "ArrowLeft", AltKey = true, ShiftKey = true });
        page.Find(".dock-close[aria-label='Hide Plots']").Click();
        Assert.NotEqual(DefaultTree, Tree(page));

        page.Find(".dock-panels").Click();
        page.Find(".dock-reset").Click();

        Assert.Equal(DefaultTree, Tree(page));
        Assert.Equal(Shown, page.FindAll(".dock-panel").Select(p => p.GetAttribute("data-panel")!).Order());
        Assert.Single(JSInterop.Invocations["localStorage.removeItem"]);
    }

    [Fact]
    public void EachPanelHasOneTitleForStackedLayout()
    {
        var page = Open(this, null);

        var titles = page.FindAll(".dock-panel").Select(p => p.QuerySelectorAll(".dock-panel-title").Length);
        Assert.All(titles, count => Assert.Equal(1, count));
        Assert.Equal(Shown.Length, page.FindAll(".dock-panel-title").Count);
    }

    [Fact]
    public void HideGivesTheRoomToTheNeighbour()
    {
        var page = Open(this, null);

        // NOTE: The panel keeps the room while its group has other tabs. The room goes to the neighbour when the last tab is hidden.
        foreach (var title in new[] { "Netlist", "Knobs", "Listen", "Plots", "Results" })
        {
            page.Find($".dock-close[aria-label='Hide {title}']").Click();
        }

        Assert.StartsWith("tabs(schematic*)", Tree(page));
        Assert.Contains("width: 100%", page.Find(".dock-panel[data-panel=schematic]").GetAttribute("style"));
    }

    [Fact]
    public void HiddenPanelHasOneRestoreControlWithItsName()
    {
        var page = Open(this, null);
        page.Find(".dock-close[aria-label='Hide Results']").Click();

        page.Find(".dock-panels").Click();
        var restore = Assert.Single(page.FindAll(".dock-open[data-panel=results]"));
        Assert.Contains("Results", restore.TextContent);
        restore.Click();
        Assert.Single(page.FindAll(".dock-panel[data-panel=results]"));
    }

    [Fact]
    public void DoubleClickOnTabHidesThePanel()
    {
        var page = Open(this, null);

        page.Find(".dock-tab[data-panel=plots]").DoubleClick();

        Assert.Empty(page.FindAll(".dock-panel[data-panel=plots]"));
        page.Find(".dock-panels").Click();
        Assert.Single(page.FindAll(".dock-open[data-panel=plots]"));
    }

    [Fact]
    public void HideButtonIsVisibleText()
    {
        var page = Open(this, null);

        Assert.All(page.FindAll(".dock-close"), b => Assert.Equal("×", b.TextContent));
    }

    [Fact]
    public void KeyHelpIsInThePanelsMenu()
    {
        var page = Open(this, null);
        Assert.Empty(page.FindAll(".dock-help"));

        page.Find(".dock-panels").Click();

        Assert.Contains("Alt+Shift+Arrow", page.Find(".dock-help").TextContent);
        page.Find(".dock-panels").Click();
        Assert.Empty(page.FindAll(".dock-help"));
    }

    static string Saved(BunitContext context) => (string)context.JSInterop.Invocations["localStorage.setItem"].Last().Arguments[1]!;

    [Fact]
    public void FloatMoveResizeAndDockRoundTripTheSavedLayout()
    {
        var page = Open(this, null);

        Float(page, "text");
        Assert.Contains(" floating(text)", Tree(page));
        Assert.Single(page.FindAll(".dock-float-bar[data-panel=text]"));
        Assert.DoesNotContain(page.FindAll(".dock-tab"), t => t.GetAttribute("data-panel") == "text");
        Assert.Contains("z-index", page.Find(".dock-panel[data-panel=text]").GetAttribute("style"));

        var floating = DockModel.Parse(Saved(this), Panels)!.Floating.Single();
        Assert.Equal("text", floating.Panel);

        using var reload = new BunitContext();
        var reloaded = Open(reload, Saved(this));
        Assert.Equal(Tree(page), Tree(reloaded));
        Assert.Equal(Places(page), Places(reloaded));
        Assert.Single(reloaded.FindAll(".dock-float-bar[data-panel=text]"));
    }

    [Fact]
    public void DockButtonReturnsAFloatingPanelToTheTree()
    {
        var page = Open(this, null);
        Float(page, "text");

        page.Find(".dock-float-bar .dock-float-dock").Click();

        Assert.Empty(page.FindAll(".dock-float-bar"));
        Assert.DoesNotContain("floating", Tree(page));
        Assert.Single(page.FindAll(".dock-tab[data-panel=text]"));
    }

    [Fact]
    public void FloatingPanelCanBeHidden()
    {
        var page = Open(this, null);
        Float(page, "text");

        page.Find(".dock-float-bar .dock-close").Click();

        Assert.Empty(page.FindAll(".dock-float-bar"));
        page.Find(".dock-panels").Click();
        Assert.Single(page.FindAll(".dock-open[data-panel=text]"));
    }

    [Fact]
    public void DockMenuIsOnEachTab()
    {
        var page = Open(this, null);

        Assert.Equal(Shown.Length - 1, page.FindAll(".dock-menu-btn").Count);
    }

    [Fact]
    public void TheMenuOfATabSaysInPlainWordsWhatEachChoiceDoes()
    {
        var page = Open(this, null);
        var open = page.Find(".dock-menu-btn[data-panel=plots]");
        Assert.Equal("Move or hide Plots", open.GetAttribute("aria-label"));

        open.Click();

        Assert.Equal("Move Plots:", page.Find(".dock-menu span").TextContent);
        Assert.Equal(["Left", "Right", "Top", "Bottom", "Tab Beside Schematic", "Tab Beside Listen", "In a Window", "Hide"],
            page.FindAll(".dock-menu button").Select(b => b.TextContent));
    }

    [Fact]
    public void HideInTheMenuOfATabHidesThePanelAndClosesTheMenu()
    {
        var page = Open(this, null);
        page.Find(".dock-menu-btn[data-panel=plots]").Click();

        page.FindAll(".dock-menu button")[^1].Click();

        Assert.Empty(page.FindAll(".dock-panel[data-panel=plots]"));
        Assert.Empty(page.FindAll(".dock-menu"));
    }

    static void Float(IRenderedComponent<Editor> page, string panel)
    {
        page.Find($".dock-menu-btn[data-panel={panel}]").Click();
        page.FindAll(".dock-menu button").Single(b => b.TextContent == "In a Window").Click();
    }
}
