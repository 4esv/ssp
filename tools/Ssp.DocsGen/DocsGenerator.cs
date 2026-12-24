using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Ssp.DocsGen;

/// <summary>
/// One generated page. Source is the repo-relative Markdown path. Output is relative to the output directory. The
/// Markdown copy and the text copy have the same name with .md and .txt.
/// </summary>
public sealed record DocPage(string Source, string Output, string Title);

public static class DocsGenerator
{
    const string BlobBase = "https://github.com/4esv/ssp/blob/main/";
    const string TreeBase = "https://github.com/4esv/ssp/tree/main/";

    // Repo path of the Markdown source, and the page it becomes. Only user pages: decision records,
    // internal notes and contributor files stay in the repository.
    static readonly (string Source, string Output)[] Fixed =
    [
        ("docs/index.md", "index.html"),
        ("docs/web.md", "web.html"),
        ("docs/cli.md", "cli.html"),
        ("docs/file-format.md", "file-format.html"),
        ("models/README.md", "models.html"),
    ];

    // The tones are Axel's (aesv-ui DESIGN.md), by day and by night. The glyph is his maker's mark at the foot.
    const string Css = """
        :root { color-scheme: light dark; --ground: #ece5dc; --rule: #bfb6a9; --dim: #625d57; --ink: #241f1a; }
        @media (prefers-color-scheme: dark) { :root { --ground: #161a1f; --rule: #383d46; --dim: #918c85; --ink: #e3ded6; } }
        body { font-family: system-ui, sans-serif; line-height: 1.5; max-width: 50rem; margin: 0 auto; padding: 1rem; background: var(--ground); color: var(--ink); }
        a { color: inherit; }
        nav { font-size: 0.9rem; margin-bottom: 1.5rem; padding-bottom: 0.5rem; border-bottom: 1px solid var(--rule); }
        nav a { margin-right: 0.75rem; white-space: nowrap; display: inline-block; }
        pre { overflow-x: auto; padding: 0.5rem; background: color-mix(in srgb, var(--ink) 9%, var(--ground)); }
        code { font-family: ui-monospace, monospace; font-size: 0.9em; }
        footer { margin-top: 3rem; font-size: 0.9rem; opacity: 0.7; } footer a { color: inherit; }
        table { border-collapse: collapse; }
        th, td { border: 1px solid var(--rule); padding: 0.25rem 0.5rem; text-align: left; }
        img { max-width: 100%; }
        body::after { content: ''; display: block; margin-top: 3rem; width: 24px; height: 27px; background: var(--ink); mask: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 8 9' shape-rendering='crispEdges'%3E%3Cpath d='M4 0h2v1h-2zM3 1h3v1h-3zM2 2h1v1h-1zM5 2h2v1h-2zM1 3h2v1h-2zM6 3h1v1h-1zM1 4h2v1h-2zM6 4h2v1h-2zM1 5h4v1h-4zM6 5h2v1h-2zM1 6h2v1h-2zM6 6h2v1h-2zM1 7h2v1h-2zM6 7h2v1h-2zM0 8h3v1h-3zM5 8h3v1h-3z'/%3E%3C/svg%3E") 0 0 / 100% 100% no-repeat; }
        """;

    // A search engine shows about 70 to 160 characters. Take the first paragraphs until they fill it.
    const int MinDescription = 70;
    const int MaxDescription = 160;

