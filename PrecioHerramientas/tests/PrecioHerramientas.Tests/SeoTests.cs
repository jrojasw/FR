using System.Xml.Linq;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PrecioHerramientas.Core.Entities;
using PrecioHerramientas.Core.Seo;
using PrecioHerramientas.Infrastructure.Seo;
using PrecioHerramientas.Tests.Support;

namespace PrecioHerramientas.Tests;

public class SeoTests : IDisposable
{
    private static readonly XNamespace Sm = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private readonly TestDatabase _test = new();

    public void Dispose() => _test.Dispose();

    // ---------- robots.txt ----------

    [Fact]
    public void Robots_mantiene_los_Disallow_y_agrega_el_sitemap()
    {
        var robots = RobotsTxt.Build("https://preciomaestro.cl");

        var lines = robots.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("User-agent: *", lines[0]);
        Assert.Contains("Disallow: /ir/", lines);
        Assert.Contains("Disallow: /admin/", lines);
        Assert.Contains("Disallow: /hangfire", lines);
        Assert.Contains("Disallow: /api/", lines);
        Assert.Contains("Sitemap: https://preciomaestro.cl/sitemap.xml", lines);
    }

    [Fact]
    public void Robots_usa_la_url_base_configurada()
    {
        Assert.Contains("Sitemap: https://staging.preciomaestro.cl/sitemap.xml", RobotsTxt.Build("https://staging.preciomaestro.cl/"));
    }

    // ---------- SitemapBuilder ----------

    [Fact]
    public void Sitemap_es_un_urlset_con_urls_absolutas_y_lastmod_W3C()
    {
        var set = SitemapBuilder.Build("https://preciomaestro.cl/",
        [
            new SitemapUrl("/", new DateTime(2026, 11, 30, 12, 5, 9, DateTimeKind.Utc)),
            new SitemapUrl("/buscar?categoria=taladros&marca=black-decker", null),
        ]);

        var doc = XDocument.Parse(set.Root);
        Assert.Equal(Sm + "urlset", doc.Root!.Name);
        var urls = doc.Root.Elements(Sm + "url").ToList();
        Assert.Equal("https://preciomaestro.cl/", urls[0].Element(Sm + "loc")!.Value);
        Assert.Equal("2026-11-30T12:05:09Z", urls[0].Element(Sm + "lastmod")!.Value);
        Assert.Equal("https://preciomaestro.cl/buscar?categoria=taladros&marca=black-decker", urls[1].Element(Sm + "loc")!.Value);
        Assert.Contains("&amp;marca", set.Root);                  // el & queda escapado en el XML
        Assert.Null(urls[1].Element(Sm + "lastmod"));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", set.Root);
        Assert.Empty(set.Parts);
    }

    [Fact]
    public void Sitemap_nunca_incluye_rutas_bloqueadas_por_robots()
    {
        var set = SitemapBuilder.Build("https://preciomaestro.cl",
        [
            new SitemapUrl("/ir/15", null), new SitemapUrl("/admin/clics", null), new SitemapUrl("/hangfire", null),
            new SitemapUrl("/hangfire/jobs", null), new SitemapUrl("/api/x", null), new SitemapUrl("/irwin-herramientas", null),
        ]);

        var locs = XDocument.Parse(set.Root).Descendants(Sm + "loc").Select(l => l.Value).ToList();
        Assert.Equal(["https://preciomaestro.cl/irwin-herramientas"], locs);
    }

    [Fact]
    public void Sitemap_con_mas_urls_que_el_limite_usa_un_indice()
    {
        var urls = Enumerable.Range(1, 5).Select(i => new SitemapUrl($"/producto/p{i}", new DateTime(2026, 11, i, 0, 0, 0, DateTimeKind.Utc)));

        var set = SitemapBuilder.Build("https://preciomaestro.cl", urls, maxUrlsPerFile: 2);

        var index = XDocument.Parse(set.Root);
        Assert.Equal(Sm + "sitemapindex", index.Root!.Name);
        Assert.Equal(["https://preciomaestro.cl/sitemap-1.xml", "https://preciomaestro.cl/sitemap-2.xml", "https://preciomaestro.cl/sitemap-3.xml"],
            index.Descendants(Sm + "loc").Select(l => l.Value));
        Assert.Equal("2026-11-02T00:00:00Z", index.Descendants(Sm + "lastmod").First().Value);   // el más reciente de su parte
        Assert.Equal(3, set.Parts.Count);
        Assert.Equal(["https://preciomaestro.cl/producto/p5"], XDocument.Parse(set.Parts[2]).Descendants(Sm + "loc").Select(l => l.Value));
        Assert.Equal(5, set.UrlCount);
    }

