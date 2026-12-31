using System.Text;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Ssp.Web.Projects;

namespace Ssp.Web.Tests;

/// <summary>Import .cir gives the text of the file, for each text encoding that a circuit tool writes.</summary>
public class ProjectImportTests : BunitContext
{
    const string Netlist = "* 10 µF, ±5 %\nV1 in 0 1\nC1 in out 10µ\nR1 out 0 1k\n.END\n";

    public static TheoryData<string, byte[]> Files() => new()
    {
        { "UTF-8", Encoding.UTF8.GetBytes(Netlist) },
        { "UTF-8 with a mark", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Netlist)] },
        { "Windows Latin", Encoding.Latin1.GetBytes(Netlist) },
        { "UTF-16 with a mark", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Netlist)] },
        { "UTF-16 with no mark", Encoding.Unicode.GetBytes(Netlist) },
    };

    [Theory]
    [MemberData(nameof(Files))]
    public void ImportGivesTheTextOfTheFile(string encoding, byte[] file)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Project? opened = null;
        var bar = Render<ProjectBar>(p => p
            .Add(c => c.Store, new ProjectStore(new MemoryStore(), TimeProvider.System))
            .Add(c => c.Current, ProjectStore.New("Open", "", null))
            .Add(c => c.Open, project => opened = project));
        bar.Find("button.projects-toggle").Click();

        bar.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(file, "fuzz.cir"));

        bar.WaitForAssertion(() => Assert.NotNull(opened));
        Assert.Equal("fuzz", opened!.Name);
        Assert.True(opened.Netlist == Netlist, $"{encoding}: {opened.Netlist}");
    }
}
