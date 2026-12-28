using System.Net;
using System.Text;
using Microsoft.Playwright;

namespace Ssp.Web.Tests.Playwright;

/// <summary>The host sends no Cache-Control, so a browser keeps a page for a tenth of its age. A page from that store looks for a newer one.</summary>
[Collection(PlaywrightCollection.Name)]
public class FreshPagePlaywrightTests
{
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    [PlaywrightFact]
    public Task A_returning_visitor_gets_the_new_page_after_a_release() => Core().WaitAsync(Limit);

    static async Task Core()
    {
        var withDeps = Environment.GetEnvironmentVariable("SSP_PLAYWRIGHT_WITH_DEPS") == "1";
        Assert.Equal(0, Microsoft.Playwright.Program.Main(withDeps ? ["install", "--with-deps", "chromium"] : ["install", "chromium"]));
        using var host = new Host(5098);
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        var context = await browser.NewContextAsync();

        var first = await context.NewPageAsync();
        await first.GotoAsync(host.Url);
        Assert.Equal("release 1", await first.TitleAsync());

        host.Release = 2;
        var second = await context.NewPageAsync();
        await second.GotoAsync(host.Url);
        await Assertions.Expect(second).ToHaveTitleAsync("release 2", new() { Timeout = 10_000 });

        // NOTE: The page loads again once, not in a loop.
        await second.WaitForTimeoutAsync(1_000);
        var pages = host.Pages;
        await second.WaitForTimeoutAsync(1_000);
        Assert.Equal(pages, host.Pages);
    }

    /// <summary>Serves index.html as the live host does: with a date and a tag, and with no Cache-Control.</summary>
    sealed class Host : IDisposable
    {
        static readonly string Index = File.ReadAllText(Path.Combine(RepoPaths.Root, "src", "Ssp.Web", "wwwroot", "index.html"));

        readonly HttpListener _listener = new();
        int _pages;

        public Host(int port)
        {
            Url = $"http://127.0.0.1:{port}/";
            _listener.Prefixes.Add(Url);
            _listener.Start();
            _ = Serve();
        }

        public string Url { get; }
        public volatile int Release = 1;
        public int Pages => Volatile.Read(ref _pages);

        async Task Serve()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException) { return; }

                var response = context.Response;
                var tag = $"\"r{Release}\"";
                if (context.Request.Url!.AbsolutePath != "/") response.StatusCode = 404;
                else
                {
                    Interlocked.Increment(ref _pages);
                    response.Headers["ETag"] = tag;
                    response.Headers["Last-Modified"] = DateTime.UtcNow.AddDays(Release == 1 ? -40 : 0).ToString("R");
                    if (context.Request.Headers["If-None-Match"] == tag) response.StatusCode = 304;
                    else
                    {
                        response.ContentType = "text/html; charset=utf-8";
                        var body = Encoding.UTF8.GetBytes(Index.Replace("<title>SSP: design and simulate guitar pedal circuits</title>", $"<title>release {Release}</title>"));
                        await response.OutputStream.WriteAsync(body);
                    }
                }
                response.Close();
            }
        }

        public void Dispose() => _listener.Close();
    }
}
