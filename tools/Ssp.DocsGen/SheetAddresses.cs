using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Ssp.DocsGen;

/// <summary>
/// A browser may keep a sheet by its address, so a sheet with new content needs a new address. The SDK writes a
/// fingerprint for scripts only.
/// </summary>
public static partial class SheetAddresses
{
    /// <summary>Adds the hash of each sheet to its address in the published index.html.</summary>
    public static void Stamp(string wwwroot)
    {
        var page = Path.Combine(wwwroot, "index.html");
        File.WriteAllText(page, Sheet().Replace(File.ReadAllText(page),
            m => $"href=\"{m.Groups[1].Value}?v={Version(File.ReadAllBytes(Path.Combine(wwwroot, m.Groups[1].Value)))}\""));
        // NOTE: Publish packs the page before this step, so the packed copies have the old addresses.
        File.Delete(page + ".br");
        File.Delete(page + ".gz");
    }

    public static string Version(byte[] sheet) => Convert.ToHexStringLower(SHA256.HashData(sheet))[..10];

    [GeneratedRegex("href=\"(css/[^\"?]+\\.css)\"")]
    private static partial Regex Sheet();
}
