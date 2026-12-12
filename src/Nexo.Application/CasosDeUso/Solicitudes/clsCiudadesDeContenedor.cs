using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.Solicitudes;

/// <summary>Ciudades de levante y devolución de una línea ya resueltas: nombre guardado, municipio y banderas que se derivan de ellas.</summary>
public sealed record clsCiudadesDeContenedorResueltas(
    string? CiudadLevante, int? CiudadLevanteMunicipioId, bool LevanteDiferente,
    string? CiudadDevolucion, int? CiudadDevolucionMunicipioId, bool RetornaContenedor);

/// <summary>
/// Resuelve la ciudad de levante y la de devolución del contenedor. Con id de municipio se guarda el nombre oficial del catálogo y el id (el costeo
/// usa su DANE); sin id se guarda el texto tal cual, como siempre. Una devolución marca la línea como «retorna contenedor» y un levante en la
/// misma ciudad del origen no cuenta como levante.
/// </summary>
public static class clsCiudadesDeContenedor
{
    /// <param name="origen">Texto del origen de la línea.</param>
    /// <param name="origenMunicipioId">Municipio del origen, si se conoce; con él y el del levante la comparación es por id.</param>
    /// <param name="municipios">Catálogo de municipios por id; null si ninguna línea trajo ids.</param>
    public static clsCiudadesDeContenedorResueltas Resolver(
        int numeroLinea, string? origen, int? origenMunicipioId,
        string? ciudadLevante, int? levanteMunicipioId, string? ciudadDevolucion, int? devolucionMunicipioId,
        bool? retornaContenedor, bool? levanteDiferente, IReadOnlyDictionary<int, clsMunicipio>? municipios)
    {
        var levanteMunicipio = Buscar(numeroLinea, "levante", levanteMunicipioId, municipios);
        var devolucionMunicipio = Buscar(numeroLinea, "devolución", devolucionMunicipioId, municipios);

        var nombreLevante = clsResolucionDeCatalogos.Limpiar(levanteMunicipio?.Municipio ?? ciudadLevante);
        var nombreDevolucion = clsResolucionDeCatalogos.Limpiar(devolucionMunicipio?.Municipio ?? ciudadDevolucion);

        // Con los dos ids se compara por id; si falta alguno, por nombre (un mismo nombre existe en varios departamentos).
        var levanteEnElOrigen = levanteMunicipioId is { } l && origenMunicipioId is { } o
            ? l == o
            : nombreLevante is not null && clsResolucionDeCatalogos.Normalizar(nombreLevante) == clsResolucionDeCatalogos.Normalizar(origen);
        var hayLevante = nombreLevante is not null && !levanteEnElOrigen;

        return new clsCiudadesDeContenedorResueltas(
            hayLevante ? nombreLevante : null, hayLevante ? levanteMunicipio?.Id : null,
            (levanteDiferente ?? false) || hayLevante,
            nombreDevolucion, devolucionMunicipio?.Id,
            (retornaContenedor ?? false) || nombreDevolucion is not null);
    }

    /// <summary>
    /// Las ciudades de las líneas de <c>POST /api/solicitudes</c> y <c>lineas:bulk</c>, en el mismo orden. Estas líneas traen solo ids de municipio; el origen
    /// contra el que se compara el levante sale de la ruta de la línea. No consulta nada si ninguna línea trae ids.
    /// </summary>
    public static async Task<IReadOnlyList<clsCiudadesDeContenedorResueltas>> ResolverLineasAsync(
        IReadOnlyList<clsCrearLineaInput> lineas, Interfaces.IMunicipiosRepository municipiosCatalogo, Interfaces.IRutasCatalogoPort rutasCatalogo, CancellationToken ct)
    {
        var municipios = await clsResolucionDeCatalogos.CargarMunicipiosAsync(
            municipiosCatalogo, [], lineas.Select((l, i) => (i + 1, l.CiudadLevanteMunicipioId, l.CiudadDevolucionMunicipioId)), ct);
        var rutas = municipios is null ? [] : (await rutasCatalogo.ListarAsync(ct)).ToDictionary(r => r.Id);

        return lineas.Select((l, i) =>
        {
            var ruta = l.RutaId is { } id && rutas.TryGetValue(id, out var r) ? r : null;
            return Resolver(i + 1, ruta?.Origen, ruta?.OrigenMunicipioId, null, l.CiudadLevanteMunicipioId, null, l.CiudadDevolucionMunicipioId, null, null, municipios);
        }).ToList();
    }

    /// <summary>El municipio del id; null si no hay id y 400 <c>MUNICIPIO_NO_ENCONTRADO</c> si no está en el catálogo.</summary>
    private static clsMunicipio? Buscar(int numeroLinea, string cual, int? id, IReadOnlyDictionary<int, clsMunicipio>? municipios)
    {
        if (id is not { } i) return null;
        if (municipios is not null && municipios.TryGetValue(i, out var m)) return m;
        throw new clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", $"Línea {numeroLinea}: el municipio de {cual} {i} no existe en el catálogo.");
    }
}
