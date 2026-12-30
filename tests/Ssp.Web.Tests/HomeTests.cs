using AngleSharp.Html.Parser;
using System.Text.RegularExpressions;
using Bunit;
using Ssp.DocsGen;
using Ssp.Web.Library;
using Ssp.Web.Pages;

namespace Ssp.Web.Tests;

/// <summary>The landing page says what ssp does, plays it, and each of its links and files is real.</summary>
public partial class HomeTests : BunitContext
{
    static readonly string Wwwroot = Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "wwwroot");

    [Fact]
    public void EachFirstLineSaysWhatSspIs()
    {
        const string What = "free and open source guitar pedal builder";
        string Read(params string[] path) => File.ReadAllText(Path.Combine([RepoPaths.Root, .. path]));
        var index = Read("src", "Ssp.Web", "wwwroot", "index.html");

        Assert.StartsWith(What, Render<Home>().Find("h1").TextContent.Replace((char)0xA0, ' '), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(What, Title().Match(index).Value);
        Assert.All(Description().Matches(index), d => Assert.StartsWith(What, d.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
        foreach (var opening in new[] { Read("README.md"), Read("docs", "index.md"), Read("src", "Ssp.Web", "wwwroot", "llms.txt") })
            Assert.Contains(What, opening.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[1]);
    }

    [Fact]
    public void TheThreeWaysToBuildEachHaveAStart()
    {
        var ways = Render<Home>().FindAll(".ways-to-build li");

        Assert.Equal(["Draw It", "Write It", "Ask an Agent"], ways.Select(w => w.QuerySelector("h3")!.TextContent));
        Assert.Equal(["editor", "docs/index.html#install", "docs/cli.html#ssp-mcp"], ways.Select(w => w.QuerySelector("a")!.GetAttribute("href")));
    }

    [Fact]
    public void EveryLinkIntoADocumentGoesToAHeadingThatIsThere()
    {
        var site = Directory.CreateTempSubdirectory("ssp-home-");
        try
        {
            DocsGenerator.Generate(RepoPaths.Root, Path.Combine(site.FullName, "docs"));
            var links = Render<Home>().FindAll("a[href^='docs/']").Select(a => a.GetAttribute("href")!.Split('#')).ToList();

            Assert.NotEmpty(links);
            Assert.All(links, l =>
            {
                var html = File.ReadAllText(Path.Combine(site.FullName, l[0]));
                if (l.Length > 1) Assert.Contains($"id=\"{l[1]}\"", html);
            });
        }
        finally { site.Delete(true); }
    }

    [GeneratedRegex("<title>[^<]*</title>")]
    private static partial Regex Title();

    [GeneratedRegex("(?:name|property)=\"(?:og:|twitter:)?description\" content=\"([^\"]*)\"")]
    private static partial Regex Description();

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
    public void TheFirstPaintAndTheHomePageOfferTheSameTwoWaveforms()
    {
        using var index = new HtmlParser().ParseDocument(File.ReadAllText(Path.Combine(Wwwroot, "index.html")));
        var home = Render<Home>();
        foreach (var panel in new[] { index.QuerySelector(".hear")!, home.Find(".hear") })
        {
            Assert.NotNull(panel.QuerySelector("img.wave[src='demo/overdrive.svg']"));
            Assert.NotNull(panel.QuerySelector("button[data-view=note][aria-pressed=true]"));
            Assert.NotNull(panel.QuerySelector("button[data-view=guitar][aria-pressed=false]"));
            Assert.NotNull(panel.QuerySelector("[hidden] canvas[role=img][aria-label]"));
            Assert.NotNull(panel.QuerySelector("input[type=range][aria-label]"));
        }
    }

    [Fact]
    public void EveryPictureIsInWwwroot()
    {
        var pictures = Render<Home>().FindAll("img").Select(i => i.GetAttribute("src")!).ToList();

        Assert.NotEmpty(pictures);
        Assert.All(pictures, p => Assert.True(File.Exists(Path.Combine(Wwwroot, p)), p));
    }
}
