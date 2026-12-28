using Microsoft.Playwright;

namespace Ssp.Web.Tests.Playwright;

/// <summary>Each page but the editor has one link home, "Made by Axel", in the line at its foot. The editor has none, and no page scrolls sideways.</summary>
[Collection(PlaywrightCollection.Name)]
public class HomeLinkPlaywrightTests
{
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(4);

    [PlaywrightFact]
    public Task Every_page_but_the_editor_has_one_link_home_that_covers_no_control() => Core().WaitAsync(Limit);

    static async Task Core()
    {
        var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
        Assert.Equal(0, Microsoft.Playwright.Program.Main(withDeps ? ["install", "--with-deps", "chromium"] : ["install", "chromium"]));
        var baseUrl = Environment.GetEnvironmentVariable(PlaywrightFactAttribute.BaseUrlVariable)!;
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();

        var wrong = new List<string>();
        foreach (var (width, height) in new[] { (375, 812), (1280, 800) })
        {
            var phone = width == 375;
            var context = await browser.NewContextAsync(new() { HasTouch = phone, IsMobile = phone, ViewportSize = new() { Width = width, Height = height } });
            var page = await context.NewPageAsync();
            page.SetDefaultTimeout(60_000);
            await page.AddInitScriptAsync(HelpSeen.Script);

            // NOTE: Each selector is in the page only after the app has replaced the static first paint.
            foreach (var (route, ready) in new[] { ("", "main.app .home"), ("gallery", ".gallery"), ("editor", ".schematic[data-view]"), ("not-found", "main.app h1") })
            {
                // NOTE: The test server has no fallback to index.html, so the test serves it for the other routes.
                if (route != "")
                {
                    await page.RouteAsync(baseUrl + route, async r =>
                        await r.FulfillAsync(new() { Response = await r.FetchAsync(new() { Url = baseUrl }) }));
                }
                await page.GotoAsync(baseUrl + route);
                for (var attempt = 0; ; attempt++)
                {
                    try { await page.Locator(ready).First.WaitForAsync(new() { Timeout = 30_000 }); break; }
                    catch (TimeoutException) when (attempt < 2) { await page.ReloadAsync(); }
                }
                wrong.AddRange((await page.EvaluateAsync<string[]>(Check)).Select(w => $"/{route} at {width}: {w}"));
            }
            await context.CloseAsync();
        }

        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    const string Check = """
        () => {
            const links = [...document.querySelectorAll('a[href="https://aesv.io"]')].filter((a) => a.getClientRects().length)
            const wide = document.documentElement.scrollWidth > innerWidth ? ['the page scrolls sideways'] : []
            if (location.pathname.endsWith('/editor')) return links.length ? ['a link home in the editor', ...wide] : wide
            if (links.length !== 1) return [`${links.length} links home`]
            const out = wide
            const link = links[0]
            if (link.parentElement.textContent !== 'Made by Axel') out.push(`the link stands in ${link.parentElement.textContent}`)

            const probe = document.body.appendChild(document.createElement('span'))
            probe.style.color = 'var(--dim)'
            if (getComputedStyle(link).color !== getComputedStyle(probe).color) out.push(`the link is ${getComputedStyle(link).color}`)
            probe.remove()

            link.scrollIntoView()
            const a = link.getBoundingClientRect()
            if (a.left < 0 || a.right > innerWidth || a.top < 0 || a.bottom > innerHeight) out.push('the link is not in the window')
            for (const el of document.querySelectorAll('button, input, select, textarea, a, .project-state')) {
                const b = el.getBoundingClientRect()
                if (el === link || !b.width || !b.height) continue
                const w = Math.min(a.right, b.right) - Math.max(a.left, b.left)
                const h = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top)
                if (w > 0.5 && h > 0.5) out.push(`the link is on ${el.tagName.toLowerCase()}.${el.className}`)
            }
            return out
        }
        """;
}
