namespace PrecioHerramientas.Core.Seo;

/// <summary>Datos públicos del sitio (sección "Site"; en Railway, Site__BaseUrl).</summary>
public sealed class SiteOptions
{
    public const string SectionName = "Site";

    /// <summary>Dominio público con el que se arman canonical, sitemap y robots.txt.</summary>
    public string BaseUrl { get; set; } = "https://preciomaestro.cl";

    /// <summary>Nombre visible del sitio.</summary>
    public const string Name = "PrecioMaestro";

    /// <summary>URL absoluta de <paramref name="pathAndQuery"/> ("/producto/x") en el dominio público.</summary>
    public string Absolute(string pathAndQuery) => SiteUrls.Absolute(BaseUrl, pathAndQuery);
}

public static class SiteUrls
{
    public static string Absolute(string baseUrl, string pathAndQuery)
    {
        var root = string.IsNullOrWhiteSpace(baseUrl) ? "https://preciomaestro.cl" : baseUrl.Trim().TrimEnd('/');
        return root + (pathAndQuery.StartsWith('/') ? pathAndQuery : "/" + pathAndQuery);
    }

    public static string Product(string slug) => "/producto/" + Uri.EscapeDataString(slug);

    /// <summary>URL de /buscar con los filtros dados (en orden fijo y sin los vacíos).</summary>
    public static string Search(params (string Name, string? Value)[] parameters)
    {
        var query = string.Join("&", parameters
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!.Trim())}"));
        return query.Length == 0 ? "/buscar" : "/buscar?" + query;
    }
}
