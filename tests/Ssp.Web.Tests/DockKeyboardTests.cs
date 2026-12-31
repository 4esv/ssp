using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Web.Components;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

/// <summary>The dock with the keyboard alone: no step drops the focus, and the tabs act as tabs.</summary>
public class DockKeyboardTests : BunitContext
{
    public DockKeyboardTests()
    {
        Services.AddSingleton<TimeProvider>(new ManualTimeProvider());
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    // NOTE: bUnit has no focus and drops the reference of an element at a second render. So this compares the last
    // element that took the focus with the reference that the layout holds.
    void HasTheFocus(IRenderedComponent<Editor> page, string field, string? panel = null)
    {
        var layout = page.FindComponent<DockLayout>().Instance;
        var held = typeof(DockLayout).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(layout)!;
        var expected = panel is null ? (ElementReference)held : ((Dictionary<string, ElementReference>)held)[panel];
        var last = (ElementReference)JSInterop.Invocations["Blazor._internal.domWrapper.focus"][^1].Arguments[0]!;
        Assert.Equal(expected.Id, last.Id);
    }

    static void Press(IRenderedComponent<Editor> page, string panel, string key) =>
        page.Find($".dock-tab[data-panel={panel}]").KeyDown(new KeyboardEventArgs { Key = key, Code = key });

    static string Tree(IRenderedComponent<Editor> page) => page.Find(".dock-layout").GetAttribute("data-tree")!;

    [Fact]
    public void AfterHideTheTabThatShowsHasTheFocus()
    {
        var page = Render<Editor>();

        page.Find(".dock-close[aria-label='Hide Plots']").Click();

        HasTheFocus(page, "tabs", "results");
    }

    [Fact]
    public void AfterTheLastTabOfAGroupIsHiddenThePanelsButtonHasTheFocus()
    {
        var page = Render<Editor>();

        page.Find(".dock-close[aria-label='Hide Plots']").Click();
        page.Find(".dock-close[aria-label='Hide Results']").Click();

        HasTheFocus(page, "panelsButton");
    }

    [Fact]
    public void AfterFloatTheButtonThatPutsThePanelBackHasTheFocus()
    {
        var page = Render<Editor>();

        page.Find(".dock-menu-btn[data-panel=knobs]").Click();
        page.FindAll(".dock-menu button").Single(b => b.TextContent == "Float").Click();

        HasTheFocus(page, "floatButtons", "knobs");
    }

    [Fact]
    public void AfterResetThePanelsButtonHasTheFocus()
    {
        var page = Render<Editor>();

        page.Find(".dock-panels").Click();
        page.Find(".dock-reset").Click();

        HasTheFocus(page, "panelsButton");
    }

    [Theory]
    [InlineData("clip", "ArrowRight", "knobs")]
    [InlineData("clip", "ArrowLeft", "text")]
    [InlineData("text", "ArrowRight", "clip")]
    [InlineData("clip", "End", "text")]
    [InlineData("text", "Home", "clip")]
    public void AnArrowKeyShowsTheNextTabOfTheGroup(string from, string key, string to)
    {
        var page = Render<Editor>();
        page.Find($".dock-tab[data-panel={from}]").Click();

        Press(page, from, key);

        Assert.Contains(to + "*", Tree(page));
        HasTheFocus(page, "tabs", to);
    }

    [Fact]
    public void OneTabOfAGroupIsInTheTabOrderAndNamesItsPanel()
    {
        var page = Render<Editor>();

        Assert.All(page.FindAll(".dock-tab"), t =>
            Assert.Equal(t.GetAttribute("aria-selected") == "true" ? "0" : "-1", t.GetAttribute("tabindex")));
        Assert.All(page.FindAll(".dock-tab"), t =>
            Assert.Equal(t.GetAttribute("data-panel"), page.Find("#" + t.GetAttribute("aria-controls")).GetAttribute("data-panel")));
    }

    [Fact]
    public void ABorderSaysWhereItIs()
    {
        var page = Render<Editor>();
        Assert.Equal("70", page.Find(".dock-splitter.row").GetAttribute("aria-valuenow"));

        page.Find(".dock-splitter.row").KeyDown(new KeyboardEventArgs { Key = "ArrowLeft" });

        Assert.Equal("65", page.Find(".dock-splitter.row").GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void ForAFingerTheTabStripIsAsHighAsItsTabs()
    {
        // NOTE: The strip clips what is higher than it, so a tab of 44 px in a strip of 32 px is a target of 32 px.
        var css = File.ReadAllText(Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "wwwroot", "css", "app.css"));
        var coarse = css[css.IndexOf("/* NOTE: A finger needs 44 px.", StringComparison.Ordinal)..];

        Assert.Contains(".dock-layout { --dock-tab-height: 2.75rem; }", coarse);
    }
}
