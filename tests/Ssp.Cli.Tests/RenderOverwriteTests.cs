using Ssp.Core.Audio;

namespace Ssp.Cli.Tests;

/// <summary>A wrong <c>--out</c> must not destroy the circuit or the impulse response of the user.</summary>
public sealed class RenderOverwriteTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ssp-overwrite-").FullName;

    public RenderOverwriteTests()
    {
        File.Copy(RepoPaths.Fixture("clipper-bjt-si.cir"), Netlist);
        WriteWav(In, new double[100]);
        WriteWav(Ir, [1.0, 0.5]);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Netlist => Path.Combine(_dir, "pedal.cir");

    private string In => Path.Combine(_dir, "in.wav");

    private string Ir => Path.Combine(_dir, "cab.wav");

    private static void WriteWav(string path, double[] samples)
    {
        using var stream = File.Create(path);
        Wav.Write(stream, new WavData(44_100, [samples]), 24);
    }

    private static (int ExitCode, string Error) Run(params string[] args)
    {
        using var error = new StringWriter();
        var exitCode = Program.Run(args, TextWriter.Null, error);
        return (exitCode, error.ToString());
    }

    [Fact]
    public void AnOutputThatIsTheNetlistStopsAndKeepsTheNetlist()
    {
        var before = File.ReadAllBytes(Netlist);

        // The same file in another spelling.
        var (exitCode, error) = Run("render", Netlist, "--in", In, "--out", Path.Combine(_dir, ".", "pedal.cir"));

        Assert.Equal(1, exitCode);
        Assert.Contains("pedal.cir", error);
        Assert.Contains("--out", error);
        Assert.Equal(before, File.ReadAllBytes(Netlist));
    }

    [Fact]
    public void AnOutputThatIsTheImpulseResponseStopsAndKeepsIt()
    {
        var before = File.ReadAllBytes(Ir);

        var (exitCode, error) = Run("render", Netlist, "--in", In, "--out", Ir, "--ir", Ir);

        Assert.Equal(1, exitCode);
        Assert.Contains("cab.wav", error);
        Assert.Equal(before, File.ReadAllBytes(Ir));
    }

    [Fact]
    public void AnOutputThatIsTheInputStillReplacesIt()
    {
        var (exitCode, error) = Run("render", Netlist, "--in", In, "--out", In);

        Assert.True(exitCode == 0, error);
        using var stream = File.OpenRead(In);
        Assert.Equal(100, Wav.Read(stream).Channels[0].Length);
    }
}
