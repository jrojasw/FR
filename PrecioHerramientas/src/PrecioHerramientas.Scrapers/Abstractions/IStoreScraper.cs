using PrecioHerramientas.Core.Scraping;

namespace PrecioHerramientas.Scrapers.Abstractions;

/// <summary>
/// Recolecta productos y precios de una tienda. Cada tienda tiene su propia
/// implementación; las comunes a una plataforma (VTEX, HTML, Playwright) se
/// apoyan en las clases base de <c>Platforms</c>.
/// </summary>
public interface IStoreScraper
{
    StoreDescriptor Store { get; }

    /// <summary>
    /// Devuelve los productos a medida que se descargan, para que la ingesta pueda
    /// guardarlos por lotes sin esperar a que termine todo el catálogo.
    /// </summary>
    IAsyncEnumerable<ScrapedProduct> ScrapeAsync(CancellationToken ct = default);

    /// <summary>
    /// Si es <c>true</c> (lo normal), una oferta que no apareció en la ejecución se marca agotada.
    /// Una tienda cuyo recorrido no cubre todo lo publicado (p. ej. Paris, cortado por
    /// MaxPagesPerQuery) devuelve <c>false</c>: sus ofertas se marcan agotadas solo cuando la
    /// tienda las informa sin stock.
    /// </summary>
    bool UnseenMeansUnavailable => true;
}
