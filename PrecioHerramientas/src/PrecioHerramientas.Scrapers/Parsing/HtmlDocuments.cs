using AngleSharp;
using AngleSharp.Dom;

namespace PrecioHerramientas.Scrapers.Parsing;

/// <summary>
/// Abre con AngleSharp un HTML que ya está en memoria como texto. Hay que declarar
/// <c>charset=utf-8</c>: sin Content-Type, AngleSharp convierte el texto a bytes y lo vuelve a
/// leer como Windows-1252 si la página no trae &lt;meta charset&gt; al principio (Sodimac),
/// y "Inalámbrico" queda "InalÃ¡mbrico".
/// </summary>
public static class HtmlDocuments
{
    public static Task<IDocument> OpenAsync(string html, string url, CancellationToken ct) =>
        BrowsingContext.New(Configuration.Default).OpenAsync(response => response
            .Content(html)
            .Address(url)
            .Header("Content-Type", "text/html; charset=utf-8"), ct);
}
