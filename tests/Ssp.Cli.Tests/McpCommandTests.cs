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
    public async Task ListsFourTools()
    {
        await using var client = await Start();

        var tools = await client.ListToolsAsync();

        Assert.Equal(["explain", "render", "run", "sweep"], tools.Select(t => t.Name).Order().ToArray());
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

    static string[] ResponseNodes(string json) =>
        JsonDocument.Parse(json).RootElement.GetProperty("frequencyResponse").GetProperty("magnitudeDb")
            .EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
}
