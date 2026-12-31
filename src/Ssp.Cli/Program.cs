using System.CommandLine;
using System.CommandLine.Invocation;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Ssp.Core;
using Ssp.Core.Analysis;
using Ssp.Core.Audio;
using Ssp.Core.Netlist;
using Ssp.Core.Parts;

namespace Ssp.Cli;

/// <summary>
/// The ssp command line entry point.
/// </summary>
public static class Program
{
    static readonly PartsTable ShippedParts = LoadParts();

    public static int Main(string[] args) => Run(args, Console.Out);

    /// <summary>
    /// Runs the command line with the given arguments and writes all output to <paramref name="output"/>.
    /// Error messages go to <paramref name="error"/>, or to standard error when it is null.
    /// </summary>
    public static int Run(string[] args, TextWriter output, TextWriter? error = null)
    {
        var root = new RootCommand("Guitar pedal circuit design and simulation.");
        foreach (var option in root.Options.OfType<VersionOption>())
        {
            option.Action = new PrintVersion(output);
        }

        root.Subcommands.Add(RunCommand(output));
        root.Subcommands.Add(SweepCommand(output));
        root.Subcommands.Add(RenderCommand());
        root.Subcommands.Add(McpCommand());

        return root.Parse(args).Invoke(new InvocationConfiguration { Output = output, Error = error ?? Console.Error });
    }

    /// <summary>
    /// <c>ssp run file.cir [--json] [--set R1=4k7]</c>. Exits with 1 when a diagnostic has severity error.
    /// </summary>
    private static Command RunCommand(TextWriter output)
    {
        var file = new Argument<FileInfo>("file") { Description = "The netlist to run." };
        var json = new Option<bool>("--json") { Description = "Print the result as JSON." };
        var set = new Option<string[]>("--set")
        {
            Description = "Set a part value before the run, for example R1=4k7. Use it again for more parts.",
        };

        var command = new Command("run", "Run a netlist and print a report.") { file, json, set };
        command.SetAction(parseResult =>
        {
            var path = parseResult.GetValue(file)!;
            if (ReadNetlist(path, parseResult.InvocationConfiguration.Error) is not { } netlist)
            {
                return 1;
            }

            IReadOnlyList<Override> overrides;
            try
            {
                overrides = (parseResult.GetValue(set) ?? []).Select(Overrides.Parse).ToList();
            }
            catch (FormatException e)
            {
                parseResult.InvocationConfiguration.Error.WriteLine(e.Message);
                return 1;
            }

            var result = Runner.Run(netlist, new RunOptions(overrides: overrides) { BaseDirectory = path.DirectoryName, Parts = ShippedParts });
            var text = parseResult.GetValue(json) ? result.ToJson() : Report.Render(result);
            output.Write(text);
            if (!text.EndsWith('\n'))
            {
                output.WriteLine();
            }

            return result.Diagnostics.Any(d => d.Severity == Severity.Error) ? 1 : 0;
        });

        return command;
    }

    /// <summary>
    /// <c>ssp sweep file.cir --set R1=4k7,10k,22k [--json]</c>. Runs once for each value and gives one series for each run.
    /// Exits with 1 when a diagnostic in a run has severity error.
    /// </summary>
    private static Command SweepCommand(TextWriter output)
    {
        var file = new Argument<FileInfo>("file") { Description = "The netlist to run." };
        var json = new Option<bool>("--json") { Description = "Print the series as JSON." };
        var set = new Option<string>("--set")
        {
            Description = "The part and its values, for example R1=4k7,10k,22k.",
            Required = true,
        };

        var command = new Command("sweep", "Run a netlist once for each value of a part.") { file, json, set };
        command.SetAction(parseResult =>
        {
            var path = parseResult.GetValue(file)!;
            if (ReadNetlist(path, parseResult.InvocationConfiguration.Error) is not { } netlist)
            {
                return 1;
            }

            string part;
            List<(string Text, Override Override)> values;
            try
            {
                (part, values) = ParseSweep(parseResult.GetValue(set)!);
            }
            catch (FormatException e)
            {
                parseResult.InvocationConfiguration.Error.WriteLine(e.Message);
                return 1;
            }

            var runs = values
                .Select(v => (v.Text, v.Override, Result: Runner.Run(netlist, new RunOptions(overrides: [v.Override]) { BaseDirectory = path.DirectoryName, Parts = ShippedParts })))
                .ToList();

            var text = parseResult.GetValue(json)
                ? SweepJson(part, runs)
                : string.Join(Environment.NewLine, runs.Select(r => $"{part} = {r.Text}{Environment.NewLine}{Report.Render(r.Result)}"));
            output.Write(text);
            if (!text.EndsWith('\n'))
            {
                output.WriteLine();
            }

            return runs.Any(r => r.Result.Diagnostics.Any(d => d.Severity == Severity.Error)) ? 1 : 0;
        });

        return command;
    }

