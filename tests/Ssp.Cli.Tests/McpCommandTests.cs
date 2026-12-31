using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Ssp.Cli.Tests;

public class McpCommandTests
{
    static string Cli(params string[] args)
    {
        using var output = new StringWriter();
        Program.Run(args, output);
        return output.ToString();
    }

    static Task<McpClient> Start() => McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
    {
        Name = "ssp",
        Command = "dotnet",
        Arguments = [Path.Combine(AppContext.BaseDirectory, "ssp.dll"), "mcp"],
    }));

    static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    static Dictionary<string, object?> Args(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    [Fact]
    public async Task ListsItsTools()
    {
        await using var client = await Start();

        var tools = await client.ListToolsAsync();

        Assert.Equal(["explain", "guide", "library", "render", "run", "sweep"], tools.Select(t => t.Name).Order().ToArray());
    }

    [Fact]
    public async Task RunReturnsTheCliJson()
    {
        var file = RepoPaths.Fixture("rc-lowpass.cir");
        await using var client = await Start();

        var result = await client.CallToolAsync("run", Args(("file", file)));

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(RunCommandTests.Stable(Cli("run", file, "--json")), RunCommandTests.Stable(Text(result)));
    }

    [Fact]
    public async Task ExplainReturnsTheCliReport()
    {
        var file = RepoPaths.Fixture("rc-lowpass.cir");
        await using var client = await Start();

        var result = await client.CallToolAsync("explain", Args(("file", file)));

        Assert.Equal(Cli("run", file), Text(result));
    }

    [Fact]
    public async Task SweepReturnsTheCliJson()
    {
        var file = RepoPaths.Fixture("rc-lowpass.cir");
        await using var client = await Start();

        var result = await client.CallToolAsync("sweep", Args(("file", file), ("set", "R1=4k7,10k")));

        Assert.NotEqual(true, result.IsError);
        Assert.Contains("\"part\": \"R1\"", Text(result));
    }

    [Fact]
    public async Task ARunThatFailsGivesAnErrorResult()
    {
        await using var client = await Start();

        var result = await client.CallToolAsync("run", Args(("file", "/no/such.cir")));

        Assert.True(result.IsError);
        Assert.Contains("does not exist", Text(result));
    }

    [Fact]
    public async Task AToolCalledWithoutItsFileNamesTheMissingArgument()
    {
        await using var client = await Start();

        var result = await client.CallToolAsync("explain", Args());

        Assert.True(result.IsError);
        Assert.Contains("Missing argument 'file'", Text(result));
    }

    [Fact]
    public async Task TheServerSaysWhatItIsAndHowToStart()
    {
        await using var client = await Start();

        Assert.Equal("ssp", client.ServerInfo.Name);
        Assert.Matches(@"^\d+\.\d+\.\d+", client.ServerInfo.Version);
        Assert.Contains("ssp:input", client.ServerInstructions);
        Assert.Contains("explain", client.ServerInstructions);
        Assert.Contains("absolute", client.ServerInstructions);
    }

    [Theory]
    [InlineData("run", "file")]
    [InlineData("explain", "file")]
    [InlineData("sweep", "file,set")]
    [InlineData("render", "file,input,output")]
    public async Task TheSchemaNamesTheRequiredArgumentsAndHasPlainTypes(string tool, string required)
    {
        await using var client = await Start();

        var schema = (await client.ListToolsAsync()).Single(t => t.Name == tool).JsonSchema;

        Assert.Equal(required.Split(','), schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.DoesNotContain("null", schema.GetRawText());
    }

    [Fact]
    public async Task SetTakesOneTextOrAList()
    {
        var file = RepoPaths.Fixture("rc-lowpass.cir");
        await using var client = await Start();

        var list = await client.CallToolAsync("explain", Args(("file", file), ("set", new[] { "R1=4k7", "C1=47n" })));
        var text = await client.CallToolAsync("explain", Args(("file", file), ("set", "R1=4k7, C1=47n")));
        var sweep = await client.CallToolAsync("sweep", Args(("file", file), ("set", new[] { "R1=4k7,10k" })));

        Assert.NotEqual(true, text.IsError);
        Assert.Equal(Text(list), Text(text));
        Assert.NotEqual(true, sweep.IsError);
    }

    [Fact]
    public async Task AWrongTypeOrAnUnknownArgumentSaysWhatToGive()
    {
        var file = RepoPaths.Fixture("rc-lowpass.cir");
        await using var client = await Start();

        var type = await client.CallToolAsync("run", Args(("file", file), ("set", new Dictionary<string, string> { ["R1"] = "4k7" })));
        var name = await client.CallToolAsync("run", Args(("file", file), ("values", "R1=4k7")));

        Assert.True(type.IsError);
        Assert.Equal("Argument 'set' of run has the wrong type. Give a list of texts. Part values to set before the run, for example [\"R1=4k7\", \"C1=47n\"].", Text(type));
        Assert.True(name.IsError);
        Assert.Equal("run has no argument 'values'. Its arguments are file, set and nodes.", Text(name));
    }

    [Fact]
    public async Task AnErrorIsOnlyTheMessage()
    {
        await using var client = await Start();

        var result = await client.CallToolAsync("run", Args(("file", Path.Combine(Path.GetTempPath(), "no-such.cir"))));

        Assert.True(result.IsError);
        Assert.StartsWith("File ", Text(result));
    }

    [Fact]
    public async Task RunGivesTheInputAndOutputResponseUnlessTheCallNamesNodes()
    {
        var file = RepoPaths.Library("fuzz-muff.cir");
        await using var client = await Start();

        var small = Text(await client.CallToolAsync("run", Args(("file", file))));
        var named = Text(await client.CallToolAsync("run", Args(("file", file), ("nodes", new[] { "c1", "W3" }))));
        var all = Text(await client.CallToolAsync("run", Args(("file", file), ("nodes", "all"))));
        var wrong = await client.CallToolAsync("run", Args(("file", file), ("nodes", "zz")));

        Assert.Equal(["0", "in", "w3"], ResponseNodes(small));
        Assert.True(small.Length < 8_000, $"The result has {small.Length} characters.");
        Assert.Equal(["c1", "w3"], ResponseNodes(named));
        Assert.Equal(RunCommandTests.Stable(Cli("run", file, "--json")), RunCommandTests.Stable(all));
        Assert.True(wrong.IsError);
        Assert.StartsWith("The circuit has no node 'zz'. Its nodes are a1, b1, ", Text(wrong));
    }

    [Fact]
    public async Task ASweepOfALargeCircuitStaysSmall()
    {
        await using var client = await Start();

        var text = Text(await client.CallToolAsync("sweep", Args(("file", RepoPaths.Library("fuzz-muff.cir")), ("set", "C1=1n,10n,100n"))));

        Assert.True(text.Length < 24_000, $"The result has {text.Length} characters.");
        Assert.Equal(3, JsonNode.Parse(text)!["series"]!.AsArray().Count);
    }

    [Fact]
    public async Task AnAgentCanLearnTheFormatAndTheModels()
    {
        await using var client = await Start();

        var guide = Text(await client.CallToolAsync("guide", Args()));

        Assert.Contains("ssp:input <node>", guide);
        Assert.Contains("ssp:knob <part> <taper> <pos>", guide);
        Assert.Contains("inp inn out vcc vee", guide);
        Assert.Contains("Q2N3904", guide);
        Assert.DoesNotContain("## LTspice import", guide);
        Assert.DoesNotContain("AscImporter", guide);
        Assert.True(guide.Length < 16_000, $"The guide has {guide.Length} characters.");
    }

    [Fact]
    public async Task TheLibraryListsEachCircuitModelAndSample()
    {
        await using var client = await Start();

        var list = Text(await client.CallToolAsync("library", Args()));

        foreach (var file in Directory.GetFiles(Path.Combine(RepoPaths.Root, "circuits", "library"), "*.cir"))
        {
            Assert.Contains($"  {Path.GetFileName(file)}: ", list);
        }

        Assert.Contains("clean-boost.cir: Clean boost", list);
        Assert.Contains("opamp-tl072.cir: subckt TL072 inp inn out vcc vee", list);
        Assert.Contains("bjts.lib: model Q2N3904, model Q2N5088", list);
        Assert.Contains("riff.wav: ", list);
        Assert.Contains("cab-1x12.wav: ", list);
    }

    [Fact]
    public async Task ALibraryFileCanBeReadAndSavedButNeverReplacesAFile()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"ssp-library-{Guid.NewGuid():N}");
        try
        {
            await using var client = await Start();

            var read = await client.CallToolAsync("library", Args(("name", "clean-boost")));
            var saved = await client.CallToolAsync("library", Args(("name", "clean-boost.cir"), ("folder", folder)));
            var path = Path.Combine(folder, "clean-boost.cir");
            File.AppendAllText(path, "* changed\n");
            var again = await client.CallToolAsync("library", Args(("name", "clean-boost.cir"), ("folder", folder)));
            var audio = await client.CallToolAsync("library", Args(("name", "riff.wav")));
            var unknown = await client.CallToolAsync("library", Args(("name", "nope.cir")));

            Assert.Equal(File.ReadAllText(RepoPaths.Library("clean-boost.cir")), Text(read));
            Assert.Equal($"Saved {path}.", Text(saved));
            Assert.True(again.IsError);
            Assert.EndsWith("* changed\n", File.ReadAllText(path));
            Assert.True(audio.IsError);
            Assert.Equal("riff.wav is audio. Give folder to save a copy.", Text(audio));
            Assert.True(unknown.IsError);
            Assert.StartsWith("The library has no file 'nope.cir'. Its files are ", Text(unknown));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task AnAgentWithNoFilesCanRenderARiffThroughAModel()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"ssp-library-{Guid.NewGuid():N}");
        try
        {
            await using var client = await Start();
            foreach (var name in new[] { "riff.wav", "cab-1x12.wav", "models/bjts.lib" })
            {
                await client.CallToolAsync("library", Args(("name", name), ("folder", folder)));
            }

            var circuit = Path.Combine(folder, "boost.cir");
            File.WriteAllText(circuit, """
                * ssp:title Boost
                * ssp:input in
                * ssp:output out
                .include bjts.lib
                V1 in 0 DC 0 AC 1
                V2 vcc 0 DC 9
                C1 in b 100n
                R1 vcc b 430k
                R2 b 0 43k
                R3 vcc c 10k
                R4 e 0 390
                Q1 c b e Q2N5088
                C2 c out 100n
                R5 out 0 100k
                .end
                """.ReplaceLineEndings("\n"));
            var output = Path.Combine(folder, "out.wav");
            var render = await client.CallToolAsync("render", Args(
                ("file", circuit), ("input", Path.Combine(folder, "riff.wav")), ("output", output), ("ir", Path.Combine(folder, "cab-1x12.wav"))));

            Assert.True(render.IsError != true, Text(render));
            Assert.True(File.Exists(output));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("R1 in out 10k\nR2 out 0 10k", "  peak: -20.0 -> -26.0", "  200 to 800 Hz: -23.0 -> -29.0", null)]
    [InlineData("E1 out 0 in 0 100\nR1 out 0 10k", "  peak: -20.0 -> 0.0", null, "so the file cuts its peaks")]
    [InlineData("R1 in x 10k\nR3 x 0 10k\nR2 out 0 10k", "  peak: -20.0 -> silent", null, "The output is silent. Call explain")]
    public async Task RenderReportsTheLevelsBecauseAnAgentCannotListen(string parts, string peak, string? band, string? note)
    {
        var folder = Directory.CreateTempSubdirectory("ssp-levels-").FullName;
        try
        {
            var circuit = Path.Combine(folder, "a.cir");
            File.WriteAllText(circuit, $"* ssp:input in\n* ssp:output out\nV1 in 0 DC 0 AC 1\n{parts}\n.end\n");
            var output = Path.Combine(folder, "out.wav");
            await using var client = await Start();

            var result = await client.CallToolAsync("render", Args(
                ("file", circuit), ("input", Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "Audio", "sine.wav")), ("output", output)));

            var text = Text(result);
            Assert.True(result.IsError != true, text);
            Assert.StartsWith($"Wrote {output}.\nLength 1.00 s, 44100 Hz, channels 1.\n", text);
            Assert.Contains(peak, text);
            Assert.Contains(band ?? "", text);
            Assert.Contains(note ?? "", text);
            Assert.Equal(note is null, !text.Contains("The output"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task ASolverFailureInARenderIsOneMessageAndNotAStackTrace()
    {
        var folder = Directory.CreateTempSubdirectory("ssp-solver-").FullName;
        try
        {
            await using var client = await Start();
            await client.CallToolAsync("library", Args(("name", "opamp-tl072.cir"), ("folder", folder)));
            var circuit = Path.Combine(folder, "a.cir");
            // NOTE: The op-amp models find no operating point from 0 V and 9 V.
            File.WriteAllText(circuit, """
                * ssp:input in
                * ssp:output out
                .include opamp-tl072.cir
                V1 in 0 DC 0 AC 1
                V2 vcc 0 DC 9
                R1 vcc p 1Meg
                R2 p 0 1Meg
                C1 in p 47n
                X1 p out out vcc 0 TL072
                R3 out 0 10k
                .end
                """.ReplaceLineEndings("\n"));

            var result = await client.CallToolAsync("render", Args(
                ("file", circuit), ("input", Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "Audio", "sine.wav")), ("output", Path.Combine(folder, "o.wav"))));

            Assert.DoesNotContain("   at ", Text(result));
            Assert.DoesNotContain("Unhandled", Text(result));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    static string[] ResponseNodes(string json) =>
        JsonDocument.Parse(json).RootElement.GetProperty("frequencyResponse").GetProperty("magnitudeDb")
            .EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
}
