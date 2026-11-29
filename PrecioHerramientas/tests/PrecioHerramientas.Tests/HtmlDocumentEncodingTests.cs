using AngleSharp;
using PrecioHerramientas.Scrapers.Parsing;

namespace PrecioHerramientas.Tests;

public class HtmlDocumentEncodingTests
{
    // Como la búsqueda de Sodimac (nov. 2026): contenido UTF-8, pero el HTML declara
    // <meta charSet="iso-8859-1"/>. El texto ya está en memoria, bien decodificado.
    private const string Html = "<html><head><meta charSet=\"iso-8859-1\"/><title>Taladros</title></head><body><p id='t'>Taladro Inalámbrico 2 Baterías Ñandú 4 1/2″</p></body></html>";

    [Fact]
    public async Task AngleSharp_sin_charset_dana_las_tildes_por_eso_existe_HtmlDocuments()
    {
        // Documenta la causa: sin Content-Type, AngleSharp obedece el meta y relee el texto como Windows-1252.
        using var document = await BrowsingContext.New(Configuration.Default).OpenAsync(req => req.Content(Html).Address("https://x.example/"));

        Assert.Equal("Taladro InalÃ¡mbrico 2 BaterÃ­as Ã‘andÃº 4 1/2â€³", document.GetElementById("t")!.TextContent);
    }

    [Fact]
    public async Task HtmlDocuments_conserva_tildes_y_enes()
    {
        using var document = await HtmlDocuments.OpenAsync(Html, "https://x.example/", CancellationToken.None);

        Assert.Equal("Taladro Inalámbrico 2 Baterías Ñandú 4 1/2″", document.GetElementById("t")!.TextContent);
        Assert.Equal("https://x.example/", document.Url);
    }
}
