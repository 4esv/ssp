using Bunit;
using Ssp.Web.Library;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

/// <summary>The landing page says what ssp does, plays it, and each of its links and files is real.</summary>
public class HomeTests : BunitContext
{
    static readonly string Wwwroot = Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "wwwroot");

    [Fact]
    public void HomeLinksToEditorAndGallery()
    {
        var hrefs = Render<Home>().FindAll("a").Select(a => a.GetAttribute("href")).ToList();

        Assert.Contains("editor", hrefs);
        Assert.Contains("gallery", hrefs);
    }

    [Fact]
    public void EveryCircuitItLinksToIsInTheLibrary()
    {
        var names = Render<Home>().FindAll("a[href^='editor#']").Select(a => a.GetAttribute("href")!["editor#".Length..]).ToList();

        Assert.True(names.Count >= 6, $"{names.Count} links to a circuit");
        Assert.All(names, n => Assert.NotNull(CircuitLibrary.Named(n)));
    }

    [Fact]
    public void EachSoundHasAFileAWaveAndALineAboutIt()
    {
        var page = Render<Home>();
        var sounds = page.FindAll("button[data-sound]").Select(b => b.GetAttribute("data-sound")!).ToList();

        Assert.Equal(["dry", "boost", "overdrive", "distortion", "fuzz"], sounds);
        Assert.Equal(sounds, page.FindAll("[data-about]").Select(p => p.GetAttribute("data-about")));
        Assert.All(sounds, s =>
        {
            Assert.True(new FileInfo(Path.Combine(Wwwroot, "demo", s + ".mp3")).Length > 10_000, $"{s}.mp3");
            Assert.StartsWith("<svg", File.ReadAllText(Path.Combine(Wwwroot, "demo", s + ".svg")).TrimStart());
        });
    }

    [Fact]
    public void EveryPictureIsInWwwroot()
    {
        var pictures = Render<Home>().FindAll("img").Select(i => i.GetAttribute("src")!).ToList();

        Assert.NotEmpty(pictures);
        Assert.All(pictures, p => Assert.True(File.Exists(Path.Combine(Wwwroot, p)), p));
    }
}
