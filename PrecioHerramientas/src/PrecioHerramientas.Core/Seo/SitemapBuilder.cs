using System.Globalization;
using System.Text;
using System.Xml;

namespace PrecioHerramientas.Core.Seo;

/// <summary>Una página del sitio para el sitemap: ruta relativa ("/producto/x") y última modificación.</summary>
public sealed record SitemapUrl(string Path, DateTime? LastModified);

/// <summary>
/// Sitemap ya generado: <see cref="Root"/> es /sitemap.xml (un urlset, o un índice si hay más
/// de <see cref="SitemapBuilder.MaxUrlsPerFile"/> URLs) y <see cref="Parts"/> los archivos
/// /sitemap-1.xml, /sitemap-2.xml… a los que apunta el índice.
/// </summary>
public sealed record SitemapSet(string Root, IReadOnlyList<string> Parts, int UrlCount);

public static class SitemapBuilder
{
    /// <summary>Límite del protocolo sitemaps.org por archivo.</summary>
    public const int MaxUrlsPerFile = 50_000;

    private const string Namespace = "http://www.sitemaps.org/schemas/sitemap/0.9";

    public static SitemapSet Build(string baseUrl, IEnumerable<SitemapUrl> urls, int maxUrlsPerFile = MaxUrlsPerFile)
    {
        var list = urls
            .Where(u => !IsExcluded(u.Path))
            .DistinctBy(u => u.Path, StringComparer.Ordinal)
            .ToList();

        if (list.Count <= maxUrlsPerFile)
            return new SitemapSet(UrlSet(baseUrl, list), [], list.Count);

        var parts = list.Chunk(maxUrlsPerFile).Select(chunk => (Xml: UrlSet(baseUrl, chunk), LastModified: chunk.Max(u => u.LastModified))).ToList();
        var index = Write(writer =>
        {
            writer.WriteStartElement("sitemapindex", Namespace);
            for (int i = 0; i < parts.Count; i++)
            {
                writer.WriteStartElement("sitemap");
                writer.WriteElementString("loc", SiteUrls.Absolute(baseUrl, $"/sitemap-{i + 1}.xml"));
                if (parts[i].LastModified is { } lastModified) writer.WriteElementString("lastmod", W3C(lastModified));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        });
        return new SitemapSet(index, parts.Select(p => p.Xml).ToList(), list.Count);
    }

    /// <summary>Las rutas que robots.txt bloquea nunca van al sitemap.</summary>
    public static bool IsExcluded(string path) =>
        RobotsTxt.Disallowed.Any(prefix => path.StartsWith(prefix.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
            && (path.Length == prefix.TrimEnd('/').Length || path[prefix.TrimEnd('/').Length] is '/' or '?'));

    private static string UrlSet(string baseUrl, IEnumerable<SitemapUrl> urls) => Write(writer =>
    {
        writer.WriteStartElement("urlset", Namespace);
        foreach (var url in urls)
        {
            writer.WriteStartElement("url");
            writer.WriteElementString("loc", SiteUrls.Absolute(baseUrl, url.Path));
            if (url.LastModified is { } lastModified) writer.WriteElementString("lastmod", W3C(lastModified));
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    });

    private static string W3C(DateTime value) =>
        DateTime.SpecifyKind(value, value.Kind == DateTimeKind.Unspecified ? DateTimeKind.Utc : value.Kind)
            .ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Write(Action<XmlWriter> body)
    {
        var output = new StringBuilder();
        using (var writer = XmlWriter.Create(new Utf8StringWriter(output), new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
        {
            writer.WriteStartDocument();
            body(writer);
            writer.WriteEndDocument();
        }
        return output.ToString();
    }

    // StringWriter declara UTF-16 en la cabecera XML; el sitemap se sirve en UTF-8.
    private sealed class Utf8StringWriter(StringBuilder builder) : StringWriter(builder, CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => new UTF8Encoding(false);
    }
}
