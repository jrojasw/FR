using System.Text.RegularExpressions;
using AngleSharp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using PrecioHerramientas.Core.Scraping;
using PrecioHerramientas.Scrapers.Abstractions;
using PrecioHerramientas.Scrapers.Http;
using PrecioHerramientas.Scrapers.Parsing;
using PrecioHerramientas.Scrapers.Platforms;
using PrecioHerramientas.Scrapers.Stores;
using PrecioHerramientas.Tests.Support;

namespace PrecioHerramientas.Tests;

public class ScraperParsingTests
{
    private static IOptions<ScraperOptions> OptionsFor(string key, params string[] queries) => Options.Create(new ScraperOptions
    {
        Stores = { [key] = new StoreScraperOptions { Enabled = true, DelayBetweenRequestsMs = 0, MaxPagesPerQuery = 5, Queries = queries.ToList() } },
    });

    private static async Task<List<ScrapedProduct>> CollectAsync(IAsyncEnumerable<ScrapedProduct> source)
    {
        var list = new List<ScrapedProduct>();
        await foreach (var item in source) list.Add(item);
        return list;
    }

    /// <summary>Tienda VTEX de prueba: la base sigue disponible para tiendas que exponen la API de catálogo.</summary>
    private sealed class TestVtexScraper(IHttpClientFactory factory, IOptions<ScraperOptions> options)
        : VtexScraperBase(factory, options, NullLogger.Instance)
    {
        public const string Key = "vtex-test";
        public override StoreDescriptor Store { get; } = new(Key, "Tienda VTEX", "https://www.tienda-vtex.cl");
        protected override string DefaultApiBaseUrl => "https://cuenta.vtexcommercestable.com.br";
        protected override IReadOnlyList<string> DefaultQueries { get; } = ["taladro"];
    }

    private static TestVtexScraper Vtex(HttpMessageHandler handler, IOptions<ScraperOptions>? options = null) =>
        new(new FakeHttpClientFactory(handler), options ?? OptionsFor(TestVtexScraper.Key, "taladro"));

    [Fact]
    public async Task Vtex_consulta_la_API_de_catalogo_y_mapea_precios_stock_y_variantes()
    {
        var handler = new FakeHttpHandler(req => FakeHttpHandler.Ok(
            req.RequestUri!.Query.Contains("_from=0&") ? Fixture.Read("vtex-search.json") : "[]"));

        var products = await CollectAsync(Vtex(handler).ScrapeAsync());

        // El ítem con precio 0 se descarta; la página trae menos de 50 productos, así que no pide la siguiente.
        Assert.Equal(2, products.Count);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("cuenta.vtexcommercestable.com.br", request.Host);
        Assert.Equal("/api/catalog_system/pub/products/search", request.AbsolutePath);
        Assert.Contains("ft=taladro", request.Query);

        var taladro = products[0];
        Assert.Equal("55001", taladro.ExternalId);
        // La URL pública se arma con linkText, aunque "link" apunte al dominio de VTEX.
        Assert.Equal("https://www.tienda-vtex.cl/taladro-percutor-inalambrico-20v-dcd778d2/p", taladro.Url);
        Assert.Equal(179990m, taladro.Price);
        Assert.Equal(219990m, taladro.ListPrice);
        Assert.True(taladro.IsAvailable);
        Assert.Equal("DEWALT", taladro.Brand);
        Assert.Equal("DCD778D2-B2", taladro.Model);
        Assert.Equal("7898935427473", taladro.Ean);
        Assert.Equal("Herramientas/Herramientas Eléctricas/Taladros", taladro.Category);

        var puntas = products[1];
        Assert.Equal("Juego de puntas 32 piezas", puntas.Title);   // con variantes se usa el nombre del SKU
        Assert.Equal("https://www.tienda-vtex.cl/juego-de-puntas/p", puntas.Url);
        Assert.False(puntas.IsAvailable);
    }

    [Fact]
    public async Task Vtex_falla_la_ejecucion_si_todas_las_busquedas_dan_404()
    {
        var handler = new FakeHttpHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        var scraper = Vtex(handler, OptionsFor(TestVtexScraper.Key, "taladro", "esmeril angular"));

        var error = await Assert.ThrowsAsync<ScrapeFailedException>(() => CollectAsync(scraper.ScrapeAsync()));

        Assert.Contains("todas las búsquedas fallaron", error.Message);
        Assert.Contains("HTTP 404", error.Message);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Vtex_tolera_que_falle_solo_una_busqueda()
    {
        var handler = new FakeHttpHandler(req => req.RequestUri!.Query.Contains("ft=taladro") && req.RequestUri.Query.Contains("_from=0&")
            ? FakeHttpHandler.Ok(Fixture.Read("vtex-search.json"))
            : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));

        var products = await CollectAsync(Vtex(handler, OptionsFor(TestVtexScraper.Key, "taladro", "esmeril angular")).ScrapeAsync());

        Assert.Equal(2, products.Count);
    }

