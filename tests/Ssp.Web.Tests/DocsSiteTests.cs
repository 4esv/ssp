using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Ssp.DocsGen;

namespace Ssp.Web.Tests;

// The publish step runs the same generator into wwwroot/docs.
public sealed partial class DocsSiteTests : IDisposable
{
    readonly string _out = Path.Combine(Path.GetTempPath(), "ssp-docs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_out)) Directory.Delete(_out, true);
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ssp.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("ssp.sln not found");
    }

    [GeneratedRegex("href=\"([^\"]*)\"")]
    private static partial Regex Href();

    [GeneratedRegex(@"\]\(([^)]*)\)")]
    private static partial Regex MarkdownAddress();

    const string HomeLink = "<p>Made by <a href=\"https://aesv.io\">Axel</a></p>";

    // The site is for users. Decision records, internal notes and contributor files stay in the repository.
    static readonly string[] PublicSources =
        ["docs/index.md", "docs/web.md", "docs/cli.md", "docs/file-format.md", "models/README.md"];

    [Fact]
    public void Each_page_names_the_sheet_by_its_content()
    {
        var pages = DocsGenerator.Generate(RepoRoot(), _out);
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(_out, "docs.css"))))[..10];

        Assert.All(pages, p => Assert.Contains($"docs.css?v={hash}\"", File.ReadAllText(Path.Combine(_out, p.Output))));
    }

    [Fact]
    public void Publishes_only_the_user_pages()
    {
        var pages = DocsGenerator.Generate(RepoRoot(), _out);

        Assert.Equal(PublicSources.Order(), pages.Select(p => p.Source).Order());
        Assert.True(File.Exists(Path.Combine(_out, "index.html")));
        Assert.False(Directory.Exists(Path.Combine(_out, "decisions")));
        foreach (var page in pages)
            Assert.True(File.Exists(Path.Combine(_out, page.Output)), page.Output);
    }

    [Theory]
    [InlineData("decisions/")]
    [InlineData("Decision record")]
    [InlineData("AGENTS")]
    [InlineData("CONTRIBUTING")]
    [InlineData("architecture")]
    [InlineData("benchmarks")]
    [InlineData("spikes")]
    [InlineData("Axel")]
    [InlineData("check-doc-commands")]
    public void No_page_names_an_internal_document(string text)
    {
        var pages = DocsGenerator.Generate(RepoRoot(), _out);
        foreach (var page in pages)
        {
            // NOTE: The link home is on each page and names no document.
            var html = File.ReadAllText(Path.Combine(_out, page.Output)).Replace(HomeLink, "");
            Assert.DoesNotContain(text, html, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void No_page_has_an_md_link_or_a_link_to_a_missing_page()
    {
        var pages = DocsGenerator.Generate(RepoRoot(), _out);
        foreach (var page in pages)
        {
            var path = Path.Combine(_out, page.Output);
            var html = File.ReadAllText(path);
            foreach (Match m in Href().Matches(html))
            {
                var href = m.Groups[1].Value;
                if (href.StartsWith("http", StringComparison.Ordinal) || href.StartsWith('#')) continue;
                var file = href.Split('#', '?')[0];
                // NOTE: The one .md link is the page's own Markdown copy.
                Assert.True(!file.EndsWith(".md", StringComparison.Ordinal) || file == Path.ChangeExtension(page.Output, ".md"), $"{page.Output}: {href}");
                if (file.EndsWith('/') || file is "" or "../editor" or "../gallery") continue; // The app at ../ is not in the output.
                var target = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, file));
                Assert.True(File.Exists(target), $"{page.Output}: {href}");
            }
        }
    }

    [Fact]
    public void A_link_to_a_heading_finds_it_on_the_page()
    {
        var pages = DocsGenerator.Generate(RepoRoot(), _out);
        foreach (var page in pages)
        {
            foreach (Match m in Href().Matches(File.ReadAllText(Path.Combine(_out, page.Output))))
            {
                var href = m.Groups[1].Value;
                if (href.StartsWith("http", StringComparison.Ordinal) || href.Split('#') is not [var file, { Length: > 0 } id]) continue;
                var target = file.Length == 0 ? page.Output : file;
                if (pages.All(p => p.Output != target)) continue;
                Assert.True(File.ReadAllText(Path.Combine(_out, target)).Contains($" id=\"{id}\"", StringComparison.Ordinal), $"{page.Output}: {href}");
            }
        }
    }

    [Fact]
    public void Each_page_has_the_bar_and_the_kit_of_the_app()
    {
        var kit = Kit().Match(File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ssp.Web", "wwwroot", "index.html"))).Value;
        Assert.NotEmpty(kit);
        foreach (var page in DocsGenerator.Generate(RepoRoot(), _out))
        {
            var html = File.ReadAllText(Path.Combine(_out, page.Output));
            Assert.Contains(kit, html);
            foreach (var href in new[] { "../", "../editor", "../gallery" }) Assert.Contains($"href=\"{href}\"", html);
        }
    }

    [GeneratedRegex("https://aesv\\.io/kit/[^\"]+")]
    private static partial Regex Kit();

    [Fact]
    public void Links_to_source_files_go_to_the_GitHub_blob_URL()
    {
        DocsGenerator.Generate(RepoRoot(), _out);
        var html = File.ReadAllText(Path.Combine(_out, "index.html"));
        Assert.Contains("https://github.com/4esv/ssp/blob/main/LICENSE", html);
    }

    [Fact]
    public void The_page_title_is_the_first_heading()
    {
        DocsGenerator.Generate(RepoRoot(), _out);
        Assert.Matches("<title>[^<]+</title>", File.ReadAllText(Path.Combine(_out, "index.html")));
    }

    [Fact]
    public void Each_page_links_a_Markdown_and_a_text_copy_beside_it()
    {
        foreach (var page in DocsGenerator.Generate(RepoRoot(), _out))
        {
            var html = File.ReadAllText(Path.Combine(_out, page.Output));
            var mdName = Path.ChangeExtension(page.Output, ".md");
            var txtName = Path.ChangeExtension(page.Output, ".txt");
            Assert.Contains($"href=\"{mdName}\"", html);
            Assert.Contains($"href=\"{txtName}\"", html);

            // The Markdown copy is the source. Only the addresses differ, and each relative one opens a copy.
            var source = File.ReadAllText(Path.Combine(RepoRoot(), page.Source));
            var md = File.ReadAllText(Path.Combine(_out, mdName));
            Assert.Equal(MarkdownAddress().Replace(source, "]()"), MarkdownAddress().Replace(md, "]()"));
            foreach (Match m in MarkdownAddress().Matches(md))
            {
                var address = m.Groups[1].Value;
                if (address.StartsWith("http", StringComparison.Ordinal) || address.StartsWith('#')) continue;
                Assert.True(File.Exists(Path.Combine(_out, address.Split('#')[0])), $"{mdName}: {address}");
            }

            var txt = File.ReadAllText(Path.Combine(_out, txtName));
            Assert.StartsWith(page.Title + "\n===", txt);
            foreach (var mark in new[] { "](", "```", "|---", "<table", "<p>" }) Assert.DoesNotContain(mark, txt);
        }
    }

    [Fact]
    public void The_text_copy_keeps_the_lists_the_code_the_tables_and_the_links()
    {
        DocsGenerator.Generate(RepoRoot(), _out);
        var index = File.ReadAllText(Path.Combine(_out, "index.txt"));
        var cli = File.ReadAllText(Path.Combine(_out, "cli.txt"));

        Assert.Contains("\n1. Run a circuit. ssp run prints", index);
        Assert.Contains("\n       ssp run circuits/fixtures/rc-lowpass.cir --set R1=4k7\n", index);
        Assert.Contains("\n- CLI reference (cli.txt): every command", index);
        Assert.Contains("LICENSE (https://github.com/4esv/ssp/blob/main/LICENSE)", index);
        Assert.Contains("\nmeg     1e6\n", cli); // A narrow table has aligned columns.
        Assert.Contains("\nCode: 1\nMeaning: An error.", cli); // A wide one has a line for each cell.
    }

    [Fact]
    public void The_app_shell_and_each_docs_page_have_one_link_home()
    {
        var files = DocsGenerator.Generate(RepoRoot(), _out).Select(p => Path.Combine(_out, p.Output))
            .Append(Path.Combine(RepoRoot(), "src", "Ssp.Web", "wwwroot", "index.html"));
        foreach (var file in files)
            Assert.True(File.ReadAllText(file).Split(HomeLink).Length == 2, $"{file} does not have one link home");
    }
}
