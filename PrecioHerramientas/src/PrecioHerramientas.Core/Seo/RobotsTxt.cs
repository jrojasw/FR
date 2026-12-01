namespace PrecioHerramientas.Core.Seo;

/// <summary>robots.txt: rutas que no se indexan y la ubicación del sitemap.</summary>
public static class RobotsTxt
{
    /// <summary>Rutas fuera del índice: salidas a tiendas, administración, Hangfire y API.</summary>
    public static readonly IReadOnlyList<string> Disallowed = ["/ir/", "/admin/", "/hangfire", "/api/"];

    public static string Build(string baseUrl) =>
        "User-agent: *\n"
        + string.Concat(Disallowed.Select(path => $"Disallow: {path}\n"))
        + "\n"
        + $"Sitemap: {SiteUrls.Absolute(baseUrl, "/sitemap.xml")}\n";
}
