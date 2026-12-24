using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Ssp.Web.Components;
using Ssp.Web.Schematic;

namespace Ssp.Web.Tests;

// #460: the palette shows one group of parts, or the parts that the search box finds.
public class SchematicPaletteGroupsTests : BunitContext
{
    string netlist = "* empty\n.END\n";

    IRenderedComponent<SchematicEditor> Editor()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        return Render<SchematicEditor>(p => p.Add(c => c.Netlist, netlist).Add(c => c.Changed, (SchematicChange c) => netlist = c.Netlist));
    }

    static string[] Shown(IRenderedComponent<SchematicEditor> editor) =>
        [.. editor.FindAll(".palette-item[data-kind]:not([hidden])").Select(b => b.GetAttribute("data-kind")!)];

    [Fact]
    public void Each_kind_shows_in_one_group_and_the_last_used_group_opens_again()
    {
        JSInterop.Setup<string?>("localStorage.getItem", "ssp.palette.group").SetResult("ICs");
        var editor = Editor();
        Assert.Contains("opamp5", Shown(editor));

        var all = new List<string>();
        foreach (var name in editor.FindAll(".palette-group").Select(b => b.GetAttribute("data-group")!).ToList())
        {
            editor.Find($".palette-group[data-group=\"{name}\"]").Click();
            Assert.Equal(name, editor.Find(".palette-group[aria-pressed=true]").GetAttribute("data-group"));
            Assert.NotEmpty(Shown(editor));
            all.AddRange(Shown(editor));
            Assert.Contains(JSInterop.Invocations["localStorage.setItem"], i => Equals(i.Arguments[0], "ssp.palette.group") && Equals(i.Arguments[1], name));
        }

        Assert.Equal(SchematicEdits.Kinds.Keys.Order(StringComparer.Ordinal), all.Order(StringComparer.Ordinal));
    }

    // NOTE: A kind has its group before the editor can place it, and a kind with no group still shows.
    [Theory]
    [InlineData("nmos", "Transistors")]
    [InlineData("pmos", "Transistors")]
    [InlineData("transformer", "Passive")]
    [InlineData("triode", "Tubes")]
    [InlineData("no-such-kind", "Other")]
    public void A_kind_has_a_group(string kind, string group) => Assert.Equal(group, SchematicEdits.GroupOf(kind));

    [Fact]
    public void The_search_finds_a_part_by_name_or_key_and_Enter_adds_the_first()
    {
        var editor = Editor();
        void Find(string text) => editor.Find("input.palette-find").Input(text);

        Find("op amp");
        Assert.Equal(["opamp5"], Shown(editor));
        Find("A");
        Assert.Equal("opamp5", Shown(editor)[0]);
        Find("transistor");
        Assert.Contains("pnp", Shown(editor));
        Find("no such part");
        Assert.Empty(Shown(editor));
        Assert.Equal("No part matches.", editor.Find(".palette-none").TextContent);
        Find("cap");
        editor.Find("input.palette-find").KeyDown(new KeyboardEventArgs { Key = "Enter" });
        Assert.Contains("\nC1 ", netlist);
        Find("");
        Assert.Contains("resistor", Shown(editor));
    }
}
