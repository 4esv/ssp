using System.Text.RegularExpressions;
using Ssp.Core.Export;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;
using LayoutDoc = Ssp.Core.Layout.Layout;
using PartsApi = Ssp.Core.Parts.Parts;

namespace Ssp.Core.Tests;

public class KiCadTests
{
    static readonly PartsTable Table = PartsApi.Load(Path.Combine(RepoPaths.Root, "models", "parts.toml"));

    static string Export(string netlist, LayoutDoc layout)
    {
        var circuit = NetlistLoader.Load(netlist);
        return KiCad.ToSchematic(circuit, layout, PartMap.Resolve(circuit, Table));
    }

    static string ExportDivider() => Export(
        Fixtures.Read("divider-basic.cir"),
        LayoutDoc.Read(Path.Combine(Fixtures.Directory, "divider-basic.layout.toml")));

    [Fact]
    public void FixtureSchematicEqualsGolden()
    {
        Golden.Assert("kicad-divider", ExportDivider());
    }

    [Fact]
    public void EverySymbolHasAFootprintReference()
    {
        var text = ExportDivider();
        var instances = Regex.Matches(text, @"\(symbol\s+\(lib_id").Count;
        var footprints = Regex.Matches(text, @"\(property ""Footprint"" ""[^""]+""\s+\(at [^)]*\)\s+\(effects \(font \(size 1\.27 1\.27\)\) \(hide yes\)\)\)").Count;

        Assert.Equal(3, instances);
        Assert.Equal(instances, footprints);
    }

    [Fact]
    public void MappedPartUsesItsFootprint()
    {
        var text = Export("* ssp:part D1 1N4148\nV1 a 0 5\nD1 a b DGEN\nR1 b 0 1k\n.MODEL DGEN D\n.END\n",
            new LayoutDoc([], []));

        Assert.Contains("(property \"Footprint\" \"DO-35\"", text);
    }

    [Fact]
    public void OutputIsTheSameEachTime()
    {
        Assert.Equal(ExportDivider(), ExportDivider());
    }

    static readonly LayoutDoc NoLayout = new([], []);

    static string Library(string name)
    {
        var path = Path.Combine(RepoPaths.Root, "circuits", "library", name);
        return Export(File.ReadAllText(path + ".cir"), LayoutDoc.Read(path + ".layout.toml"));
    }

    public static TheoryData<string> LibraryNames() => new(
        Directory.GetFiles(Path.Combine(RepoPaths.Root, "circuits", "library"), "*.cir").Order(StringComparer.Ordinal).Select(f => Path.GetFileNameWithoutExtension(f)!));

