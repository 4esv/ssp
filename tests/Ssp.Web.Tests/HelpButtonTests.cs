using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

/// <summary>The help stays one press away after the first visit (#292).</summary>
public class HelpButtonTests : BunitContext
{
    public HelpButtonTests()
    {
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void AHelpButtonStaysInTheToolbarAfterTheFirstVisit()
    {
        var page = Render<Editor>();
        Assert.Equal("Start here", page.Find(".toolbar .help-button").TextContent.Trim());

        page.Find(".toolbar .help-button").Click();
        page.Find(".shortcut-sheet button").Click();

        var help = page.Find(".toolbar .help-button");
        Assert.Equal("Help", help.TextContent.Trim());
        help.Click();
        Assert.Single(page.FindAll(".shortcut-sheet"));
    }

    [Fact]
    public void TheHelpSaysHowToHideRestoreAndMoveAPanel()
    {
        var page = Render<Editor>();
        page.Find(".toolbar .help-button").Click();

        var text = page.Find(".shortcut-sheet .panel-help").TextContent;
        Assert.Contains("×", text);
        Assert.Contains("▾", text);
        Assert.Contains("Alt+Shift+Arrow", text);
        Assert.Contains("Alt+Shift+M", text);
    }

    [Fact]
    public void AWordAboutHelpFindsTheHelpInThePalette()
    {
        var page = Render<Editor>();
        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "k", CtrlKey = true });
        page.Find(".command-palette input").Input("help");

        Assert.Contains("?", Assert.Single(page.FindAll(".command-palette li")).TextContent);
    }
}
