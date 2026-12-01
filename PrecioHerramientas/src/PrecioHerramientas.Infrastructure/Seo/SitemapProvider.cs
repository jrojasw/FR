using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PrecioHerramientas.Core.Seo;
using PrecioHerramientas.Infrastructure.Persistence;

namespace PrecioHerramientas.Infrastructure.Seo;

/// <summary>
/// Genera el sitemap desde la base de datos y lo guarda en memoria unas 6 horas: inicio,
/// listado de productos, tiendas, cada categoría y marca con productos, y una URL por producto
/// activo (con ofertas disponibles) con lastmod = su último cambio de precio.
/// </summary>
public sealed class SitemapProvider(AppDbContext db, IMemoryCache cache, IOptions<SiteOptions> site)
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromHours(6);
    private const string CacheKey = "seo:sitemap";

    public async Task<SitemapSet> GetAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out SitemapSet? cached) && cached is not null) return cached;
        var built = SitemapBuilder.Build(site.Value.BaseUrl, await GetUrlsAsync(ct));
        cache.Set(CacheKey, built, CacheDuration);
        return built;
    }

    public async Task<IReadOnlyList<SitemapUrl>> GetUrlsAsync(CancellationToken ct = default)
    {
        var products = await db.Products.AsNoTracking()
            .Where(p => p.OfferCount > 0)
            .OrderBy(p => p.Id)
            .Select(p => new
            {
                p.Slug,
                Category = p.Category != null ? p.Category.Slug : null,
                Brand = p.Brand != null ? p.Brand.Slug : null,
                LastPriceChange = p.Offers.Max(o => (DateTime?)o.LastPriceChangeAt),
                p.UpdatedAt,
            })
            .ToListAsync(ct);

        DateTime LastModified(DateTime? priceChange, DateTime updated) => priceChange ?? updated;
        var latest = products.Count == 0 ? (DateTime?)null : products.Max(p => LastModified(p.LastPriceChange, p.UpdatedAt));

        var urls = new List<SitemapUrl>
        {
            new("/", latest),
            new("/buscar", latest),
            new("/tiendas", latest),
        };
        urls.AddRange(products.Where(p => p.Category is not null).GroupBy(p => p.Category!).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new SitemapUrl(SiteUrls.Search(("categoria", g.Key)), g.Max(p => LastModified(p.LastPriceChange, p.UpdatedAt)))));
        urls.AddRange(products.Where(p => p.Brand is not null).GroupBy(p => p.Brand!).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new SitemapUrl(SiteUrls.Search(("marca", g.Key)), g.Max(p => LastModified(p.LastPriceChange, p.UpdatedAt)))));
        urls.AddRange(products.Select(p => new SitemapUrl(SiteUrls.Product(p.Slug), LastModified(p.LastPriceChange, p.UpdatedAt))));
        return urls;
    }
}
