using System.Reflection;
using System.Text.RegularExpressions;
using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Ssp.Web.Components;
using Ssp.Web.Editing;
using Ssp.Web.Hosting;
using Ssp.Web.Pages;
using Ssp.Web.Schematic;

namespace Ssp.Web.Tests;

/// <summary>docs/web.md says what the editor does. Each table of it is compared with the editor, so a change of one changes both.</summary>
public sealed partial class WebDocTests : BunitContext
{
    static readonly string Doc = File.ReadAllText(Path.Combine(RepoPaths.Root, "docs", "web.md")).ReplaceLineEndings("\n");

    [GeneratedRegex(@"\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    /// <summary>The rows under the table header that starts with these cells, without the marks for code and links.</summary>
    static List<string[]> Table(string header)
    {
        var rows = Doc.Split('\n').SkipWhile(l => !l.StartsWith(header, StringComparison.Ordinal)).Skip(2)
            .TakeWhile(l => l.StartsWith('|'))
            .Select(l => l.Trim('|').Split('|').Select(c => Link().Replace(c, "$1").Replace("`", "").Trim()).ToArray())
            .ToList();
        Assert.True(rows.Count > 0, $"docs/web.md has no table {header}");
        return rows;
    }

    IRenderedComponent<Editor> Page()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<ISimulationHost, InProcessSimulationHost>();
        return Render<Editor>();
    }

    IRenderedComponent<SchematicEditor> Canvas(string netlist, List<SchematicChange> seen)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        return Render<SchematicEditor>(p => p.Add(c => c.Netlist, netlist).Add(c => c.Changed, (SchematicChange c) => seen.Add(c)));
    }

    [Fact]
    public void The_panel_table_has_each_panel_its_phone_name_and_whether_it_opens_first()
    {
        var page = Page();
        page.Find("button.dock-panels").Click();
        page.Find("button.more-panels").Click();
        string Phone(string id) => page.FindAll(".panel-bar button[data-panel]").SingleOrDefault(b => b.GetAttribute("data-panel") == id)?.TextContent.Trim() ?? "";
        var app = page.FindAll("button.dock-tab").Select(b => (Name: b.TextContent.Trim(), Phone: Phone(b.GetAttribute("data-panel")!), Open: "Yes"))
            .Concat(page.FindAll("button.dock-open").Select(b => (b.QuerySelector("span")!.TextContent.Trim(), Phone(b.GetAttribute("data-panel")!), "No")))
            // NOTE: The schematic has no tab while it is alone.
            .Append(("Schematic", "", "Yes"));

        Assert.Equal(app.Order(), Table("| Panel | On a phone |").Select(r => (r[0], r[1], r[2])).Order());
    }

    [Fact]
    public void The_key_table_has_each_key_of_the_canvas_and_its_part()
    {
        var letters = (Dictionary<string, string>)typeof(SchematicEditor).GetField("Letters", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var names = Canvas("", []).FindAll("button.palette-item[data-kind]").ToDictionary(b => b.GetAttribute("data-kind")!, b => b.QuerySelector(".palette-name")!.TextContent.Trim());
        var keys = Table("| Key | Part | Key | Part |").SelectMany(r => r.Chunk(2)).ToDictionary(c => c[0], c => c[1]);

        Assert.Equal(letters.Keys.Order(), keys.Keys.Order());
        foreach (var (key, kind) in letters)
            Assert.StartsWith(names.GetValueOrDefault(kind, kind), keys[key], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_shortcut_table_has_each_shortcut_of_the_editor()
    {
        static string Key(Shortcut s) => s.Keys.Split(" or ")[0];
        Assert.Equal(Shortcuts.All.Select(Key).Order(), Table("| Action | Keys |").Select(r => r[1]).Order());
    }

    [Fact]
    public void Each_key_for_one_part_changes_the_circuit()
    {
        var keys = Table("| Key | Selection |").Where(r => r[1] is "One part" or "Parts or a wire")
            .SelectMany(r => r[0].Split([", ", " or "], StringSplitOptions.None))
            .SelectMany(k => k == "Arrow keys" ? ["ArrowLeft", "ArrowRight", "ArrowUp", "ArrowDown"] : new[] { k }).ToList();
        Assert.Contains("r", keys);
        foreach (var key in keys)
        {
            var seen = new List<SchematicChange>();
            var editor = Canvas("* t\nV1 in 0 1\nR1 in out 1k\nR2 out 0 1k\n.end\n", seen);
            editor.Find("rect.part[data-ref=\"R1\"]").Click();
            editor.Find("figure.schematic").KeyDown(new KeyboardEventArgs { Key = key });
            Assert.True(seen.Count == 1, $"The key {key} does nothing.");
        }
    }

    [Fact]
    public void The_text_names_each_palette_group()
    {
        var text = Doc.ReplaceLineEndings(" ");
        Assert.Contains($"The groups are {string.Join(", ", SchematicEdits.Groups.SkipLast(1))}, and {SchematicEdits.Groups[^1]}.", text);
    }

    [Fact]
    public void The_calculator_table_has_each_calculator()
    {
        var panel = Render<CalculatorPanel>();
        Assert.Equal(panel.FindAll("select.calculator option").Select(o => o.TextContent.Trim()), Table("| Calculator | Result |").Select(r => r[0]));
    }

    [Fact]
    public void The_export_table_has_each_item_of_the_menu()
    {
        var page = Page();
        Assert.Equal(["Share link", .. Table("| Item | Result |").Select(r => r[0])], page.FindAll(".export-items > button").Select(b => b.TextContent.Trim()));
    }

    [Fact]
    public void The_text_has_the_limits_of_a_WAV_file()
    {
        var bytes = (int)typeof(SamplePicker).GetField("MaxUploadBytes", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        Assert.Contains($"The limit is {SampleChoice.MaxSeconds} s and {bytes / 1024 / 1024} MB.", Doc);
    }
}