    static double Num(Group g) => double.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture);

    static List<string> References(string text) =>
        Regex.Matches(text, @"\(reference ""([^""]+)""\)").Select(m => m.Groups[1].Value).ToList();

    static string Symbol(string text, string reference) =>
        text.Split("\n\t(symbol ").Single(s => s.Contains($"(reference \"{reference}\")", StringComparison.Ordinal));

    // NOTE: KiCad joins what touches: two labels at one point, and a label on a wire.
    [Theory]
    [MemberData(nameof(LibraryNames))]
    public void NoTwoNetsTouch(string name)
    {
        var text = Library(name);
        var labels = Regex.Matches(text, @"\(label ""([^""]+)"" \(at (\S+) (\S+) ").Select(m => (Net: m.Groups[1].Value, X: Num(m.Groups[2]), Y: Num(m.Groups[3]))).ToList();
        var wires = Regex.Matches(text, @"\(xy ([^\s)]+) ([^\s)]+)\) \(xy ([^\s)]+) ([^\s)]+)\)").Select(m => (X0: Num(m.Groups[1]), Y0: Num(m.Groups[2]), X1: Num(m.Groups[3]), Y1: Num(m.Groups[4]))).ToList();

        Assert.NotEmpty(labels);
        Assert.All(labels.GroupBy(l => (l.X, l.Y)), g => Assert.Single(g.Select(l => l.Net).Distinct()));
        Assert.All(wires, w => Assert.True(
            labels.Where(l => l.X >= Math.Min(w.X0, w.X1) && l.X <= Math.Max(w.X0, w.X1) && l.Y >= Math.Min(w.Y0, w.Y1) && l.Y <= Math.Max(w.Y0, w.Y1))
                .Select(l => l.Net).Distinct().Count() <= 1, $"The wire {w} joins two nets."));
    }

    [Theory]
    [MemberData(nameof(LibraryNames))]
    public void EachPartToSolderIsOneSymbolOnThePage(string name)
    {
        var text = Library(name);

        var references = References(text);
        Assert.Equal(references.Count, references.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.DoesNotContain(references, r => r.Contains('.') || r.EndsWith("_1", StringComparison.Ordinal) || r.EndsWith("_2", StringComparison.Ordinal));
        var page = Regex.Match(text, @"\(paper ""User"" (\S+) (\S+)\)");
        var (width, height) = page.Success ? (Num(page.Groups[1]), Num(page.Groups[2])) : (420, 297);
        Assert.All(Regex.Matches(text, @"\n\t\((?:symbol \(lib_id ""[^""]+""\)|label ""[^""]+"") \(at (\S+) (\S+) "),
            m => Assert.True(Num(m.Groups[1]) > 0 && Num(m.Groups[1]) < width && Num(m.Groups[2]) > 0 && Num(m.Groups[2]) < height, $"{m.Value} is off the page."));
    }

    [Fact]
    public void AnOpAmpHasItsFivePinsAndItsModel()
    {
        var text = Library("gain-two-stage-tl072");

        Assert.Contains("(property \"Value\" \"TL072\"", Symbol(text, "X1"));
        Assert.Equal(5, Regex.Matches(Symbol(text, "X1"), @"\(pin ""\d""").Count);
    }

    [Fact]
    public void APotIsOneSymbolWithTheWiperOnPinTwo()
    {
        var text = Export("* test\nV1 a 0 5\nRV1_1 a w 60k\nRV1_2 w 0 40k\n* ssp:knob RV1 linear 0.4\n.END\n", NoLayout);

        Assert.Equal(["RV1", "V1"], References(text));
        Assert.Contains("(property \"Value\" \"100k\"", Symbol(text, "RV1"));
        Assert.Contains("(name \"wiper\" (effects (font (size 1.27 1.27)))) (number \"2\"", text);
    }

    [Theory]
    [InlineData("R1 a 0 4.7k", "R1", "4.7k")]
    [InlineData("R1 a 0 1meg", "R1", "1M")]
    [InlineData("R1 a 0 100", "R1", "100")]
    [InlineData("C1 a 0 470p", "C1", "470p")]
    [InlineData("C1 a 0 2.2u", "C1", "2.2u")]
    public void TheValueIsTheValueOfThePart(string line, string reference, string value)
    {
        var text = Export($"* test\nV1 a 0 5\n{line}\n.END\n", NoLayout);

        Assert.Contains($"(property \"Value\" \"{value}\"", Symbol(text, reference));
    }

    [Fact]
    public void PadOneOfADiodeIsItsCathode()
    {
        var text = Export("* test\nV1 a 0 5\nD1 a b DGEN\nR1 b 0 1k\n.MODEL DGEN D\n.END\n", NoLayout);

        Assert.Contains("(name \"K\" (effects (font (size 1.27 1.27)))) (number \"1\"", text);
        Assert.Contains("(name \"A\" (effects (font (size 1.27 1.27)))) (number \"2\"", text);
    }

    // NOTE: Two transistors in one case can have their leads in different orders, so a pad number is a guess and a letter is not.
    [Fact]
    public void ATransistorHasThreeLeadsNamedByLetter()
    {
        var text = Library("fuzz-face-si");

        Assert.Equal(["C", "B", "E"], Regex.Matches(Symbol(text, "Q1"), @"\(pin ""(\w)""").Select(m => m.Groups[1].Value));
    }

    [Fact]
    public void ASourceIsNotForTheBoard()
    {
        var text = Export("* test\nV1 a 0 5\nR1 a 0 1k\n.END\n", NoLayout);

        Assert.Contains("(in_bom no) (on_board no)", Symbol(text, "V1"));
        Assert.Contains("(in_bom yes) (on_board yes)", Symbol(text, "R1"));
    }

    [Fact]
    public void ANetHasOneNameInAnyCase()
    {
        var text = Export("* test\nV1 In 0 5\nR1 IN 0 1k\n.END\n", NoLayout);

        Assert.Single(Regex.Matches(text, @"\(label ""(in)""", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value).Distinct());
    }
}