    /// <summary>
    /// <c>ssp render file.cir --in a.wav --out b.wav [--oversample N] [--ir cab.wav]</c>. Renders each channel of the input through
    /// the netlist, convolves it with the first channel of the impulse response when one is given, and writes a 24-bit WAV file with
    /// the same sample rate and length. Exits with 1 when a file is missing, the sample rates differ, or the render fails.
    /// </summary>
    private static Command RenderCommand()
    {
        var file = new Argument<FileInfo>("file") { Description = "The netlist to render through." };
        var input = new Option<FileInfo>("--in") { Description = "The input WAV file.", Required = true };
        var output = new Option<FileInfo>("--out") { Description = "The output WAV file.", Required = true };
        var oversample = new Option<int>("--oversample")
        {
            Description = "The number of solver steps for each sample.",
            DefaultValueFactory = _ => 1,
        };
        var irFile = new Option<FileInfo?>("--ir")
        {
            Description = "An impulse response WAV file, for example a cabinet. The output is convolved with it.",
        };

        var command = new Command("render", "Render a WAV file through a netlist.") { file, input, output, oversample, irFile };
        command.SetAction(parseResult =>
        {
            var error = parseResult.InvocationConfiguration.Error;
            var path = parseResult.GetValue(file)!;
            var inPath = parseResult.GetValue(input)!;
            var irPath = parseResult.GetValue(irFile);
            foreach (var f in new[] { path, inPath, irPath }.OfType<FileInfo>())
            {
                if (CheckFile(f) is { } problem)
                {
                    error.WriteLine(problem);
                    return 1;
                }
            }

            var outPath = parseResult.GetValue(output)!;
            if (Directory.Exists(outPath.FullName))
            {
                error.WriteLine($"Output {outPath.FullName} is a directory, not a file.");
                return 1;
            }

            foreach (var (source, name) in new[] { (path, "the netlist"), (irPath, "the impulse response") })
            {
                if (source is not null && IsSameFile(source, outPath))
                {
                    error.WriteLine($"Output {outPath.FullName} is {name}. The render would destroy it. Give --out another file name.");
                    return 1;
                }
            }

            if (outPath.Directory is { Exists: false })
            {
                error.WriteLine($"Cannot write {outPath.FullName}: the directory does not exist.");
                return 1;
            }

            var factor = parseResult.GetValue(oversample);
            if (factor < 1)
            {
                error.WriteLine($"Oversample {factor} must be 1 or more.");
                return 1;
            }

            if (ReadNetlist(path, error) is not { } netlist)
            {
                return 1;
            }

            var circuit = NetlistLoader.Load(netlist, path.DirectoryName);
            var diagnostics = circuit.Diagnostics.ToList();
            if (!diagnostics.Any(d => d.Severity == Severity.Error))
            {
                // NOTE: The same checks as `ssp run`, so a bad circuit stops here with a report and not in the solver.
                diagnostics.AddRange(Pot.Apply(circuit));
                diagnostics.AddRange(Switch.Apply(circuit));
                diagnostics.AddRange(Ssp.Core.Diagnostics.Diagnostics.Run(circuit));
            }

            var errors = diagnostics.Where(d => d.Severity == Severity.Error).ToList();
            if (errors.Count > 0)
            {
                errors.ForEach(d => error.WriteLine(d.Line is { } line ? $"Line {line}: {d.Message}" : d.Message));
                return 1;
            }

            if (circuit.Directives.Input is null)
            {
                error.WriteLine("The netlist has no ssp:input line, so the render has no place to put the audio in. "
                    + "Add a line with the input node, for example: * ssp:input in");
                return 1;
            }

            if (circuit.Directives.Output is null && !circuit.NodeNames.Contains("out", StringComparer.Ordinal))
            {
                error.WriteLine("The netlist has no ssp:output line and no node 'out', so the render has nothing to record. "
                    + "Add a line with the output node, for example: * ssp:output n3");
                return 1;
            }

            WavData rendered;
            try
            {
                var wav = ReadWav(inPath);
                double[]? ir = null;
                if (irPath is not null)
                {
                    var irWav = ReadWav(irPath);
                    if (irWav.SampleRate != wav.SampleRate)
                    {
                        error.WriteLine(
                            $"Impulse response sample rate {irWav.SampleRate} Hz is not the input sample rate {wav.SampleRate} Hz.");
                        return 1;
                    }

                    ir = irWav.Channels[0];
                }

                rendered = wav with
                {
                    Channels = wav.Channels
                        .Select(c => Analyses.Render(circuit, c, wav.SampleRate, factor))
                        .Select(c => ir is null ? c : Convolution.Convolve(c, ir)[..c.Length])
                        .ToArray(),
                };
            }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or InvalidOperationException
                or ArgumentException or IOException or UnauthorizedAccessException)
            {
                error.WriteLine(e.Message);
                return 1;
            }

            try
            {
                using var stream = File.Create(outPath.FullName);
                Wav.Write(stream, rendered, 24);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"Cannot write {outPath.FullName}: {e.Message}");
                return 1;
            }

            // NOTE: With --out /dev/stdout the WAV file goes down the same pipe, so any text would damage it.
            if (!outPath.FullName.StartsWith("/dev/", StringComparison.Ordinal))
            {
                WriteRenderSummary(parseResult.InvocationConfiguration.Output, outPath, rendered, diagnostics);
            }

            return 0;
        });

        return command;
    }

    /// <summary>
    /// <c>ssp mcp</c>. Serves the run, render, sweep and explain tools over MCP on standard input and output.
    /// </summary>
    private static Command McpCommand()
    {
        var command = new Command("mcp", "Serve the tools to agents over MCP on standard input and output.");
        command.SetAction((_, cancellationToken) => McpServerHost.RunAsync(cancellationToken));
        return command;
    }

    // NOTE: The file systems of Windows and macOS ignore case by default, so Pedal.cir and pedal.cir are one file there.
    private static bool IsSameFile(FileInfo a, FileInfo b) => string.Equals(
        a.FullName, b.FullName, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>Loads the shipped parts table from the embedded resource.</summary>
    private static PartsTable LoadParts()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("parts.toml")!;
        using var reader = new StreamReader(stream);
        return Parts.Parse(reader.ReadToEnd(), "parts.toml");
    }

    /// <summary>Gives one line for a file that is missing or is a directory, or null when the file is usable.</summary>
    private static string? CheckFile(FileInfo file) =>
        Directory.Exists(file.FullName) ? $"{file.FullName} is a directory, not a file."
        : file.Exists ? null
        : $"File {file.FullName} does not exist.";

    /// <summary>Reads the text of a netlist. Writes one line to <paramref name="error"/> and gives null when the file has no netlist.</summary>
    private static string? ReadNetlist(FileInfo file, TextWriter error)
    {
        var problem = CheckFile(file);
        if (problem is null)
        {
            try
            {
                var text = File.ReadAllText(file.FullName);
                if (!text.Contains('\0'))
                {
                    return text;
                }

                problem = $"{file.FullName} is not a netlist. It is not a text file. The first file must be a netlist, for example pedal.cir.";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problem = $"Cannot read {file.FullName}: {e.Message}";
            }
        }

        error.WriteLine(problem);
        return null;
    }

    /// <summary>Reads a WAV file. An exception for a bad file names the file and the formats to use.</summary>
    private static WavData ReadWav(FileInfo file)
    {
        const string Fix = "Save the audio as a 16-bit or 24-bit PCM WAV file, mono or stereo.";
        try
        {
            using var stream = file.OpenRead();
            return Wav.Read(stream);
        }
        catch (EndOfStreamException e)
        {
            throw new InvalidDataException($"Cannot read {file.FullName}: the WAV file is incomplete. {Fix}", e);
        }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException)
        {
            throw new InvalidDataException($"Cannot read {file.FullName}: {e.Message} {Fix}", e);
        }
    }

    /// <summary>Parses <c>R1=4k7,10k,22k</c> into the part and one override for each value.</summary>
    private static (string Part, List<(string Text, Override Override)> Values) ParseSweep(string text)
    {
        var parts = text.Split('=');
        if (parts.Length != 2 || parts[0].Trim().Length == 0 || parts[1].Trim().Length == 0)
        {
            throw new FormatException($"Sweep '{text}' must have the form REF=VALUE,VALUE,...");
        }

        var part = parts[0].Trim();
        var values = parts[1].Split(',')
            .Select(v => v.Trim())
            .Select(v => (v, Overrides.Parse($"{part}={v}")))
            .ToList();
        return (part, values);
    }

    /// <summary>Writes one line for the file, then one line for each warning: about the circuit, a cut output or a silent output.</summary>
    private static void WriteRenderSummary(TextWriter output, FileInfo file, WavData wav, IEnumerable<Diagnostic> diagnostics)
    {
        // The smallest step of a 24-bit file. A lower peak gives a file of zeros.
        const double Step = 1.0 / (1 << 23);
        var channels = wav.Channels.Length;
        var frames = wav.Channels[0].Length;
        var peak = wav.Channels.SelectMany(c => c).Select(Math.Abs).DefaultIfEmpty(0).Max();
        var cut = wav.Channels.Sum(c => c.Count(v => Math.Abs(v) > 1.0));

        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Wrote {file.FullName}: {(double)frames / wav.SampleRate:0.00} s, {channels} {(channels == 1 ? "channel" : "channels")}, {wav.SampleRate} Hz. The peak is {100 * peak:0.#} % of full scale."));
        foreach (var d in diagnostics.Where(d => d.Severity == Severity.Warning))
        {
            output.WriteLine(d.Line is { } line ? $"Warning, line {line}: {d.Message}" : $"Warning: {d.Message}");
        }

        if (cut > 0)
        {
            output.WriteLine($"Warning: The output is too loud for the file. {cut} of {frames * (long)channels} samples are cut at full scale, which is 1 V. "
                + "The circuit does not make this clipping. Turn down its volume control.");
        }

        if (peak < Step)
        {
            output.WriteLine("Warning: The output is silent. Check the ssp:input and ssp:output nodes and the volume control.");
        }
    }

    private static string SweepJson(string part, List<(string Text, Override Override, RunResult Result)> runs)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            w.WriteString("part", part);
            w.WriteStartArray("series");
            foreach (var run in runs)
            {
                w.WriteStartObject();
                w.WriteString("value", run.Text);
                w.WriteNumber("number", run.Override.Value);
                w.WritePropertyName("result");
                w.WriteRawValue(run.Result.ToJson());
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private sealed class PrintVersion(TextWriter output) : SynchronousCommandLineAction
    {
        public override int Invoke(ParseResult parseResult)
        {
            foreach (var line in EngineInfo.VersionLines())
            {
                output.WriteLine(line);
            }

            return 0;
        }
    }
}
