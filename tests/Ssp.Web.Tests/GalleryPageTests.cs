using Bunit;
using Ssp.Core;
using Ssp.Core.Chains;
using Ssp.Core.Netlist;
using Ssp.Web.Components;
using Ssp.Web.Library;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

public class GalleryPageTests : BunitContext
{
    static readonly string Library = Path.Combine(RepoPaths.Root, "circuits", "library");

    static IEnumerable<string> Files => Directory.GetFiles(Library, "*.cir").Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal);

    [Fact]
    public void GalleryListsEachLibraryFileOnceWithALineAboutIt()
    {
        var page = Render<Gallery>();

        var entries = page.FindAll("ul.gallery li");
        Assert.NotEmpty(Files);
        Assert.Equal(Files, entries.Select(e => e.GetAttribute("data-file")!).Order(StringComparer.Ordinal));
        Assert.All(entries, e => Assert.False(string.IsNullOrWhiteSpace(e.QuerySelector("p")!.TextContent)));
        Assert.Single(page.FindAll("h1"));
    }

    [Fact]
    public void EachEntryOpensItsCircuitByName()
    {
        var page = Render<Gallery>();

        foreach (var entry in page.FindAll("ul.gallery li"))
        {
            var file = entry.GetAttribute("data-file")!;
            var href = entry.QuerySelector("a")!.GetAttribute("href")!;
            Assert.Equal("editor#" + Path.GetFileNameWithoutExtension(file), href);
            // NOTE: The page embeds the files at build time. A Windows checkout gives CRLF files.
            var netlist = File.ReadAllText(Path.Combine(Library, file)).Replace("\r\n", "\n");
            Assert.Equal(netlist, CircuitLibrary.Named(href["editor#".Length..])!.Netlist.Replace("\r\n", "\n"));
        }
    }

    [Fact]
    public void ANameThatIsNotInTheLibraryIsNoCircuit() => Assert.Null(CircuitLibrary.Named("no-such-circuit"));

    [Fact]
    public void EntryShowsCircuitTitle()
    {
        var page = Render<Gallery>();

        var entry = page.FindAll("ul.gallery li").Single(li => li.GetAttribute("data-file") == "gain-two-stage-tl072.cir");
        Assert.Equal("Two-stage gain, TL072", entry.QuerySelector("a")!.TextContent.Trim());
    }

    [Fact]
    public void EveryEntryLoadsAPreview()
    {
        var page = Render<Gallery>();

        Assert.All(page.FindAll("ul.gallery li"), e =>
        {
            var src = e.QuerySelector("img")!.GetAttribute("src")!;
            var file = Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "wwwroot", src);
            Assert.StartsWith("<svg", File.ReadAllText(file).TrimStart());
        });
    }

    const string Fuzz = "fuzz-transistor-diode.cir";

    static LibraryCircuit FuzzEntry() => Assert.Single(CircuitLibrary.All, c => c.FileName == Fuzz);

    [Fact]
    public void TransistorFuzzIsInTheLibrary()
    {
        Assert.Equal("Transistor fuzz", FuzzEntry().Title);
    }

    [Fact]
    public void TransistorFuzzRunsWithNoError()
    {
        var circuit = NetlistLoader.Load(FuzzEntry().Netlist);

        Assert.DoesNotContain(circuit.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void VirtualAmpAcceptsTransistorFuzzAsThePedal()
    {
        var stages = VirtualAmp.Preset
            .Select(p => new ChainStage(p.Key, File.ReadAllText(Path.Combine(RepoPaths.Root, "circuits", "blocks", p.Value))))
            .Prepend(new ChainStage("pedal", FuzzEntry().Netlist))
            .ToArray();

        var netlist = Chain.Compose(stages);

        Assert.DoesNotContain(NetlistLoader.Load(netlist).Diagnostics, d => d.Severity == Severity.Error);
    }
}
