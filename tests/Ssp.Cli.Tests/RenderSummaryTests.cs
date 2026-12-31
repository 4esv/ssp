using Ssp.Core.Audio;

namespace Ssp.Cli.Tests;

/// <summary>A render says what it wrote, and warns when the file cannot hold the output.</summary>
public sealed class RenderSummaryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ssp-summary-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Out => Path.Combine(_dir, "out.wav");

    /// <summary>Renders 0.5 s of a 0.4 V DC input through a divider or an ideal gain stage.</summary>
    private string Render(string gain, string? outPath = null)
    {
        var input = Path.Combine(_dir, "in.wav");
        using (var stream = File.Create(input))
        {
            Wav.Write(stream, new WavData(44_100, [Enumerable.Repeat(0.4, 22_050).ToArray()]), 24);
        }

        var netlist = Path.Combine(_dir, "gain.cir");
        File.WriteAllText(netlist, $"Gain\n* ssp:input in\n* ssp:output out\nV1 in 0 DC 0 AC 1\nRin in 0 1meg\nE1 out 0 in 0 {gain}\nRL out 0 1k\n.end\n");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = Program.Run(["render", netlist, "--in", input, "--out", outPath ?? Out], output, error);
        Assert.True(exitCode == 0, error.ToString());
        Assert.Empty(error.ToString());
        return output.ToString();
    }

    [Fact]
    public void ARenderPrintsTheFileItsLengthAndItsPeak()
    {
        var output = Render("0.5");

        Assert.Contains("out.wav", output);
        Assert.Contains("0.50 s", output);
        Assert.Contains("44100 Hz", output);
        Assert.Contains("20 %", output);
        Assert.DoesNotContain("Warning", output);
    }

    [Fact]
    public void AnOutputAboveFullScaleGivesAWarning()
    {
        var output = Render("5");

        Assert.Contains("Warning", output);
        Assert.Contains("200 %", output);
    }

    [Fact]
    public void ASilentOutputGivesAWarning()
    {
        var output = Render("0");

        Assert.Contains("Warning", output);
        Assert.Contains("silent", output);
    }

    [Fact]
    public void ARenderToADevicePrintsNothingSoThatAPipeStaysClean()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.Empty(Render("0.5", "/dev/null"));
    }
}
