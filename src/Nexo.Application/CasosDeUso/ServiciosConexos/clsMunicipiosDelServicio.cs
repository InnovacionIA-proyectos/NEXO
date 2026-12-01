using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.ServiciosConexos;

/// <summary>Lo que existe en <c>tbl_municipios</c>: sus ids y sus zonas de tarificación (en su forma canónica, indexadas sin mayúsculas).</summary>
public sealed record clsCatalogoDeUbicaciones(IReadOnlySet<int> Municipios, IReadOnlyDictionary<string, string> Zonas);

/// <summary>Lo que queda guardado en cada extremo: un municipio o una lista de zonas, nunca los dos.</summary>
public sealed record clsUbicacionDelServicio(
    int? OrigenMunicipioId, int? DestinoMunicipioId, IReadOnlyList<string> OrigenZonas, IReadOnlyList<string> DestinoZonas);

/// <summary>
/// Dónde está cada extremo de un servicio y su validación. Lo escoge la persona del catálogo: el backend nunca lo adivina por el nombre.
/// Almacenamiento (la ciudad de la bodega) e ITR (la ciudad del puerto) llevan el origen; el acompañamiento, origen y destino; el precinto no lleva ninguno.
/// Cada extremo lleva un municipio o una lista de zonas SAP (un servicio de región), no los dos.
/// </summary>
public static class clsMunicipiosDelServicio
{
    public sealed record clsExigencia(bool Origen, bool Destino)
    {
        public bool Ninguno => !Origen && !Destino;
    }

    public static clsExigencia DelTipo(string? tipoServicio)
    {
        var tipo = clsTexto.Normalizar(tipoServicio);
        if (tipo.StartsWith("ALMACENAMIENTO") || tipo.StartsWith("ITR")) return new(true, false);
        if (tipo.StartsWith("ACOMPAN")) return new(true, true);
        return new(false, false);
    }

    /// <summary>
    /// Lo que se guarda: solo los extremos que el tipo usa (los demás quedan vacíos). Cada extremo exige un municipio del catálogo o zonas del catálogo.
    /// <paramref name="mensaje"/> arma el texto final del error a partir de su causa («el municipio de origen no está en el catálogo»).
    /// </summary>
    public static clsUbicacionDelServicio Validar(
        string? tipoServicio, int? origenId, IReadOnlyList<string>? origenZonas, int? destinoId, IReadOnlyList<string>? destinoZonas,
        clsCatalogoDeUbicaciones catalogo, Func<string, string> mensaje)
    {
        var exige = DelTipo(tipoServicio);
        var (om, oz) = exige.Origen ? Extremo("origen", origenId, origenZonas, catalogo, mensaje, obligatorio: true) : (null, []);
        var (dm, dz) = exige.Destino ? Extremo("destino", destinoId, destinoZonas, catalogo, mensaje, obligatorio: true) : (null, []);
        return new(om, dm, oz, dz);
    }

    /// <summary>
    /// En una edición todo es opcional (lo que no viene no se toca), pero lo que viene se valida igual. Devuelve las zonas canónicas de cada extremo
    /// (<c>null</c> = no vinieron, no se tocan).
    /// </summary>
    public static (IReadOnlyList<string>? Origen, IReadOnlyList<string>? Destino) ValidarEdicion(
        int? origenId, IReadOnlyList<string>? origenZonas, int? destinoId, IReadOnlyList<string>? destinoZonas,
        clsCatalogoDeUbicaciones catalogo, Func<string, string> mensaje)
    {
        var (_, oz) = Extremo("origen", origenId, origenZonas, catalogo, mensaje, obligatorio: false);
        var (_, dz) = Extremo("destino", destinoId, destinoZonas, catalogo, mensaje, obligatorio: false);
        return (origenZonas is null ? null : oz, destinoZonas is null ? null : dz);
    }

    private static (int? Municipio, IReadOnlyList<string> Zonas) Extremo(
        string nombre, int? id, IReadOnlyList<string>? zonas, clsCatalogoDeUbicaciones catalogo, Func<string, string> mensaje, bool obligatorio)
    {
        var pedidas = (zonas ?? []).Select(z => z?.Trim() ?? string.Empty).Where(z => z.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (id is not null && pedidas.Count > 0)
            throw new clsValidationFailedException("MUNICIPIO_Y_ZONAS", mensaje($"el {nombre} lleva municipio o zonas, no los dos"));

        if (pedidas.Count > 0)
        {
            var canonicas = new List<string>();
            foreach (var z in pedidas)
            {
                if (!catalogo.Zonas.TryGetValue(z, out var canonica))
                    throw new clsValidationFailedException("ZONA_NO_ENCONTRADA", mensaje($"la zona {z} no está en el catálogo de municipios"));
                canonicas.Add(canonica);
            }
            return (null, canonicas.OrderBy(z => z, StringComparer.Ordinal).ToList());
        }

        if (id is { } m)
        {
            if (!catalogo.Municipios.Contains(m))
                throw new clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", mensaje($"el municipio de {nombre} no está en el catálogo"));
            return (m, []);
        }

        if (obligatorio)
            throw new clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", mensaje($"el municipio de {nombre} no está en el catálogo"));
        return (null, []);
    }

    /// <summary>«el origen lleva…» → «El origen lleva….» (el texto de un error de una sola creación o edición).</summary>
    public static string Oracion(string causa) => char.ToUpperInvariant(causa[0]) + causa[1..] + ".";

    public static async Task<clsCatalogoDeUbicaciones> CargarAsync(Solicitudes.Interfaces.IMunicipiosRepository municipios, CancellationToken ct)
    {
        var todos = await municipios.ListarAsync(ct);
        var zonas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var z in todos.Select(m => m.ZonaTarificacion?.Trim()).Where(z => !string.IsNullOrEmpty(z)))
            zonas.TryAdd(z!, z!);
        return new(todos.Select(m => m.Id).ToHashSet(), zonas);
    }
}
