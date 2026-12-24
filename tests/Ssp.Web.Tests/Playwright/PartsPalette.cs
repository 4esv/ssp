using Microsoft.Playwright;
using Ssp.Web.Schematic;

namespace Ssp.Web.Tests.Playwright;

/// <summary>The parts palette shows one group at a time (#460).</summary>
static class PartsPalette
{
    /// <summary>Opens the group of a kind and gives the palette entry of the kind.</summary>
    public static async Task<ILocator> Entry(IPage page, string kind)
    {
        await page.Locator($".palette-group[data-group=\"{SchematicEdits.GroupOf(kind)}\"]").ClickAsync();
        return page.Locator($".palette-item[data-kind={kind}]");
    }
}
