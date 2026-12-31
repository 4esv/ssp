using Ssp.Core.Audio;

namespace Ssp.Cli.Tests;

/// <summary>Each mistake gives one message that names the file or the line, and says what to do next.</summary>
public sealed class BeginnerMistakeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ssp-mistake-").FullName;

    public BeginnerMistakeTests()
    {
        using var stream = File.Create(In);
        Wav.Write(stream, new WavData(44_100, [new double[100]]), 24);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Clipper => RepoPaths.Fixture("clipper-bjt-si.cir");

    private string In => Path.Combine(_dir, "in.wav");

    private string Out => Path.Combine(_dir, "out.wav");

    private string Write(string name, byte[] bytes)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string Netlist(string text)
    {
        var path = Path.Combine(_dir, "pedal.cir");
        File.WriteAllText(path, text);
        return path;
    }

    private static string Fails(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(1, Program.Run(args, output, error));
        Assert.Empty(output.ToString());
        var text = error.ToString();
        Assert.DoesNotContain("Unhandled exception", text);
        return Assert.Single(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>A mono WAV file with 8 bytes of silence in the given format.</summary>
    private static byte[] WavOf(short tag, short bits)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(44);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write(tag);
        w.Write((short)1);
        w.Write(48_000);
        w.Write(48_000 * bits / 8);
        w.Write((short)(bits / 8));
        w.Write(bits);
        w.Write("data"u8);
        w.Write(8);
        w.Write(new byte[8]);
        return stream.ToArray();
    }

    [Fact]
    public void AnMp3InputNamesTheFileAndTheFormatToUse()
    {
        var mp3 = Write("song.mp3", [0x49, 0x44, 0x33, 4, 0, 0, 0, 0, 0, 0]);

        var error = Fails("render", Clipper, "--in", mp3, "--out", Out);

        Assert.Contains("song.mp3", error);
        Assert.Contains("16-bit or 24-bit", error);
    }

    [Fact]
    public void AnEightBitInputNamesTheFileAndTheFormatToUse()
    {
        var wav = Write("old.wav", WavOf(1, 8));

        var error = Fails("render", Clipper, "--in", wav, "--out", Out);

        Assert.Contains("old.wav", error);
        Assert.Contains("16-bit or 24-bit", error);
    }

    [Fact]
    public void AnInputThatEndsInTheHeaderSaysThatItIsIncomplete()
    {
        var wav = Write("half.wav", WavOf(1, 16)[..30]);

        var error = Fails("render", Clipper, "--in", wav, "--out", Out);

        Assert.Contains("half.wav", error);
        Assert.Contains("incomplete", error);
    }

    [Fact]
    public void ABadImpulseResponseIsTheFileThatTheMessageNames()
    {
        var ir = Write("cab.wav", WavOf(1, 8));

        var error = Fails("render", Clipper, "--in", In, "--out", Out, "--ir", ir);

        Assert.Contains("cab.wav", error);
        Assert.DoesNotContain("in.wav", error);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("sweep")]
    [InlineData("render")]
    public void AWavFileInPlaceOfTheNetlistSaysThatItIsNotANetlist(string command)
    {
        string[] options = command switch
        {
            "sweep" => ["--set", "R1=1k,2k"],
            "render" => ["--in", In, "--out", Out],
            _ => [],
        };

        var error = Fails([command, In, .. options]);

        Assert.Contains("in.wav", error);
        Assert.Contains("not a netlist", error);
    }

    [Fact]
    public void ARenderWithNoInputDirectiveGivesTheLineToAdd()
    {
        var netlist = Netlist("Low-pass\nV1 in 0 AC 1\nR1 in out 1k\nC1 out 0 100n\n.end\n");

        var error = Fails("render", netlist, "--in", In, "--out", Out);

        Assert.Contains("* ssp:input", error);
    }

    [Fact]
    public void ARenderWithNoOutputNodeGivesTheLineToAdd()
    {
        var netlist = Netlist("Low-pass\n* ssp:input in\nV1 in 0 AC 1\nR1 in a 1k\nC1 a 0 100n\n.end\n");

        var error = Fails("render", netlist, "--in", In, "--out", Out);

        Assert.Contains("'out'", error);
        Assert.Contains("* ssp:output", error);
    }

    [Fact]
    public void ARenderErrorGivesTheLineOfTheNetlist()
    {
        var netlist = Netlist("Low-pass\n* ssp:input in\n* ssp:output out\nV1 in 0 AC 1\nR1 in out 1k\nC1 out 0 100 nF\n.end\n");

        var error = Fails("render", netlist, "--in", In, "--out", Out);

        Assert.Contains("line 6", error, StringComparison.OrdinalIgnoreCase);
    }
}
