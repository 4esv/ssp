using System.Security.Cryptography;
using Ssp.DocsGen;

namespace Ssp.Web.Tests;

// NOTE: The host sends no Cache-Control, so a browser may keep a sheet by its address. A sheet with new content needs a new address.
public sealed class SheetAddressTests : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("ssp-sheets-").FullName;

    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void ThePublishedPageNamesEachSheetByItsContent()
    {
        var source = Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "wwwroot");
        Directory.CreateDirectory(Path.Combine(_root, "css"));
        var sheets = Directory.GetFiles(Path.Combine(source, "css"));
        foreach (var sheet in sheets) File.Copy(sheet, Path.Combine(_root, "css", Path.GetFileName(sheet)));
        File.Copy(Path.Combine(source, "index.html"), Path.Combine(_root, "index.html"));
        // NOTE: Publish packs the page before this step. A host that serves the packed copy would serve the old addresses.
        File.WriteAllText(Path.Combine(_root, "index.html.br"), "");
        File.WriteAllText(Path.Combine(_root, "index.html.gz"), "");

        SheetAddresses.Stamp(_root);

        var page = File.ReadAllText(Path.Combine(_root, "index.html"));
        Assert.All(sheets, s => Assert.Contains($"href=\"css/{Path.GetFileName(s)}?v={Hash(s)}\"", page));
        Assert.False(File.Exists(Path.Combine(_root, "index.html.br")));
        Assert.False(File.Exists(Path.Combine(_root, "index.html.gz")));
    }

    static string Hash(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)))[..10];
}