    public static IReadOnlyList<DocPage> Generate(string repoRoot, string outDir)
    {
        repoRoot = Path.GetFullPath(repoRoot);
        var sources = new List<(string Source, string Output)>(Fixed);
        var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();
        var outputs = sources.ToDictionary(s => s.Source, s => s.Output, StringComparer.Ordinal);
        var parsed = sources.Select(s =>
        {
            var doc = Markdown.Parse(File.ReadAllText(Path.Combine(repoRoot, s.Source)), pipeline);
            return (s.Source, s.Output, Doc: doc, Title: TitleOf(doc, s.Source));
        }).ToList();
        var pages = parsed.Select(p => new DocPage(p.Source, p.Output, p.Title)).ToList();

        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "docs.css"), Css);
        foreach (var p in parsed)
        {
            var path = Path.Combine(outDir, p.Output);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string Address(string url, string extension) => Resolve(url, p.Source, p.Output, outputs, repoRoot, extension);
            File.WriteAllText(Path.ChangeExtension(path, ".md"),
                MarkdownCopy(File.ReadAllText(Path.Combine(repoRoot, p.Source)), p.Doc, p.Source, url => Address(url, ".md")));
            File.WriteAllText(Path.ChangeExtension(path, ".txt"), PlainText.Write(p.Doc, url => TextAddress(Address(url, ".txt"))));

            // NOTE: This changes the links in the parsed document, so the copies come first.
            foreach (var link in p.Doc.Descendants<LinkInline>())
                if (!string.IsNullOrEmpty(link.Url)) link.Url = Address(link.Url, ".html");
            var body = p.Doc.ToHtml(pipeline);
            File.WriteAllText(path, Page(p.Title, DescriptionOf(p.Doc), p.Output, pages, body));
        }
        return pages;
    }

    static string TitleOf(MarkdownDocument doc, string source)
    {
        var h1 = doc.Descendants<HeadingBlock>().FirstOrDefault(h => h.Level == 1);
        if (h1?.Inline is null) return Path.GetFileNameWithoutExtension(source);
        var sb = new StringBuilder();
        foreach (var i in h1.Inline.Descendants())
        {
            if (i is LiteralInline l) sb.Append(l.Content.ToString());
            else if (i is CodeInline c) sb.Append(c.Content);
        }
        return sb.Length > 0 ? sb.ToString() : Path.GetFileNameWithoutExtension(source);
    }

    static string Rel(string fromOutput, string toOutput)
    {
        var fromDir = Path.GetDirectoryName(fromOutput);
        if (string.IsNullOrEmpty(fromDir)) fromDir = ".";
        return Path.GetRelativePath(fromDir, toOutput).Replace('\\', '/');
    }

    /// <summary>The source with the address of each link that would not work beside the page changed. The words stay.</summary>
    static string MarkdownCopy(string markdown, MarkdownDocument doc, string source, Func<string, string> address)
    {
        foreach (var url in doc.Descendants<LinkInline>().Select(l => l.Url).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            var to = address(url);
            if (to == url) continue;
            var written = $"]({url})";
            if (!markdown.Contains(written, StringComparison.Ordinal))
                throw new InvalidDataException($"{source}: write this link as [text]({url}).");
            markdown = markdown.Replace(written, $"]({to})", StringComparison.Ordinal);
        }
        return markdown;
    }

    /// <summary>A text file has no headings to jump to, so the address of a page or a file loses its fragment.</summary>
    static string? TextAddress(string address)
    {
        if (address.Contains("://", StringComparison.Ordinal)) return address;
        var file = address.Split('#')[0];
        return file.Length == 0 ? null : file;
    }

    /// <summary>The address of a link from beside the page: a page with the given extension, or the file on GitHub.</summary>
    static string Resolve(string url, string source, string output, Dictionary<string, string> outputs, string repoRoot, string extension)
    {
        if (url.Length == 0 || url.StartsWith('#') || url.Contains("://", StringComparison.Ordinal)
            || url.StartsWith("mailto:", StringComparison.Ordinal))
            return url;
        var sourceDir = Path.GetDirectoryName(source)?.Replace('\\', '/') ?? "";
        var hash = url.IndexOf('#', StringComparison.Ordinal);
        var file = WebUtility.UrlDecode(hash < 0 ? url : url[..hash]);
        var frag = hash < 0 ? "" : url[hash..];
        var joined = sourceDir == "" ? file : sourceDir + "/" + file;
        var target = Normalize(joined)
            ?? throw new InvalidDataException($"{source}: link leaves the repo: {url}");

        if (outputs.TryGetValue(target, out var page)) return Path.ChangeExtension(Rel(output, page), extension) + frag;
        if (File.Exists(Path.Combine(repoRoot, target))) return BlobBase + target + frag;
        if (Directory.Exists(Path.Combine(repoRoot, target))) return TreeBase + target;
        throw new InvalidDataException($"{source}: link to a missing file: {url}");
    }

    static string? Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var seg in path.Split('/'))
        {
            if (seg is "" or ".") continue;
            if (seg == "..")
            {
                if (parts.Count == 0) return null;
                parts.RemoveAt(parts.Count - 1);
            }
            else parts.Add(seg);
        }
        return string.Join('/', parts);
    }

    /// <summary>The text a search engine shows under the title: the first top-level paragraphs, cut at a sentence or a word.</summary>
    static string DescriptionOf(MarkdownDocument doc)
    {
        var sb = new StringBuilder();
        foreach (var block in doc.Descendants<ParagraphBlock>().Where(p => p.Parent is MarkdownDocument))
        {
            if (block.Inline is null) continue;
            foreach (var i in block.Inline.Descendants())
            {
                // NOTE: An autolink (<https://...>) has an Url and no text, so the Url is its text.
                if (i is AutolinkInline autolink) sb.Append(autolink.Url);
                else if (i is LinkInline { FirstChild: null } link) sb.Append(link.Url);
                else if (i is LineBreakInline) sb.Append(' ');
                else if (i is LiteralInline l) sb.Append(l.Content.ToString());
                else if (i is CodeInline c) sb.Append(c.Content);
            }
            sb.Append(' ');
            if (sb.Length >= MinDescription) break;
        }
        var text = Regex.Replace(sb.ToString(), "\\s+", " ").Trim();
        if (text.Length <= MaxDescription) return text;
        // NOTE: A whole sentence reads better than a word cut, so take the last one that fits.
        var sentence = text.LastIndexOf(". ", MaxDescription - 1, StringComparison.Ordinal);
        if (sentence >= MinDescription) return text[..(sentence + 1)];
        var cut = text.LastIndexOf(' ', MaxDescription - 1);
        if (cut <= 0) cut = MaxDescription - 1;
        return text[..cut].TrimEnd(' ', ',', ';', ':') + "…";
    }

    static string Page(string title, string description, string output, IReadOnlyList<DocPage> pages, string body)
    {
        var up = string.Concat(Enumerable.Repeat("../", output.Count(c => c == '/')));
        var nav = new StringBuilder($"<a href=\"{up}../\">Home</a>");
        foreach (var p in pages)
            nav.Append($"<a href=\"{Rel(output, p.Output)}\">{WebUtility.HtmlEncode(p.Title)}</a>");
        var name = Path.GetFileNameWithoutExtension(output);
        return $"""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{WebUtility.HtmlEncode(title)}</title>
            <meta name="description" content="{WebUtility.HtmlEncode(description)}">
            <link rel="stylesheet" href="{up}docs.css">
            </head>
            <body>
            <nav>{nav}</nav>
            <main>
            {body}</main>
            <footer>
            <p>This page as <a href="{name}.md">Markdown</a> or <a href="{name}.txt">plain text</a>.</p>
            <p><a href="https://aesv.io">by Axel</a></p>
            </footer>
            </body>
            </html>
            """;
    }
}
