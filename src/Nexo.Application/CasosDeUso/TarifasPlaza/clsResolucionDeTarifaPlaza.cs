using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.TarifasPlaza.DTOs;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Common;
using Nexo.Domain.Costeo.Entidades;

namespace Nexo.Application.CasosDeUso.TarifasPlaza;

/// <summary>
/// Resolución compartida entre Crear/Editar y el importador Excel: valida línea de negocio y clase de viaje contra el catálogo real y
/// devuelve el texto CANÓNICO del catálogo, para que dos formas de escribir lo mismo no produzcan tarifas distintas.
/// </summary>
public static class clsResolucionDeTarifaPlaza
{
    public static async Task<(string LineaNegocio, string ClaseViaje)> ResolverCatalogosAsync(
        string lineaNegocio, string claseViaje,
        ILineasNegocioPort lineasNegocio, IClasesViajePort clasesViaje, CancellationToken ct)
    {
        var ln = (await lineasNegocio.ListarAsync(ct))
            .FirstOrDefault(l => clsTexto.Normalizar(l.Descripcion) == clsTexto.Normalizar(lineaNegocio))
            ?? throw new clsValidationFailedException("LINEA_NEGOCIO_INVALIDA", $"'{lineaNegocio}' no existe en el catálogo de línea de negocio.");

        var cv = (await clasesViaje.ListarAsync(ct))
            .FirstOrDefault(c => clsTexto.Normalizar(c.Descripcion) == clsTexto.Normalizar(claseViaje))
            ?? throw new clsValidationFailedException("CLASE_VIAJE_INVALIDA", $"'{claseViaje}' no existe en el catálogo de clase de viaje.");

        return (ln.Descripcion, cv.Descripcion);
    }

    /// <summary>
    /// La carrocería de una tarifa: opcional, del catálogo de carrocerías (la lista de Nueva solicitud) y guardada con su código en mayúsculas (FURGON, PORTACONTENEDORES); se compara sin tildes ni
    /// mayúsculas. En clase Contenedor solo se acepta Portacontenedores o vacío. Vacío = la tarifa aplica a cualquier carrocería.
    /// </summary>
    public static string? ResolverCarroceria(string? carroceria, string claseViaje, IReadOnlyList<Nexo.Application.CasosDeUso.Catalogos.Interfaces.clsCarroceriaDelCatalogo>? catalogo)
    {
        if (string.IsNullOrWhiteSpace(carroceria)) return null;
        var buscada = clsTexto.Normalizar(carroceria);
        var delCatalogo = catalogo?.FirstOrDefault(c => clsTexto.Normalizar(c.Codigo) == buscada || clsTexto.Normalizar(c.Nombre) == buscada)
            ?? throw new clsValidationFailedException("CARROCERIA_INVALIDA", $"'{carroceria.Trim()}' no es una carrocería del catálogo.");
        var codigo = delCatalogo.Codigo.Trim().ToUpperInvariant();
        if (clsTexto.Normalizar(claseViaje) == clsTexto.Normalizar("Contenedor") && codigo != Solicitudes.clsCarroceriaDeLinea.Portacontenedores)
            throw new clsValidationFailedException("CARROCERIA_INVALIDA", "En clase de viaje Contenedor la carrocería solo puede ser Portacontenedores o estar vacía.");
        return codigo;
    }
}

public static class clsTarifaPlazaMapper
{
    public static clsTarifaPlazaDto ToDto(this clsTarifaPlaza t) => new(
        t.Id, t.LineaNegocio, t.ClaseViaje,
        t.OrigenMunicipioId, t.Origen?.Municipio ?? "", t.Origen?.ZonaTarificacion,
        t.DestinoMunicipioId, t.Destino?.Municipio ?? "", t.Destino?.ZonaTarificacion,
        t.ClaseContenedor, t.PesoId, t.Peso is null ? null : FormatoRango(t.Peso), t.TipoVehiculo,
        t.Valor, t.Vigencia, t.DetallesTarifa, t.CreatedAt, t.Carroceria);

    /// <summary>"3-15000" para banda cerrada, "10500+" para banda abierta (sin PesoMaximo); mismo formato del importador/exportador Excel.</summary>
    public static string FormatoRango(clsRangoPeso p) => p.PesoMaximo is { } max ? $"{p.PesoMinimo}-{max}" : $"{p.PesoMinimo}+";
}
