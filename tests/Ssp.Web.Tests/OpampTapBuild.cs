using Bunit;
using Ssp.Web.Components;
using Ssp.Web.Schematic;

namespace Ssp.Web.Tests;

/// <summary>
/// #462: the non-inverting op-amp stage of OpampTapBuildPlaywrightTests (#461), built in the editor by the same taps. A +
/// that the browser test takes is the first of its ways that the editor offers. <see cref="LibraryDiagramTests"/> checks its drawing.
/// </summary>
/// <remarks>
/// #466: at 375x812 a control covers the + above two pins, so there the browser test puts Rg to the left and Rf to the right.
/// <c>phone</c> takes those ways.
/// </remarks>
static class OpampTapBuild
{
    public static SchematicChange Build(bool phone)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.SetupModule("./js/schematic-canvas.js").Setup<double[]>("paneBox", _ => true).SetResult([0, 0, 375, 812]);
        var seen = new List<SchematicChange>();
        var editor = context.Render<SchematicEditor>(p => p
            .Add(c => c.Netlist, "")
            .Add(c => c.Changed, (SchematicChange c) => seen.Add(c)));

        string Netlist() => seen[^1].Netlist;

        void TapPin(string reference, int index)
        {
            if (editor.FindAll($"circle.pin.active[data-ref=\"{reference}\"][data-pin=\"{index}\"]").Count > 0) return;
            editor.Find($"circle.pin-hit[data-ref=\"{reference}\"][data-pin=\"{index}\"]").Click();
        }

        void Pick(string choice, params string[] ways)
        {
            var free = editor.FindAll("g.pin-add").Select(g => g.GetAttribute("data-dir")!).ToList();
            Assert.True(free.Count > 0, $"No + to tap for {choice}.");
            editor.Find($"g.pin-add[data-dir=\"{ways.FirstOrDefault(free.Contains) ?? free[0]}\"]").Click();
            editor.Find(choice is "ground" or "connect" ? $".pin-menu button[data-action=\"{choice}\"]" : $".pin-menu button[data-kind=\"{choice}\"]").Click();
        }

        void Connect(string reference, int index) => editor.Find($"circle.pin-hit[data-ref=\"{reference}\"][data-pin=\"{index}\"]").Click();

        string Newest(char prefix) => Netlist().Split('\n').Select(l => l.Trim().Split(' ')[0])
            .Where(r => r.Length > 1 && r[0] == prefix && char.IsDigit(r[1])).OrderBy(r => int.Parse(r[1..])).Last();

        void Jack(string kind, string reference, int index)
        {
            TapPin(reference, index);
            editor.Find($".palette-item[data-kind={kind}]").Click();
        }

        editor.Find(".palette-item[data-kind=opamp5]").Click();

        TapPin("X1", 0);
        Pick("source", "left", "down", "up");
        var source = Newest('V');
        Pick("resistor", "down", "left", "up");
        Pick("ground", "down", "left", "right", "up");
        TapPin(source, 1);
        Pick("resistor", "left", "up", "down");
        Pick("battery", "up", "left", "down");
        var battery = Newest('V');

        TapPin("X1", 3);
        Pick("connect", "up", "right", "left");
        Connect(battery, 0);
        TapPin("X1", 4);
        Pick("ground", "down", "right", "left");

        TapPin("X1", 1);
        Pick("resistor", phone ? new[] { "left" } : new[] { "up", "left", "down" });
        Pick("electrolytic", "up", "left", "right");
        Pick("ground", "up", "left", "right", "down");
        TapPin("X1", 2);
        Pick("resistor", phone ? new[] { "right" } : new[] { "up", "right", "down" });
        var rf = Newest('R');
        var far = editor.Find("circle.pin.active");
        var (farRef, farPin) = (far.GetAttribute("data-ref")!, int.Parse(far.GetAttribute("data-pin")!));
        editor.Find($"rect.part[data-ref=\"{rf}\"]").Click();
        editor.Find("input.value-edit").Input("100k");
        editor.Find("input.value-edit").KeyDown("Enter");
        TapPin(farRef, farPin);
        Pick("connect", "left", "up", "right", "down");
        Connect("X1", 1);

        Jack("jack-in", "X1", 0);
        Jack("jack-out", "X1", 2);

        // NOTE: The same nets as the browser test asserts, so a change of the taps shows here and not as a drawing check.
        string[] Line(string reference) => Netlist().Split('\n').Select(l => l.Trim().Split(' ')).Single(f => f[0] == reference);
        var x1 = Line("X1");
        Assert.Equal("0", x1[5]);
        Assert.Equal(x1[4], Line(battery)[1]);
        Assert.Equal(new[] { x1[2], x1[3] }.Order(), Line(rf)[1..3].Order());
        Assert.Equal("100k", Line(rf)[3]);
        return seen[^1];
    }
}
