using System.Text.RegularExpressions;
using Ssp.Core.Netlist;

namespace Ssp.Core.Tests;

/// <summary>
/// The documents are short and plain, for people and for agents (#426).
/// A decision record has four sections. A link points to a file that exists. A document does not
/// record how a work session went.
/// </summary>
public sealed partial class DocsLintTests
{
    static string Root => RepoPaths.Root;

    static string Decisions => Path.Combine(Root, "docs", "decisions");

    // A decision record has these four sections, in this order, and no other section.
    static readonly string[] RecordHeadings = ["## Status", "## Context", "## Decision", "## Consequences"];

    // A document does not name an agent session, a wave, or a scratchpad path.
    static readonly string[] Forbidden =
    [
        "scratchpad", ".claude/", "worktree", "agents-per-wave", "wave plan", "session config",
        "this session", "session log",
    ];

    // A document does not date a work session.
    [GeneratedRegex(@"\b20\d\d-\d\d-\d\d\b")]
    private static partial Regex WorkDate();

    [GeneratedRegex(@"\[[^\]]*\]\(([^)]+)\)")]
    private static partial Regex Link();

    // The repository documents: the two files that a person or an agent reads first, the documents
    // folder, and the two documents that the code refers to.
    static IEnumerable<string> Docs()
    {
        var fixedFiles = new[] { "README.md", "AGENTS.md", "CONTRIBUTING.md", "models/README.md" };
        var docs = Directory.GetFiles(Path.Combine(Root, "docs"), "*.md", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/'));
        return fixedFiles.Concat(docs);
    }

    static IEnumerable<string> Records() =>
        Directory.GetFiles(Decisions, "*.md")
            .Where(f => !Path.GetFileName(f).Equals("README.md", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    [Fact]
    public void The_decision_index_lists_every_record()
    {
        var records = Records().ToList();
        Assert.NotEmpty(records);
        Assert.True(File.Exists(Path.Combine(Decisions, "README.md")), "docs/decisions/README.md is missing");

        var index = File.ReadAllText(Path.Combine(Decisions, "README.md"));
        var missing = records
            .Where(r => !index.Contains(Path.GetFileName(r), StringComparison.Ordinal))
            .Select(r => Path.GetFileName(r));
        Assert.Empty(missing);
    }

    [Fact]
    public void Each_decision_record_has_the_four_sections_in_order()
    {
        var wrong = new List<string>();
        foreach (var record in Records())
        {
            var headings = File.ReadAllLines(record)
                .Where(l => l.StartsWith("## ", StringComparison.Ordinal))
                .ToArray();
            if (!headings.SequenceEqual(RecordHeadings))
                wrong.Add($"{Path.GetFileName(record)}: [{string.Join(", ", headings)}]");
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void Each_decision_record_is_at_most_sixty_lines()
    {
        var longRecords = Records()
            .Select(r => (Name: Path.GetFileName(r), Lines: File.ReadAllLines(r).Length))
            .Where(r => r.Lines > 60)
            .Select(r => $"{r.Name}: {r.Lines} lines");
        Assert.Empty(longRecords);
    }

    [Fact]
    public void Every_relative_link_points_to_a_file_that_exists()
    {
        var broken = new List<string>();
        foreach (var doc in Docs())
        {
            var text = File.ReadAllText(Path.Combine(Root, doc));
            foreach (Match match in Link().Matches(text))
            {
                var url = match.Groups[1].Value.Trim();
                if (url.StartsWith("http", StringComparison.Ordinal)
                    || url.StartsWith("mailto:", StringComparison.Ordinal)
                    || url.StartsWith('#'))
                    continue;

                // Drop a fragment and a link title. A path may be in angle brackets.
                url = url.Split(' ')[0].Split('#')[0].Trim('<', '>');
                if (url.Length == 0) continue;

                var target = Path.GetFullPath(Path.Combine(Root, Path.GetDirectoryName(doc) ?? "", url));
                if (!File.Exists(target) && !Directory.Exists(target))
                    broken.Add($"{doc}: {match.Groups[1].Value}");
            }
        }

        Assert.Empty(broken);
    }

    [GeneratedRegex(@"^(#+) (.+)$")]
    private static partial Regex Heading();

    // The headings of a document, without the lines of a code block.
    static List<(int Level, string Text)> Headings(string doc)
    {
        var headings = new List<(int, string)>();
        var code = false;
        foreach (var line in File.ReadAllLines(Path.Combine(Root, doc)))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) code = !code;
            else if (!code && Heading().Match(line) is { Success: true } m) headings.Add((m.Groups[1].Length, m.Groups[2].Value.Trim()));
        }
        return headings;
    }

    // The address of a heading on GitHub: small letters, no punctuation, and a hyphen for each space.
    static string Slug(string heading) =>
        string.Concat(heading.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Replace(' ', '-');

    [Fact]
    public void Every_link_to_a_heading_points_to_a_heading()
    {
        var broken = new List<string>();
        foreach (var doc in Docs())
        {
            foreach (Match match in Link().Matches(File.ReadAllText(Path.Combine(Root, doc))))
            {
                var url = match.Groups[1].Value.Split(' ')[0];
                if (url.Contains("://", StringComparison.Ordinal) || url.Split('#') is not [var file, var heading]) continue;
                var target = file.Length == 0 ? doc : Path.GetRelativePath(Root, Path.Combine(Root, Path.GetDirectoryName(doc) ?? "", file));
                if (!target.EndsWith(".md", StringComparison.Ordinal) || !File.Exists(Path.Combine(Root, target))) continue;
                if (!Headings(target).Any(h => Slug(h.Text) == heading)) broken.Add($"{doc}: {url}");
            }
        }

        Assert.Empty(broken);
    }

    [Fact]
    public void Each_doc_has_one_title_and_plain_headings()
    {
        var wrong = new List<string>();
        foreach (var doc in Docs())
        {
            var headings = Headings(doc);
            if (headings.Count(h => h.Level == 1) != 1 || headings[0].Level != 1) wrong.Add($"{doc}: it needs one title, at the top");
            foreach (var (before, now) in headings.Zip(headings.Skip(1)))
                if (now.Level > before.Level + 1) wrong.Add($"{doc}: '{now.Text}' skips a level");
            wrong.AddRange(headings.Where(h => h.Text[^1] is '.' or ':' or '#' || h.Text.EndsWith("(done)", StringComparison.Ordinal))
                .Select(h => $"{doc}: '{h.Text}' has an end that is not a title"));
        }

        Assert.Empty(wrong);
    }

    [GeneratedRegex(@"^(?<indent> *)```spice\n(?<text>.*?)^ *```", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Spice();

    /// <summary>A block with an end line is a whole circuit, so a reader can save it and run it.</summary>
    [Fact]
    public void Each_whole_netlist_in_a_doc_runs_with_no_error_and_no_warning()
    {
        var wrong = new List<string>();
        var count = 0;
        foreach (var doc in Docs())
        {
            foreach (Match block in Spice().Matches(File.ReadAllText(Path.Combine(Root, doc)).ReplaceLineEndings("\n")))
            {
                var text = string.Join('\n', block.Groups["text"].Value.Split('\n').Select(l => l.Trim()));
                if (!text.Contains("\n.end", StringComparison.OrdinalIgnoreCase)) continue;
                count++;
                var result = Runner.Run(text, new RunOptions { BaseDirectory = Root });
                wrong.AddRange(result.Diagnostics.Where(d => d.Severity != Severity.Info).Select(d => $"{doc}: {d.Message}"));
            }
        }

        Assert.Empty(wrong);
        Assert.True(count > 1, "The test found no netlist in the documents.");
    }

    static readonly string FileFormat = File.ReadAllText(Path.Combine(Root, "docs", "file-format.md")).ReplaceLineEndings("\n");

    [Fact]
    public void The_file_format_names_each_directive()
    {
        string[] known = ["title", "input", "output", "knob", "switch", "part"];
        var named = Regex.Matches(FileFormat, @"^\| `\* ssp:(\w+)", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(known, named);
        foreach (var name in named)
            Assert.DoesNotContain(DirectiveParser.Parse($"* ssp:{name}").Diagnostics, d => d.Message.StartsWith("Unknown", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_function_of_the_file_format_works_in_a_behavioral_source()
    {
        // NOTE: The number of arguments is not the same for each function, so one of these calls must work.
        string[] arguments = ["0.6", "0.6,0.5", "0.6,0.5,0.1", "0.6,0,0,1,1"];
        var section = FileFormat[FileFormat.IndexOf("## Expressions", StringComparison.Ordinal)..];
        var functions = section.Split('\n').Where(l => l.StartsWith('|') && !l.Contains("Operators", StringComparison.Ordinal)).Take(8)
            .SelectMany(l => Regex.Matches(l, "`([a-z][a-z0-9]*)[`(]").Select(m => m.Groups[1].Value)).Distinct().ToList();
        Assert.Contains("atan2", functions);
        Assert.Contains("table", functions);

        bool Works(string call) => !Runner.Run($"* t\nR1 out 0 1k\nV1 in 0 1\nR2 in 0 1k\nB1 out 0 V={{{call}}}\n.end\n", new RunOptions())
            .Diagnostics.Any(d => d.Severity == Severity.Error);
        Assert.All(functions, f => Assert.True(arguments.Any(a => Works($"{f}({a})")), $"The function {f} does not work."));
    }

    [Fact]
    public void No_doc_names_a_work_session()
    {
        var found = new List<string>();
        foreach (var doc in Docs())
        {
            var lines = File.ReadAllLines(Path.Combine(Root, doc));
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (var word in Forbidden.Where(w => lines[i].Contains(w, StringComparison.OrdinalIgnoreCase)))
                    found.Add($"{doc}:{i + 1}: {word}");
            }
        }

        Assert.Empty(found);
    }

    [Fact]
    public void No_doc_dates_a_work_session()
    {
        var found = new List<string>();
        foreach (var doc in Docs())
        {
            var lines = File.ReadAllLines(Path.Combine(Root, doc));
            for (var i = 0; i < lines.Length; i++)
                foreach (Match match in WorkDate().Matches(lines[i]))
                    found.Add($"{doc}:{i + 1}: {match.Value}");
        }

        Assert.Empty(found);
    }
}
