using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Ssp.Core;
using Ssp.Core.Audio;
using Ssp.Core.Netlist;

namespace Ssp.Cli;

/// <summary>
/// Serves the tools over MCP on standard input and output. <c>guide</c> and <c>library</c> read <see cref="McpLibrary"/>.
/// The others call <see cref="Program.Run"/>. <c>run</c> and <c>sweep</c> leave out the inner nodes, which would fill the
/// context of an agent.
/// </summary>
internal static class McpServerHost
{
    const string AllNodes = "all";

    // NOTE: A client gives this text to the agent once, before the first call. Keep it short.
    const string Instructions = """
        ssp simulates guitar pedal circuits. A circuit is a SPICE netlist in a text file (.cir). You write and edit the file. ssp reads it.

        To start from nothing: call guide for the netlist rules and the models, and library for complete circuits, model files and a sample riff. library can save a copy in a folder.

        Work in this order:
        1. Call explain on the file. It says in plain English what the circuit does, and names each error and warning.
        2. Edit the file, or try a value with the set argument. set does not change the file.
        3. Call sweep to compare values of one part. Call run for numbers.
        4. Call render to send a WAV file through the circuit. Its answer has the levels in four frequency bands, for example to see if a sound is less muddy. Only render shows clipping. run, explain and sweep are small-signal analyses, so gain and tone are correct there but a fuzz looks clean.

        Paths: use absolute paths. A relative path starts at the folder where the client started ssp.

        The netlist: the first line is a title or a comment. Node 0 is ground. Values take the suffixes p, n, u, m, k and meg (m is milli). These comment lines tell ssp about the circuit:
        * ssp:input in
        * ssp:output out
        * ssp:knob RV1 log 0.5
        A knob RV1 is two resistors, RV1_1 (top to wiper) and RV1_2 (wiper to bottom). The tapers are linear, log and revlog, and the position is 0 to 1.
        Feed the input with a source, for example: V1 in 0 DC 0 AC 1. Give each transistor and diode a .model line, for example: .model QNPN NPN (IS=1e-14 BF=200). Start a transistor model name with a letter.
        Give an op-amp model a positive and a negative supply around node 0, for example +4.5 V and -4.5 V for a 9 V battery. With 0 V and 9 V the solver finds no operating point.

        If there is no output: call explain. Read the diagnostics, then the DC voltages, then the response of each node from input to output. Look for a fault at the first node with a large drop.
        """;

    const string FileArgument = "Path to the netlist (.cir). Use an absolute path.";
    const string SetArgument = "Part values to set before the run, for example [\"R1=4k7\", \"C1=47n\"].";
    const string NodesArgument =
        "The nodes to include in the response, for example [\"c1\", \"out\"]. The default is the input and output nodes. "
        + "[\"all\"] gives every node, and the result can be larger than 70,000 characters.";

