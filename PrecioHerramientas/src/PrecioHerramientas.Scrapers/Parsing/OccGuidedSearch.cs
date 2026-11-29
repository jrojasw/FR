using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrecioHerramientas.Scrapers.Parsing;

/// <summary>
/// Utilidades para la búsqueda guiada (Endeca "assembler") de Oracle Commerce Cloud:
/// <c>/ccstore/v1/assembler/pages/Default/services/guidedsearch</c>.
/// </summary>
public static partial class OccGuidedSearch
{
    /// <summary>
    /// Estado de navegación ("N-1033696118") al que el buscador redirige un término. Se busca
    /// solo bajo claves de redirección ("endeca:redirect", "redirect", "redirectUrl"...): las
    /// facetas del mismo JSON también traen estados N-..., y no son el destino.
    /// </summary>
    public static string? RedirectNavigationState(string json) => FindRedirect(json, NavigationState(), group: 0);

    /// <summary>
    /// Id de la categoría a la que el buscador redirige un término cuando la redirección es una
    /// URL del sitio: "https://www.imperial.cl/taladros/category/000300030352" → "000300030352".
    /// </summary>
    public static string? RedirectCategoryId(string json) => FindRedirect(json, CategoryPath(), group: 1);

    /// <summary>Total de <c>/ccstore/v1/products</c> (<c>totalResults</c>, pedido con totalResults=true).</summary>
    public static int? TotalResults(string json)
    {
        var match = TotalResultsField().Match(json);
        return match.Success && int.TryParse(match.Groups["n"].Value, out var total) ? total : null;
    }

    /// <summary>
    /// Disponibilidad por producto según <c>/ccstore/v1/stockStatus?products=…</c>:
    /// <c>items[] { stockStatus: "IN_STOCK" | "OUT_OF_STOCK", productSkuInventoryDetails[].productId }</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, bool> StockByProduct(string json)
    {
        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return result;
            foreach (var item in items.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("stockStatus", out var status) || status.ValueKind != JsonValueKind.String) continue;
                var available = !string.Equals(status.GetString(), "OUT_OF_STOCK", StringComparison.OrdinalIgnoreCase);
                if (!item.TryGetProperty("productSkuInventoryDetails", out var details) || details.ValueKind != JsonValueKind.Array) continue;
                foreach (var detail in details.EnumerateArray())
                {
                    if (detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("productId", out var id) && id.ValueKind == JsonValueKind.String)
                        result[id.GetString()!] = available;
                }
            }
        }
        catch (JsonException)
        {
        }
        return result;
    }

    private static string? FindRedirect(string json, Regex pattern, int group)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return FindRedirect(doc.RootElement, pattern, group, insideRedirect: false, depth: 0);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Total de registros (<c>totalNumRecs</c>) en cualquier nivel de la respuesta.</summary>
    public static int? TotalRecords(string json)
    {
        var match = TotalNumRecs().Match(json);
        return match.Success && int.TryParse(match.Groups["n"].Value, out var total) ? total : null;
    }

    private static string? FindRedirect(JsonElement element, Regex pattern, int group, bool insideRedirect, int depth)
    {
        if (depth > 24) return null;
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var inside = insideRedirect || property.Name.Contains("redirect", StringComparison.OrdinalIgnoreCase);
                    if (FindRedirect(property.Value, pattern, group, inside, depth + 1) is { } found) return found;
                }
                return null;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (FindRedirect(item, pattern, group, insideRedirect, depth + 1) is { } found) return found;
                }
                return null;
            case JsonValueKind.String when insideRedirect:
                var match = pattern.Match(element.GetString()!);
                return match.Success ? match.Groups[group].Value : null;
            default:
                return null;
        }
    }

    [GeneratedRegex(@"N-[0-9A-Za-z]+(?:Z[0-9A-Za-z]+)*")]
    private static partial Regex NavigationState();

    [GeneratedRegex(@"/category/([0-9A-Za-z_-]+)")]
    private static partial Regex CategoryPath();

    [GeneratedRegex(@"""totalResults""\s*:\s*(?<n>\d+)")]
    private static partial Regex TotalResultsField();

    [GeneratedRegex(@"""totalNumRecs""\s*:\s*(?<n>\d+)")]
    private static partial Regex TotalNumRecs();
}