    [Fact]
    public void El_limite_por_archivo_es_el_del_protocolo()
    {
        Assert.Equal(50_000, SitemapBuilder.MaxUrlsPerFile);
        var set = SitemapBuilder.Build("https://preciomaestro.cl", Enumerable.Range(1, 50_001).Select(i => new SitemapUrl($"/producto/p{i}", null)));
        Assert.Equal(2, set.Parts.Count);
    }

    // ---------- SitemapProvider (desde la base de datos) ----------

    private async Task SeedAsync()
    {
        var store = await _test.AddStoreAsync("sodimac");
        var taladros = new Category { Name = "Taladros", Slug = "taladros" };
        var bosch = new Brand { Name = "Bosch", Slug = "bosch" };
        var t0 = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        Product Product(string slug, int offers, DateTime updated) => new()
        {
            Name = slug, Slug = slug, Category = taladros, Brand = bosch, OfferCount = offers, UpdatedAt = updated, CreatedAt = updated,
        };
        Offer Offer(string id, Product p, DateTime changed) => new()
        {
            StoreId = store.Id, Product = p, ExternalId = id, Url = $"https://sodimac.example/{id}", Title = p.Name, Price = 1000,
            IsAvailable = true, LastPriceChangeAt = changed, LastSeenAt = changed,
        };

        var active = Product("taladro-gsr-120", 1, t0);
        var inactive = Product("taladro-agotado", 0, t0);
        _test.Db.AddRange(Offer("1", active, t0.AddDays(3)), Offer("2", active, t0.AddDays(10)), Offer("3", inactive, t0.AddDays(20)));
        await _test.Db.SaveChangesAsync();
    }

    private SitemapProvider Provider(string baseUrl = "https://preciomaestro.cl", IMemoryCache? cache = null) =>
        new(_test.NewContext(), cache ?? new MemoryCache(new MemoryCacheOptions()), Options.Create(new SiteOptions { BaseUrl = baseUrl }));

    [Fact]
    public async Task Provider_lista_inicio_categorias_marcas_y_productos_activos_con_su_ultimo_cambio_de_precio()
    {
        await SeedAsync();

        var urls = await Provider().GetUrlsAsync();

        var lastChange = new DateTime(2026, 11, 11, 0, 0, 0, DateTimeKind.Utc);   // la oferta más reciente del producto activo
        Assert.Equal(
        [
            new SitemapUrl("/", lastChange),
            new SitemapUrl("/buscar", lastChange),
            new SitemapUrl("/tiendas", lastChange),
            new SitemapUrl("/buscar?categoria=taladros", lastChange),
            new SitemapUrl("/buscar?marca=bosch", lastChange),
            new SitemapUrl("/producto/taladro-gsr-120", lastChange),
        ], urls);   // el producto sin ofertas disponibles no está
    }

    [Fact]
    public async Task Provider_arma_el_sitemap_con_la_url_base_configurada_y_lo_guarda_en_cache()
    {
        await SeedAsync();
        var cache = new MemoryCache(new MemoryCacheOptions());

        var first = await Provider("https://otro.preciomaestro.cl", cache).GetAsync();
        _test.Db.Products.First(p => p.Slug == "taladro-agotado").OfferCount = 2;
        await _test.Db.SaveChangesAsync();
        var second = await Provider("https://otro.preciomaestro.cl", cache).GetAsync();

        Assert.Contains("<loc>https://otro.preciomaestro.cl/producto/taladro-gsr-120</loc>", first.Root);
        Assert.Same(first, second);                                   // dentro de las 6 horas no se vuelve a consultar
        Assert.Equal(TimeSpan.FromHours(6), SitemapProvider.CacheDuration);
        Assert.DoesNotContain("taladro-agotado", second.Root);
    }

    [Fact]
    public void Las_urls_publicas_se_arman_en_el_dominio_publico()
    {
        var site = new SiteOptions();
        Assert.Equal("https://preciomaestro.cl/producto/taladro-%C3%B1", site.Absolute(SiteUrls.Product("taladro-ñ")));
        Assert.Equal("/buscar?q=esmeril%204%201%2F2&pagina=2", SiteUrls.Search(("q", "esmeril 4 1/2"), ("categoria", null), ("pagina", "2")));
        Assert.Equal("/buscar", SiteUrls.Search(("q", " ")));
    }
}
