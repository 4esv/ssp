using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol;

namespace Ssp.Cli;

/// <summary>
/// The files that <c>ssp mcp</c> gives to an agent: the library circuits, the models, a riff, a cabinet and the format guide.
/// They are embedded, because the package has no repository around it.
/// </summary>
internal static class McpLibrary
{
    const string Prefix = "library/";

    static readonly Assembly Assembly = typeof(McpLibrary).Assembly;

    static readonly string[] Names = Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(n => n[Prefix.Length..])
        .Order(StringComparer.Ordinal)
        .ToArray();

    /// <summary>The netlist rules, the ssp directives, the functions and the models, from the documents of the repository.</summary>
    public static string Guide() =>
        Section("guide/file-format.md", "## Directives", "## Compatibility")
        + "\n"
        + Section("guide/models.md", "## Model files", "## Get the models");

    /// <summary>One line for each file: its name and its title, or the names that it defines.</summary>
    public static string List()
    {
        var text = new StringBuilder("Circuits (complete, and they need no other file):\n");
        Append(text, Names.Where(IsCircuit), n => Regex.Match(Read(n), @"^\* ssp:title (.+?)\r?$", RegexOptions.Multiline).Groups[1].Value);
        text.Append("\nModels (write .include <file> in a netlist in the same folder):\n");
        Append(text, Names.Where(n => !IsCircuit(n) && !IsAudio(n)), Defined);
        text.Append("\nAudio for render (44.1 kHz, mono):\n");
        Append(text, Names.Where(IsAudio), n => n.StartsWith("cab-", StringComparison.Ordinal)
            ? "a synthetic speaker cabinet, for the ir argument"
            : "a synthetic palm-muted guitar riff of 2 seconds, for the input argument");
        text.Append("\nGive name to read one text file. Give name and folder to save a copy.\n");
        return text.ToString();
    }

    /// <summary>The text of a file, or the path of a copy of it when <paramref name="folder"/> is given.</summary>
    public static string Get(string name, string? folder)
    {
        // NOTE: The guide writes a model file as models/bjts.lib, so a folder in front of the name is not an error.
        var file = name.Trim().Split('/')[^1];
        var known = Names.FirstOrDefault(n => n.Equals(file, StringComparison.OrdinalIgnoreCase))
            ?? Names.FirstOrDefault(n => Path.GetFileNameWithoutExtension(n).Equals(file, StringComparison.OrdinalIgnoreCase))
            ?? throw new McpException($"The library has no file '{name}'. Its files are {string.Join(", ", Names)}.");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return IsAudio(known) ? throw new McpException($"{known} is audio. Give folder to save a copy.") : Read(known);
        }

        var target = Path.Combine(Path.GetFullPath(folder), known);
        try
        {
            Directory.CreateDirectory(folder);
            // NOTE: CreateNew, so that a call never replaces a circuit that the user changed.
            using var copy = new FileStream(target, FileMode.CreateNew);
            using var source = Assembly.GetManifestResourceStream(Prefix + known)!;
            source.CopyTo(copy);
        }
        catch (IOException) when (File.Exists(target))
        {
            throw new McpException($"{target} exists. Use it, or give another folder.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new McpException($"Cannot write {target}: {e.Message}");
        }

        return $"Saved {target}.";
    }

    static bool IsAudio(string name) => name.EndsWith(".wav", StringComparison.Ordinal);

    // NOTE: A model file can end with .cir too. Only a circuit has a title directive.
    static bool IsCircuit(string name) => !IsAudio(name) && Read(name).Contains("* ssp:title ", StringComparison.Ordinal);

    static string Defined(string name) => string.Join(", ", Regex
        .Matches(Read(name), @"^\.(model\s+\S+|subckt\s+[^\r\n]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase)
        .Select(m => m.Groups[1].Value));

    static void Append(StringBuilder text, IEnumerable<string> names, Func<string, string> about)
    {
        foreach (var name in names)
        {
            text.Append("  ").Append(name).Append(": ").Append(about(name)).Append('\n');
        }
    }

    static string Section(string resource, string from, string to)
    {
        var text = ReadResource(resource);
        var start = text.IndexOf(from, StringComparison.Ordinal);
        return text[start..text.IndexOf(to, start, StringComparison.Ordinal)];
    }

    static string Read(string name) => ReadResource(Prefix + name);

    static string ReadResource(string name)
    {
        using var stream = Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
