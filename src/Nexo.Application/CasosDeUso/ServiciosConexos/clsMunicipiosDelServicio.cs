using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.ServiciosConexos;

/// <summary>
/// Qué municipios lleva cada tipo de servicio y su validación. El municipio lo escoge la persona del catálogo de municipios: el backend nunca lo adivina por el nombre.
/// Almacenamiento (la ciudad de la bodega) e ITR (la ciudad del puerto) llevan el de origen; el acompañamiento, origen y destino; el precinto no lleva ninguno.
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
    /// Los ids que se guardan: solo los de los extremos que el tipo usa (los demás quedan vacíos). Exige que cada uno venga y exista en <paramref name="catalogo"/>.
    /// <paramref name="mensajeDe"/> arma el texto del error con el extremo («origen» o «destino»).
    /// </summary>
    public static (int? Origen, int? Destino) Validar(
        string? tipoServicio, int? origenId, int? destinoId, IReadOnlySet<int> catalogo, Func<string, string> mensajeDe)
    {
        var exige = DelTipo(tipoServicio);
        int? origen = null, destino = null;
        if (exige.Origen)
        {
            if (origenId is not { } o || !catalogo.Contains(o)) throw new clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", mensajeDe("origen"));
            origen = o;
        }
        if (exige.Destino)
        {
            if (destinoId is not { } d || !catalogo.Contains(d)) throw new clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", mensajeDe("destino"));
            destino = d;
        }
        return (origen, destino);
    }

    /// <summary>En una edición los ids son opcionales (null = no se tocan); los que vienen tienen que existir.</summary>
    public static void ValidarOpcionales(int? origenId, int? destinoId, IReadOnlySet<int> catalogo)
    {
        if (origenId is { } o && !catalogo.Contains(o))
            throw new clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", "El municipio de origen no está en el catálogo.");
        if (destinoId is { } d && !catalogo.Contains(d))
            throw new clsValidationFailedException("MUNICIPIO_NO_ENCONTRADO", "El municipio de destino no está en el catálogo.");
    }

    public static async Task<IReadOnlySet<int>> CargarAsync(Solicitudes.Interfaces.IMunicipiosRepository municipios, CancellationToken ct) =>
        (await municipios.ListarAsync(ct)).Select(m => m.Id).ToHashSet();
}
