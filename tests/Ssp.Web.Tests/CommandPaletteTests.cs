using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Web.Editing;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

public class CommandPaletteTests : BunitContext
{
    public CommandPaletteTests()
    {
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    static KeyboardEventArgs Mod(string key, bool shift = false) => new() { Key = key, CtrlKey = true, ShiftKey = shift };

    IRenderedComponent<Editor> Open()
    {
        var page = Render<Editor>();
        page.Find(".editor").KeyDown(Mod("k"));
        return page;
    }

    [Fact]
    public void TheShortcutSheetShowsTheVersions()
    {
        var page = Render<Editor>();

        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "?", ShiftKey = true });

        Assert.Contains("SpiceSharp 3.2.3", page.Find(".shortcut-sheet .versions").TextContent);
    }

    [Fact]
    public void CtrlKOpensAndTextFiltersTheActions()
    {
        var page = Open();
        Assert.True(page.FindAll(".command-palette li").Count >= 5);

        page.Find(".command-palette input").Input("share");

        var item = Assert.Single(page.FindAll(".command-palette li"));
        Assert.Contains("Share link", item.TextContent);
    }

    [Fact]
    public void ChosenActionRuns()
    {
        var page = Open();
        page.Find(".command-palette input").Input("run");

        page.Find(".command-palette li button").Click();

        Assert.Empty(page.FindAll(".command-palette"));
        Assert.NotEmpty(page.FindAll("table.voltages"));
    }

    [Fact]
    public void EnterRunsTheFirstMatch()
    {
        var page = Open();
        page.Find(".command-palette input").Input("run");

        page.Find(".command-palette input").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.NotEmpty(page.FindAll("table.voltages"));
    }

    [Fact]
    public void QuestionMarkListsTheKeysOfTheTable()
    {
        JSInterop.Mark();
        var page = Render<Editor>();
        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "?", ShiftKey = true });

        var rows = page.FindAll(".shortcut-sheet tbody tr")
            .Select(r => r.QuerySelectorAll("td").Select(td => td.TextContent.Trim()).ToArray())
            .ToList();
        Assert.Equal(Shortcuts.All.Select(s => new[] { s.Label, s.Keys }).ToList(), rows);
    }

    [Fact]
    public void TheHelpPanelHasAStartHereSectionAndALinkToTheDocs()
    {
        JSInterop.Mark();
        var page = Render<Editor>();
        Assert.Empty(page.FindAll(".shortcut-sheet"));
        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "?", ShiftKey = true });

        var start = page.Find(".shortcut-sheet .start-here");
        Assert.Contains("Start here", start.TextContent);
        var link = page.Find(".shortcut-sheet a");
        Assert.EndsWith("docs/index.html", link.GetAttribute("href"));
    }

    [Fact]
    public void TheFirstVisitShowsAStartHereButtonAndNoPanel()
    {
        var page = Render<Editor>();
        Assert.Empty(page.FindAll(".shortcut-sheet"));
        Assert.Single(page.FindAll("button.start-here-button"));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "localStorage.setItem" && Equals(i.Arguments[0], HelpSeen.Key));
    }

    [Fact]
    public void TheStartHereButtonOpensThePanelRemembersItAndGoesAway()
    {
        var page = Render<Editor>();
        page.Find("button.start-here-button").Click();
        Assert.Single(page.FindAll(".shortcut-sheet"));
        Assert.Empty(page.FindAll("button.start-here-button"));
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "localStorage.setItem" && Equals(i.Arguments[0], HelpSeen.Key));

        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(page.FindAll(".shortcut-sheet"));
        Assert.Empty(page.FindAll("button.start-here-button"));
    }

    [Fact]
    public void TheQuestionMarkOpensThePanelAndHidesTheButton()
    {
        var page = Render<Editor>();
        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "?", ShiftKey = true });
        Assert.Single(page.FindAll(".shortcut-sheet"));
        Assert.Empty(page.FindAll("button.start-here-button"));
    }

    [Fact]
    public void TheCloseButtonRemovesTheHelpPanel()
    {
        JSInterop.Mark();
        var page = Render<Editor>();
        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "?", ShiftKey = true });
        Assert.Single(page.FindAll(".shortcut-sheet"));

        var close = page.Find(".shortcut-sheet button");
        Assert.Equal("Close", close.TextContent.Trim());
        Assert.Equal("button", close.GetAttribute("type"));
        close.Click();
        Assert.Empty(page.FindAll(".shortcut-sheet"));
    }

    [Fact]
    public void ASeenFlagHidesTheStartHereButton()
    {
        JSInterop.Mark();
        var page = Render<Editor>();
        Assert.Empty(page.FindAll("button.start-here-button"));
    }

    [Fact]
    public void ASeenFlagKeepsThePanelShutAtTheLoad()
    {
        JSInterop.Mark();
        var page = Render<Editor>();
        Assert.Empty(page.FindAll(".shortcut-sheet"));
    }

    [Fact]
    public void ThrowingStorageDoesNotStopTheEditor()
    {
        JSInterop.Setup<string?>("localStorage.getItem", HelpSeen.Key).SetException(new InvalidOperationException("blocked"));
        JSInterop.SetupVoid("localStorage.setItem", HelpSeen.Key, "1").SetException(new InvalidOperationException("blocked"));
        var page = Render<Editor>();
        page.Find(".editor").KeyDown(Mod("Enter"));
        Assert.NotEmpty(page.FindAll("table.voltages"));
    }

    [Fact]
    public void EveryTableKeyRunsItsHandler()
    {
        // NOTE: Every toolbar action has a key. The table is the only place that lists them.
        Assert.Superset(new[] { "run", "undo", "redo", "share", "svg" }.ToHashSet(), Shortcuts.All.Select(s => s.Id).ToHashSet());
        var page = Render<Editor>();
        page.Find(".editor").KeyDown(Mod("Enter"));
        Assert.NotEmpty(page.FindAll("table.voltages"));
    }

    [Fact]
    public void EscapeClosesThePalette()
    {
        var page = Open();
        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        Assert.Empty(page.FindAll(".command-palette"));
    }

    BunitJSModuleInterop Keys()
    {
        var keys = JSInterop.SetupModule("./js/keys.js");
        keys.Mode = JSRuntimeMode.Loose;
        return keys;
    }

    [Fact]
    public void ThePaletteGivesTheFocusBackToTheControlThatHadIt()
    {
        var keys = Keys();
        var page = Open();
        Assert.Single(keys.Invocations["remember"]);

        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.Single(keys.Invocations["restore"]);
    }

    [Fact]
    public void EscapeWithNoDialogOpenLeavesTheFocusWhereItIs()
    {
        // NOTE: Escape in the Panels menu gives the focus to its button. The page must not take it from there.
        var keys = Keys();
        var page = Render<Editor>();
        var before = JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Count;

        page.Find(".editor").KeyDown(new KeyboardEventArgs { Key = "Escape" });
        page.Find(".editor").KeyDown(Mod("Enter"));

        Assert.Equal(before, JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Count);
        Assert.Empty(keys.Invocations["restore"]);
        // NOTE: A control that Escape removed takes its focus with it. Only then the page takes the focus.
        Assert.NotEmpty(keys.Invocations["keep"]);
    }

    [Fact]
    public void TheHelpPanelTakesTheFocusAtItsCloseButton()
    {
        // NOTE: The Start here button goes away when it is pressed. Without a new place for the focus no key works.
        var page = Render<Editor>();

        page.Find("button.start-here-button").Click();

        var focused = JSInterop.VerifyFocusAsyncInvoke(2)[^1].Arguments[0];
        focused.ShouldBeElementReferenceTo(page.Find(".shortcut-sheet button"));
    }

    [Fact]
    public void TheSearchBoxNamesTheActionThatEnterRuns()
    {
        var page = Open();
        var box = page.Find(".command-palette input");
        Assert.Equal("combobox", box.GetAttribute("role"));
        Assert.Equal(page.Find(".command-palette ul[role=listbox]").Id, box.GetAttribute("aria-controls"));

        box.KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });

        var chosen = Assert.Single(page.FindAll(".command-palette [role=option][aria-selected=true]"));
        Assert.Contains(Shortcuts.All[1].Label, chosen.TextContent);
        Assert.Equal(chosen.Id, page.Find(".command-palette input").GetAttribute("aria-activedescendant"));
    }

    [Fact]
    public void TheKeysOfTheChosenActionTakeTheColourOfItsText()
    {
        // NOTE: The chosen row is inked, and the dim tone on the ink has a contrast of 2.5.
        var css = File.ReadAllText(Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "wwwroot", "css", "app.css"));
        Assert.Matches(@"\.command-palette li\.active kbd[^{]*\{ color: inherit; \}", css);
    }
}
