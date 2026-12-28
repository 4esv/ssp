using Ssp.DocsGen;

// Usage: Ssp.DocsGen <repo-root> <output-dir>
// Usage: Ssp.DocsGen --sheets <published-wwwroot>
if (args is ["--sheets", var wwwroot])
{
    SheetAddresses.Stamp(wwwroot);
    return 0;
}
if (args.Length != 2)
{
    Console.Error.WriteLine("usage: Ssp.DocsGen <repo-root> <output-dir> | --sheets <published-wwwroot>");
    return 2;
}
var pages = DocsGenerator.Generate(args[0], args[1]);
Console.WriteLine($"Ssp.DocsGen: wrote {pages.Count} pages to {args[1]}");
return 0;
