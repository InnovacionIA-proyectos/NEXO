using Nexo.Domain.Catalogos.Entidades;
using static Nexo.Application.CasosDeUso.Solicitudes.clsResolucionDeCatalogos;

namespace Nexo.Application.CasosDeUso.Biblioteca;

/// <summary>Una búsqueda en SAP: el ORIGEN de la tarifa tiene que ser exactamente uno de <see cref="Origenes"/> y el DESTINO uno de <see cref="Destinos"/>.</summary>
public sealed record clsEtapaSap(IReadOnlyList<string> Origenes, IReadOnlyList<string> Destinos, string Criterio);

/// <summary>
/// El municipio de cada extremo de una línea para buscar sus tarifas: el que la línea ya trae (lo escogió el front del catálogo de municipios) y, solo en las
/// líneas viejas que no lo tienen, el que se llama EXACTAMENTE como el texto de la ruta. Nunca se adivina por «contiene»: «Iza» está dentro de «Manizales» y
/// «Cali» dentro de «San Calixto».
/// </summary>
public static class clsMunicipioDeLinea
{
    /// <summary>
    /// Los municipios cuyo nombre es igual al texto sin tildes, mayúsculas ni signos. Si hay de Colombia se usan solo esos (las tarifas son de rutas colombianas y el
    /// catálogo trae también Ecuador y Venezuela). Más de uno es un nombre repetido entre departamentos («Guadalupe»): se devuelven todos y quien llama decide.
    /// </summary>
    public static IReadOnlyList<clsMunicipio> PorNombreExacto(IEnumerable<clsMunicipio> catalogo, string? texto)
    {
        var buscado = Normalizar(texto);
        if (buscado.Length == 0) return [];
        var iguales = catalogo.Where(m => Normalizar(m.Municipio) == buscado).ToList();
        var colombianos = iguales.Where(m => m.Pais == "CO").ToList();
        return colombianos.Count > 0 ? colombianos : iguales;
    }

    /// <summary>El municipio con ese id; sin id (o con uno que ya no existe), el que se llama exactamente como el texto.</summary>
    public static IReadOnlyList<clsMunicipio> Resolver(IReadOnlyList<clsMunicipio> catalogo, int? municipioId, string? texto)
    {
        if (municipioId is { } id && catalogo.FirstOrDefault(m => m.Id == id) is { } m) return [m];
        return PorNombreExacto(catalogo, texto);
    }

    /// <summary>El código DANE cuando los municipios se resuelven a uno solo; con varios distintos (nombre repetido) o ninguno, null: no se adivina.</summary>
    public static string? DaneUnico(IReadOnlyList<clsMunicipio> municipios)
    {
        var codigos = municipios.Select(m => m.CodigoDane?.Trim()).Where(c => !string.IsNullOrEmpty(c)).Distinct().ToList();
        return codigos.Count == 1 ? codigos[0] : null;
    }

    /// <summary>¿El nombre es de varios municipios con códigos DANE distintos (un nombre repetido entre departamentos)? Con uno solo, o con ninguno, no es ambiguo.</summary>
    public static bool EsAmbiguo(IReadOnlyList<clsMunicipio> municipios) =>
        municipios.Select(m => m.CodigoDane?.Trim()).Where(c => !string.IsNullOrEmpty(c)).Distinct().Skip(1).Any();

    /// <summary>
    /// Las búsquedas en SAP, en orden: primero la tarifa directa (ciudad <c>ZC_</c> con ciudad <c>ZC_</c>) y, si esa no trae nada, la de zona (con la zona <c>ZTC_</c> en
    /// alguno de los extremos). Las etapas sin códigos no se buscan: un municipio sin código SAP no trae tarifas, ni las de otro.
    /// </summary>
    public static IReadOnlyList<clsEtapaSap> EtapasSap(IReadOnlyList<clsMunicipio> origen, IReadOnlyList<clsMunicipio> destino)
    {
        var etapas = new List<clsEtapaSap>();
        var ciudadOrigen = Ciudades(origen);
        var ciudadDestino = Ciudades(destino);
        if (ciudadOrigen.Count > 0 && ciudadDestino.Count > 0)
            etapas.Add(new clsEtapaSap(ciudadOrigen, ciudadDestino, $"directa · origen {string.Join(",", ciudadOrigen)} · destino {string.Join(",", ciudadDestino)}"));

        var todosOrigen = Todos(origen);
        var todosDestino = Todos(destino);
        var hayZona = origen.Concat(destino).Any(m => !string.IsNullOrWhiteSpace(m.ZonaTarificacion));
        if (hayZona && todosOrigen.Count > 0 && todosDestino.Count > 0)
            etapas.Add(new clsEtapaSap(todosOrigen, todosDestino, $"zonas · origen ({string.Join(",", todosOrigen)}) · destino ({string.Join(",", todosDestino)})"));
        return etapas;
    }

    private static List<string> Ciudades(IEnumerable<clsMunicipio> municipios) =>
        municipios.Select(m => m.NombreTarifasPlaza?.Trim()).Where(c => !string.IsNullOrEmpty(c)).Select(c => c!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static List<string> Todos(IEnumerable<clsMunicipio> municipios) =>
        municipios.SelectMany(m => new[] { m.NombreTarifasPlaza, m.ZonaTarificacion })
            .Select(c => c?.Trim()).Where(c => !string.IsNullOrEmpty(c)).Select(c => c!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