    [Fact]
    public async Task Vtex_falla_si_la_API_responde_HTML_en_vez_de_JSON()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Ok("<html>Acceso denegado</html>", "text/html"));

        await Assert.ThrowsAsync<ScrapeFailedException>(() => CollectAsync(Vtex(handler).ScrapeAsync()));
    }

    [Fact]
    public async Task Vtex_permite_cambiar_el_host_de_la_API_por_configuracion()
    {
        var handler = new FakeHttpHandler(_ => FakeHttpHandler.Ok(Fixture.Read("vtex-search.json")));
        var options = Options.Create(new ScraperOptions
        {
            Stores = { [TestVtexScraper.Key] = new StoreScraperOptions { DelayBetweenRequestsMs = 0, MaxPagesPerQuery = 1, Queries = ["taladro"], ApiBaseUrl = "https://otra-api.example" } },
        });

        await CollectAsync(Vtex(handler, options).ScrapeAsync());

        Assert.Equal("otra-api.example", handler.Requests[0].Host);
    }

    [Fact]
    public void UserAgent_de_navegador_no_delata_modo_headless() =>
        Assert.Equal(
            "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/153.0.0.0 Safari/537.36",
            PlaywrightPageFetcher.DesktopChromeUserAgent("153.0.8010.12"));

    [Fact]
    public async Task JsonLd_lee_ItemList_de_productos()
    {
        var document = await PrecioHerramientas.Scrapers.Parsing.HtmlDocuments.OpenAsync(Fixture.Read("jsonld.html"), "https://tienda.example/buscar", CancellationToken.None);

        var products = JsonLdProductExtractor.Extract(document, new Uri("https://tienda.example"));

        Assert.Equal(2, products.Count);
        var sierra = products[0];
        Assert.Equal("S-77", sierra.ExternalId);
        Assert.Equal("https://tienda.example/p/sierra-cs1004", sierra.Url);
        Assert.Equal(69990m, sierra.Price);
        Assert.Equal("BLACK+DECKER", sierra.Brand);
        Assert.Equal("CS1004", sierra.Model);
        Assert.Equal("7896070511415", sierra.Ean);
        Assert.Equal("https://tienda.example/img/cs1004.jpg", sierra.ImageUrl);
        Assert.True(sierra.IsAvailable);
        Assert.False(products[1].IsAvailable);
    }

    private static IServiceProvider Fetchers(IPageFetcher http, IPageFetcher? browser = null) => new ServiceCollection()
        .AddKeyedSingleton(PageFetcherKeys.Http, http)
        .AddKeyedSingleton(PageFetcherKeys.Browser, browser ?? new FakePageFetcher(_ => throw new InvalidOperationException("No debía usarse el navegador")))
        .BuildServiceProvider();

    private static SodimacScraper Sodimac(IServiceProvider services) =>
        new(services, OptionsFor(SodimacScraper.Key, "taladro"), NullLogger<SodimacScraper>.Instance);

    [Fact]
    public void Sodimac_lee_next_data_con_precio_internet_tachado_y_rangos()
    {
        var products = Sodimac(Fetchers(new FakePageFetcher(_ => null))).ParseNextData(Fixture.Read("sodimac-next-data.json"));

        Assert.Equal(3, products.Count);   // el producto sin precio se descarta

        var roto = products[0];
        Assert.Equal("110001X", roto.ExternalId);
        Assert.Equal("SODIMAC", roto.Seller);
        // Sin parámetros de seguimiento: la misma publicación siempre tiene la misma URL.
        Assert.Equal("https://www.sodimac.cl/sodimac-cl/product/110001/rotomartillo-sds-plus-800w/110001X", roto.Url);
        Assert.Equal(149990m, roto.Price);      // precio internet, no el de tarjeta CMR
        Assert.Equal(169990m, roto.ListPrice);  // precio normal tachado
        Assert.Equal("MAKITA", roto.Brand);
        Assert.Equal("HR2470", roto.Model);     // desde topSpecifications
        Assert.Equal("https://media.falabella.com/sodimacCL/110001/w=200", roto.ImageUrl);

        var brocas = products[1];
        Assert.Equal("Imperial", brocas.Seller);   // "seller": { "name": ... }
        Assert.Equal(7990m, brocas.Price);      // rango de precios por variantes: el menor
        Assert.Equal(12990m, brocas.ListPrice);
        Assert.Equal("https://www.sodimac.cl/sodimac-cl/product/220002/set-brocas/220002", brocas.Url);
        Assert.Null(brocas.ImageUrl);

        var taladro = products[2];
        Assert.Equal("330003", taladro.ExternalId);   // sin skuId se usa productId
        Assert.Equal(59990m, taladro.Price);          // solo precio normal: ese es el que se paga
        Assert.Null(taladro.ListPrice);
    }

    [Fact]
    public void Sodimac_encuentra_results_aunque_cambie_de_lugar()
    {
        var json = """{"props":{"pageProps":{"searchData":{"results":[{"skuId":"1","displayName":"Taladro","url":"/p/1","prices":[{"type":"internetPrice","price":["10.990"]}]}]}}}}""";

        var product = Assert.Single(Sodimac(Fetchers(new FakePageFetcher(_ => null))).ParseNextData(json));

        Assert.Equal(10990m, product.Price);
    }

    [Fact]
    public async Task Sodimac_busca_por_HTTP_en_la_url_real_y_pagina()
    {
        var requested = new List<string>();
        var http = new FakePageFetcher(url =>
        {
            requested.Add(url);
            return url.Contains("buscar") ? Fixture.Read("sodimac-search.html") : "<html><script id=\"__NEXT_DATA__\">{\"props\":{\"pageProps\":{\"results\":[]}}}</script></html>";
        });

        var products = await CollectAsync(Sodimac(Fetchers(http)).ScrapeAsync());

        Assert.Equal(3, products.Count);
        Assert.Equal("https://www.sodimac.cl/sodimac-cl/buscar?Ntt=taladro&page=1", requested[0]);
        // La búsqueda redirige a una categoría y ahí se pierde "page": la página 2 se pide sobre la categoría.
        Assert.Equal("https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros?page=2", requested[1]);
        Assert.Equal(2, requested.Count);   // la página 2 vino vacía y se detuvo
    }

    [Fact]
    public async Task Sodimac_sigue_paginando_aunque_cada_pagina_empiece_con_el_mismo_patrocinado()
    {
        // Página 2 real de Sodimac: repite al comienzo el patrocinado de la página 1 y trae productos nuevos.
        const string page2 = """
            <html><script id="__NEXT_DATA__">{"props":{"pageProps":{"results":[
              {"skuId":"110001X","displayName":"Rotomartillo SDS Plus 800W HR2470","url":"/sodimac-cl/articulo/110001/rotomartillo","prices":[{"type":"internetPrice","price":["149.990"]}]},
              {"skuId":"440004","displayName":"Taladro de banco 1/2\" 350W","url":"/sodimac-cl/articulo/440004/taladro-banco","prices":[{"type":"internetPrice","price":["89.990"]}]}
            ]}}}</script></html>
            """;
        var requested = new List<string>();
        var http = new FakePageFetcher(url =>
        {
            requested.Add(url);
            return url.Contains("buscar") ? Fixture.Read("sodimac-search.html")
                : url.EndsWith("page=2") ? page2
                : "<html><script id=\"__NEXT_DATA__\">{\"props\":{\"pageProps\":{\"results\":[]}}}</script></html>";
        });

        var products = await CollectAsync(Sodimac(Fetchers(http)).ScrapeAsync());

        Assert.Equal(["110001X", "220002", "330003", "440004"], products.Select(p => p.ExternalId));
        Assert.Equal(3, requested.Count);   // página 3 vacía: ahí se detiene
    }

    // __NEXT_DATA__ mínimo de una categoría de Sodimac, con su paginación.
    private static string SodimacPage(int currentPage, string ids, string? canonical = "https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros", int count = 679)
    {
        var results = string.Join(",", ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(id =>
            "{\"skuId\":\"" + id + "\",\"displayName\":\"Taladro " + id + "\",\"brand\":\"Bosch\",\"url\":\"/sodimac-cl/articulo/" + id
            + "/taladro\",\"prices\":[{\"type\":\"internetPrice\",\"price\":[\"49.990\"]}]}"));
        var canonicalJson = canonical is null ? "" : "\"canonicalUrl\":\"" + canonical + "\",";
        var current = "/sodimac-cl/lista/cat14080023/Taladros?" + (currentPage > 1 ? "page=" + currentPage + "&" : "") + "subdomain=sodimac";
        return "<html><script id=\"__NEXT_DATA__\">{\"page\":\"/category/[[...slug]]\",\"props\":{\"pageProps\":{" + canonicalJson
            + "\"currentUrl\":\"" + current + "\","
            + "\"query\":{\"store\":\"so_com\",\"subdomain\":\"sodimac\",\"site\":\"sodimac-cl\",\"slug\":[\"cat14080023\",\"Taladros\"]},"
            + "\"pagination\":{\"count\":" + count + ",\"perPage\":48,\"totalPerPage\":48,\"currentPage\":" + currentPage + "},"
            + "\"results\":[" + results + "]}}}</script></html>";
    }

    [Fact]
    public void Sodimac_arma_la_url_de_la_categoria_aunque_no_venga_canonicalUrl()
    {
        var json = Regex.Match(SodimacPage(1, "1", canonical: null), "<script id=\"__NEXT_DATA__\">(.*)</script>", RegexOptions.Singleline).Groups[1].Value;

        var urls = NextDataProductParser.ListingUrls(json, new Uri("https://www.sodimac.cl"));

        // currentUrl sin "subdomain"; la de query.slug queda como alternativa (es la misma aquí).
        Assert.Equal(["https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros"], urls);
        Assert.Equal((1, 679, 48), NextDataProductParser.Pagination(json));
    }

    [Fact]
    public async Task Sodimac_pagina_la_categoria_aunque_no_venga_canonicalUrl()
    {
        var requested = new List<string>();
        var http = new FakePageFetcher(url =>
        {
            requested.Add(url);
            return url switch
            {
                _ when url.Contains("buscar") => SodimacPage(1, "1,2,3", canonical: null),
                _ when url.EndsWith("Taladros?page=2") => SodimacPage(2, "4,5,6", canonical: null),
                _ => SodimacPage(3, "", canonical: null, count: 6),
            };
        });

        var products = await CollectAsync(Sodimac(Fetchers(http)).ScrapeAsync());

        Assert.Equal(["1", "2", "3", "4", "5", "6"], products.Select(p => p.ExternalId));
        Assert.Equal("https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros?page=2", requested[1]);
    }

    [Fact]
    public async Task Sodimac_reintenta_con_otra_url_si_devuelve_la_pagina_1_al_pedir_la_2()
    {
        // La URL canónica pierde "page" (vuelve la página 1); la de query.slug sí pagina.
        var requested = new List<string>();
        var http = new FakePageFetcher(url =>
        {
            requested.Add(url);
            if (url.Contains("buscar")) return SodimacPage(1, "1,2,3", canonical: "https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros?promo=cyber");
            if (url.Contains("promo=cyber")) return SodimacPage(1, "1,2,3", canonical: "https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros?promo=cyber");
            if (url.EndsWith("Taladros?page=2")) return SodimacPage(2, "4,5,6");
            return SodimacPage(3, "", count: 6);
        });

        var products = await CollectAsync(Sodimac(Fetchers(http)).ScrapeAsync());

        Assert.Equal(["1", "2", "3", "4", "5", "6"], products.Select(p => p.ExternalId));
        Assert.Equal([
            "https://www.sodimac.cl/sodimac-cl/buscar?Ntt=taladro&page=1",
            "https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros?promo=cyber&page=2",
            "https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros?page=2",
        ], requested.Take(3));
    }

    [Fact]
    public async Task Sodimac_reintenta_con_navegador_una_pagina_siguiente_sin_datos()
    {
        var http = new FakePageFetcher(url => url.Contains("buscar") ? SodimacPage(1, "1,2,3")
            : url.EndsWith("page=2") ? "<html><body>Verificando…</body></html>"   // anti-bot solo en la página 2
            : SodimacPage(3, "", count: 6));
        var browserUrls = new List<string>();
        var browser = new FakePageFetcher(url => { browserUrls.Add(url); return url.EndsWith("page=2") ? SodimacPage(2, "4,5,6") : SodimacPage(3, "", count: 6); });

        var products = await CollectAsync(Sodimac(Fetchers(http, browser)).ScrapeAsync());

        Assert.Equal(["1", "2", "3", "4", "5", "6"], products.Select(p => p.ExternalId));
        Assert.Contains("https://www.sodimac.cl/sodimac-cl/lista/cat14080023/Taladros?page=2", browserUrls);
    }

    [Fact]
    public async Task Sodimac_no_reintenta_si_la_pagina_pedida_de_verdad_no_trae_nada_nuevo()
    {
        var requested = new List<string>();
        var http = new FakePageFetcher(url => { requested.Add(url); return url.Contains("buscar") ? SodimacPage(1, "1,2,3", count: 3) : SodimacPage(2, "1,2,3", count: 3); });

        var products = await CollectAsync(Sodimac(Fetchers(http)).ScrapeAsync());

        Assert.Equal(3, products.Count);
        Assert.Equal(2, requested.Count);
    }

    [Fact]
    public async Task Sodimac_usa_navegador_si_HTTP_es_bloqueado()
    {
        var http = new FakePageFetcher(_ => throw new HttpRequestException("Forbidden", null, System.Net.HttpStatusCode.Forbidden));
        var browserCalls = 0;
        var browser = new FakePageFetcher(url => { browserCalls++; return url.Contains("page=1") ? Fixture.Read("sodimac-search.html") : null; });

        var products = await CollectAsync(Sodimac(Fetchers(http, browser)).ScrapeAsync());

        Assert.Equal(3, products.Count);
        Assert.Equal(2, browserCalls);   // después del bloqueo, el resto de la ejecución va por navegador
    }

    [Fact]
    public async Task Sodimac_usa_navegador_si_HTTP_trae_una_pagina_sin_datos()
    {
        var http = new FakePageFetcher(_ => "<html><body>Verificando que eres humano…</body></html>");
        var browser = new FakePageFetcher(url => url.Contains("page=1") ? Fixture.Read("sodimac-search.html") : null);

        var products = await CollectAsync(Sodimac(Fetchers(http, browser)).ScrapeAsync());

        Assert.Equal(3, products.Count);
    }

    [Fact]
    public async Task SearchUrlTemplate_de_configuracion_reemplaza_la_url()
    {
        var requested = new List<string>();
        var options = Options.Create(new ScraperOptions
        {
            Stores = { [SodimacScraper.Key] = new StoreScraperOptions { DelayBetweenRequestsMs = 0, MaxPagesPerQuery = 1, Queries = ["sierra circular"], SearchUrlTemplate = "/nueva/busqueda?q={query}&p={page}" } },
        });
        var scraper = new SodimacScraper(Fetchers(new FakePageFetcher(url => { requested.Add(url); return null; })), options, NullLogger<SodimacScraper>.Instance);

        // La página "no existe" en el fake, así que además la ejecución queda como fallida.
        await Assert.ThrowsAsync<ScrapeFailedException>(() => CollectAsync(scraper.ScrapeAsync()));

        Assert.Equal("https://www.sodimac.cl/nueva/busqueda?q=sierra%20circular&p=1", Assert.Single(requested));
    }

    [Fact]
    public void Selectores_de_configuracion_sobrescriben_los_por_defecto()
    {
        var defaults = new ListingSelectors { Card = ".a", Title = ".t", Link = "a", Price = ".p", Brand = ".b" };

        var merged = defaults.WithOverrides(new Dictionary<string, string> { ["Card"] = ".nueva", ["Brand"] = "" });

        Assert.Equal(".nueva", merged.Card);
        Assert.Null(merged.Brand);
        Assert.Equal(".t", merged.Title);
    }

    [Theory]
    [InlineData("https://www.sodimac.cl/sodimac-cl/product/119001/lijadora-tf2131256/119001-7", "119001-7")]
    [InlineData("https://www.sodimac.cl/sodimac-cl/product/119001/lijadora-tf2131256/119001-7?exp=1#x", "119001-7")]
    [InlineData("/sodimac-cl/product/119001/lijadora-tf2131256", "119001")]
    [InlineData("https://www.sodimac.cl/sodimac-cl/category/cat123/lijadoras", null)]
    public void Sodimac_id_de_la_publicacion_sale_de_la_URL(string url, string? expected) =>
        Assert.Equal(expected, PrecioHerramientas.Scrapers.Parsing.NextDataProductParser.ListingId(url));

    [Fact]
    public async Task Sodimac_grilla_HTML_usa_el_mismo_id_que_el_JSON_y_lee_el_vendedor()
    {
        // La tarjeta trae data-key = productId; antes eso creaba una segunda oferta para la
        // misma publicación que el JSON guarda con su skuId.
        // Sin __NEXT_DATA__ la página pasa por el navegador, que entrega la grilla.
        string? Grid(string url) => url.Contains("page=1") ? Fixture.Read("sodimac-grid.html") : null;
        var products = await CollectAsync(Sodimac(Fetchers(new FakePageFetcher(Grid), new FakePageFetcher(Grid))).ScrapeAsync());

        var lijadora = Assert.Single(products);
        Assert.Equal("119001-7", lijadora.ExternalId);
        Assert.Equal("https://www.sodimac.cl/sodimac-cl/product/119001/lijadora-excentrica-320w-tf2131256/119001-7", lijadora.Url);
        Assert.Equal("Imperial", lijadora.Seller);   // "Por Imperial"
        Assert.Equal(80490m, lijadora.Price);
    }
}