    public static async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation { Name = "ssp", Version = EngineInfo.ProductVersion },
            ServerInstructions = Instructions,
            ToolCollection =
            [
                Tool("guide", GuideTool, []),
                Tool("library", LibraryTool, []),
                Tool("explain", ExplainTool, ["file"]),
                Tool("run", RunTool, ["file"]),
                Tool("sweep", SweepTool, ["file", "set"]),
                Tool("render", RenderTool, ["file", "input", "output"]),
            ],
        };

        await using var server = McpServer.Create(new StdioServerTransport("ssp"), options);
        await server.RunAsync(cancellationToken);
        return 0;
    }

    private static AgentTool Tool(string name, Delegate method, string[] required) =>
        new(McpServerTool.Create(method, new McpServerToolCreateOptions { Name = name }), required);

    [Description(
        "Read how to write a netlist for ssp: the ssp directives (input, output, knob, switch), the functions of a behavioral source, "
        + "and each device model with its pin order. Call this before you write a circuit.")]
    private static string GuideTool() => McpLibrary.Guide();

    [Description(
        "Get a starter circuit (boost, fuzz, overdrive, distortion, preamp, tone control, buffer), a device model file (transistor, diode, LED, op-amp, tube, transformer), "
        + "or sample audio (a guitar riff, a speaker cabinet). With no arguments it lists the files.")]
    private static string LibraryTool(
        [Description("A file name from the list. The tool returns its text.")] string? name = null,
        [Description("A folder to save a copy of the file in. Use an absolute path. A file that exists is not replaced.")] string? folder = null) =>
        string.IsNullOrWhiteSpace(name) ? McpLibrary.List() : McpLibrary.Get(name, folder);

    // NOTE: The arguments are nullable so that a missing one reaches Require and gives a message that names it.
    // The SDK would give only "An error occurred invoking" for a missing required argument.
    [Description(
        "Measure a circuit and return numbers as JSON: the DC operating point, the gain in dB and the phase from 10 Hz to 100 kHz, "
        + "and the input and output impedance. The analysis is small-signal, so it does not show clipping. For a readable summary, call explain.")]
    private static string RunTool(
        [Description(FileArgument)] string? file = null,
        [Description(SetArgument)] string[]? set = null,
        [Description(NodesArgument)] string[]? nodes = null)
    {
        var json = Invoke(["run", Require(file, "file"), "--json", .. SetArgs(set)]);
        if (IsAll(nodes))
        {
            return json;
        }

        var result = JsonNode.Parse(json)!.AsObject();
        Shorten(result, file!, nodes);
        return result.ToJsonString();
    }

    [Description(
        "Read a circuit and report in plain English: errors and warnings, the peak and the 3 dB points of the output, the DC voltage of each node, "
        + "the response of each node and the impedances. Call this first, and when a circuit gives no output.")]
    private static string ExplainTool(
        [Description(FileArgument)] string? file = null,
        [Description(SetArgument)] string[]? set = null) =>
        Invoke(["run", Require(file, "file"), .. SetArgs(set)]);

    [Description("Run a circuit once for each value of one part and return a list of results as JSON. Use it to choose a value, for example of a coupling capacitor.")]
    private static string SweepTool(
        [Description(FileArgument)] string? file = null,
        [Description("One part and its values, for example R1=4k7,10k,22k.")] string? set = null,
        [Description(NodesArgument)] string[]? nodes = null)
    {
        var json = Invoke(["sweep", Require(file, "file"), "--json", "--set", Require(set, "set")]);
        if (IsAll(nodes))
        {
            return json;
        }

        var sweep = JsonNode.Parse(json)!.AsObject();
        foreach (var item in sweep["series"]!.AsArray())
        {
            Shorten(item!["result"]!.AsObject(), file!, nodes);
        }

        // NOTE: One line for each value, so that a reader finds a value without the size of indented JSON.
        var lines = sweep["series"]!.AsArray().Select(item => item!.ToJsonString());
        return $"{{\"part\": {sweep["part"]!.ToJsonString()}, \"series\": [\n{string.Join(",\n", lines)}\n]}}";
    }

    [Description(
        "Send a WAV file through a circuit and write the sound to a WAV file. Diodes and transistors clip here as they do in the pedal. "
        + "The answer compares the peak, the RMS and four frequency bands of the input and the output, so you can compare two renders. "
        + "The netlist must have an ssp:input line.")]
    private static string RenderTool(
        [Description(FileArgument)] string? file = null,
        [Description("Path to the input WAV file: 16-bit or 24-bit PCM, mono or stereo. Use a few seconds of sound. A minute of sound can take a minute or more.")] string? input = null,
        [Description("Path to the output WAV file. The folder must exist. A file with this name is replaced.")] string? output = null,
        [Description("The number of solver steps for each sample, 1 or more. A higher value is slower and follows fast edges more closely.")] int oversample = 1,
        [Description("Path to an impulse response WAV file, for example a speaker cabinet. It must have the sample rate of the input.")] string? ir = null)
    {
        string[] args =
        [
            "render", Require(file, "file"), "--in", Require(input, "input"), "--out", Require(output, "output"),
            "--oversample", oversample.ToString(CultureInfo.InvariantCulture),
        ];
        Invoke(ir is null ? args : [.. args, "--ir", ir]);
        return $"Wrote {Path.GetFullPath(output!)}.\n{McpLevels.Compare(ReadWav(input!), ReadWav(output!))}";
    }

    private static WavData ReadWav(string path)
    {
        using var stream = File.OpenRead(path);
        return Wav.Read(stream);
    }

    private static string Require(string? value, string name) =>
        string.IsNullOrWhiteSpace(value) ? throw new McpException($"Missing argument '{name}'.") : value;

    private static IEnumerable<string> SetArgs(string[]? set) => (set ?? []).SelectMany(s => new[] { "--set", s });

    private static bool IsAll(string[]? nodes) => nodes is [AllNodes];

    /// <summary>
    /// Keeps the response of <paramref name="nodes"/>, or of ground, input and output when it is null or empty. Drops the
    /// operating point inside subcircuits, and rounds each number to 10 digits. The result still has the shape of the schema.
    /// </summary>
    private static void Shorten(JsonObject result, string file, string[]? nodes)
    {
        foreach (var values in (result["operatingPoint"] as JsonObject ?? []).Select(p => p.Value!.AsObject()))
        {
            Keep(values, name => !NodeView.IsInternal(name));
        }

        if (result["frequencyResponse"] is JsonObject response)
        {
            var magnitude = response["magnitudeDb"]!.AsObject();
            var keep = nodes is { Length: > 0 } ? Named(magnitude, nodes) : InputAndOutput(magnitude, file);
            Keep(magnitude, keep.Contains);
            Keep(response["phaseDegrees"]!.AsObject(), keep.Contains);
        }

        Round(result);
    }

    private static HashSet<string> Named(JsonObject series, string[] nodes)
    {
        var known = new HashSet<string>(series.Select(p => p.Key), StringComparer.OrdinalIgnoreCase);
        if (nodes.FirstOrDefault(n => !known.Contains(n)) is { } unknown)
        {
            throw new McpException($"The circuit has no node '{unknown}'. Its nodes are {string.Join(", ", NodeView.Names(known, null, false))}.");
        }

        return new HashSet<string>(nodes, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The nodes of the directives, or <c>in</c> and <c>out</c>. All top-level nodes if the circuit has no such output.</summary>
    private static HashSet<string> InputAndOutput(JsonObject series, string file)
    {
        var directives = DirectiveParser.Parse(File.ReadAllText(file)).Directives;
        var keep = new HashSet<string>([NodeView.Ground, directives.Input ?? "in", directives.Output ?? "out"], StringComparer.OrdinalIgnoreCase);
        return series.Any(p => p.Key.Equals(directives.Output ?? "out", StringComparison.OrdinalIgnoreCase))
            ? keep
            : new HashSet<string>(NodeView.Names(series.Select(p => p.Key), null, false), StringComparer.OrdinalIgnoreCase);
    }

    private static void Keep(JsonObject values, Func<string, bool> keep)
    {
        foreach (var name in values.Select(p => p.Key).Where(n => !keep(n)).ToList())
        {
            values.Remove(name);
        }
    }

    private static void Round(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (name, value) in o.ToList())
                {
                    if (IsNumber(value))
                    {
                        o[name] = Rounded(value!);
                    }
                    else
                    {
                        Round(value);
                    }
                }

                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++)
                {
                    if (IsNumber(a[i]))
                    {
                        a[i] = Rounded(a[i]!);
                    }
                    else
                    {
                        Round(a[i]);
                    }
                }

                break;
        }
    }

    private static bool IsNumber(JsonNode? node) => node?.GetValueKind() == JsonValueKind.Number;

    private static JsonNode Rounded(JsonNode number) => JsonNode.Parse(
        double.Parse(number.ToJsonString(), CultureInfo.InvariantCulture).ToString("G10", CultureInfo.InvariantCulture))!;

    /// <summary>
    /// Runs a command and returns its output. An exit code of 1 from a netlist diagnostic still returns the output,
    /// as the output holds the diagnostics. A command that wrote to the error stream throws.
    /// </summary>
    private static string Invoke(string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = Program.Run(args, output, error);
        var message = error.ToString().Trim();
        if (message.StartsWith("Unhandled exception", StringComparison.Ordinal))
        {
            // NOTE: The rest is a stack trace, which tells an agent nothing about the circuit. The first line is
            // "Unhandled exception: <type>: <message>".
            var reason = message.Split('\n')[0].Split(": ", 3)[^1].Trim();
            throw new McpException($"ssp {args[0]} failed: {reason} Call explain on the netlist to check the circuit.");
        }

        if (message.Length > 0)
        {
            throw new McpException(message);
        }

        return exitCode == 0 || output.ToString().Length > 0
            ? output.ToString()
            : throw new McpException($"ssp {args[0]} exited with code {exitCode}.");
    }

    /// <summary>
    /// A tool with a schema that names its required arguments. It accepts a text where a list is expected and a list of one
    /// where a text is expected. For any other mistake it returns a message that says what to give.
    /// </summary>
    private sealed class AgentTool : DelegatingMcpServerTool
    {
        readonly string _name;
        readonly JsonObject _properties;

        public AgentTool(McpServerTool tool, string[] required)
            : base(tool)
        {
            _name = tool.ProtocolTool.Name;
            var schema = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText())!.AsObject();
            _properties = schema["properties"]?.AsObject() ?? [];
            foreach (var property in _properties.Select(p => p.Value!.AsObject()))
            {
                DropNull(property);
                if (property["items"] is JsonObject items)
                {
                    DropNull(items);
                }
            }

            if (required.Length > 0)
            {
                schema["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray());
            }

            schema["additionalProperties"] = false;
            tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schema);
        }

        public override async ValueTask<CallToolResult> InvokeAsync(
            RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken = default)
        {
            try
            {
                if (request.Params?.Arguments is { } arguments)
                {
                    request.Params.Arguments = arguments.ToDictionary(a => a.Key, a => Fit(a.Key, a.Value));
                }

                return await base.InvokeAsync(request, cancellationToken);
            }
            catch (McpException e) when (e is not McpProtocolException)
            {
                return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = e.Message }] };
            }
        }

        static void DropNull(JsonObject schema)
        {
            if (schema["type"] is JsonArray types)
            {
                schema["type"] = types.Select(t => t!.GetValue<string>()).First(t => t != "null");
            }

            if (schema.ContainsKey("default") && schema["default"] is null)
            {
                schema.Remove("default");
            }
        }

        JsonElement Fit(string name, JsonElement value)
        {
            if (_properties[name] is not { } property)
            {
                var names = _properties.Select(p => p.Key).ToList();
                throw new McpException(names.Count == 0
                    ? $"{_name} has no arguments."
                    : $"{_name} has no argument '{name}'. Its arguments are {string.Join(", ", names[..^1])} and {names[^1]}.");
            }

            var type = property["type"]!.GetValue<string>();
            var kind = value.ValueKind;
            return (type, kind) switch
            {
                (_, JsonValueKind.Null) => value,
                ("string", JsonValueKind.String) => value,
                ("string", JsonValueKind.Array) when value.GetArrayLength() == 1 && value[0].ValueKind == JsonValueKind.String => value[0],
                ("array", JsonValueKind.Array) when value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String) => value,
                ("array", JsonValueKind.String) => JsonSerializer.SerializeToElement(
                    value.GetString()!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)),
                ("integer", JsonValueKind.Number) when value.TryGetInt32(out _) => value,
                ("integer", JsonValueKind.String) when int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out _) => value,
                _ => throw new McpException(
                    $"Argument '{name}' of {_name} has the wrong type. Give {TypeName(type)}. {property["description"]!.GetValue<string>()}"),
            };
        }

        static string TypeName(string type) => type switch
        {
            "array" => "a list of texts",
            "integer" => "a whole number",
            _ => "one text",
        };
    }
}
