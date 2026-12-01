using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.Biblioteca;

/// <summary>
/// Los filtros de origen y destino de la Biblioteca. Se filtra por el municipio y no por un texto: la matriz SICE-TAC guarda el código DANE y las tarifas
/// de SAP guardan el código de la ciudad (<c>ZC_</c>) o el de su zona (<c>ZTC_</c>), que salen del catálogo de municipios.
/// </summary>
public static class clsFiltroDeRuta
{
    public const string PrefijoZona = "ZTC_";

    /// <summary>
    /// El código DANE como lo guarda la matriz SICE-TAC (DWSice): sin los ceros iniciales («5045000» y no «05045000»). Se quitan del parámetro y no de la
    /// columna, que tiene 1,7 millones de filas. Null si no viene nada.
    /// </summary>
    public static string? CodigoDeMatriz(string? dane)
    {
        var limpio = dane?.Trim();
        if (string.IsNullOrEmpty(limpio)) return null;
        var sinCeros = limpio.TrimStart('0');
        return sinCeros.Length == 0 ? "0" : sinCeros;
    }

    /// <summary>Los dos códigos SAP del municipio (ciudad <c>ZC_</c> y zona <c>ZTC_</c>); los que el municipio no tiene no se incluyen.</summary>
    public static IReadOnlyList<string> CodigosSap(clsMunicipio municipio) =>
        new[] { municipio.NombreTarifasPlaza, municipio.ZonaTarificacion }
            .Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// null = sin filtro. Con un id que no está en el catálogo, 400 <c>MUNICIPIO_NO_ENCONTRADO</c>. Un municipio sin código SAP da una lista vacía:
    /// el filtro sigue activo y no trae nada, en vez de mostrar tarifas de otros.
    /// </summary>
    public static IReadOnlyList<string>? ResolverSap(int? municipioId, IReadOnlyDictionary<int, clsMunicipio> catalogo, string extremo)
    {
        if (municipioId is null) return null;
        if (!catalogo.TryGetValue(municipioId.Value, out var municipio))
            throw new clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", $"El municipio de {extremo} ({municipioId}) no está en el catálogo.");
        return CodigosSap(municipio);
    }

    /// <summary>Una tarifa es de zona cuando su origen o su destino es una zona de tarificación (<c>ZTC_</c>) y no una ciudad.</summary>
    public static bool EsDeZona(string? origen, string? destino) =>
        (origen?.StartsWith(PrefijoZona, StringComparison.OrdinalIgnoreCase) ?? false)
        || (destino?.StartsWith(PrefijoZona, StringComparison.OrdinalIgnoreCase) ?? false);
}
