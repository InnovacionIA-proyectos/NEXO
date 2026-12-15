using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Mappers;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Common;
using Nexo.Domain.Costeo.Reglas;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;

namespace Nexo.Application.CasosDeUso.Solicitudes;

/// <summary>Abrir solicitud: devuelve el costo base pre-armado (SICE-TAC + históricos) por línea.</summary>
public sealed record clsObtenerCosteoQuery(Guid SolicitudId) : IQuery<clsSolicitudCosteoDto>;

public sealed class clsObtenerCosteoQueryHandler(
    ISolicitudesRepository solicitudes, ITarifasCosteoPort tarifas, TimeProvider clock, IUnitOfWork uow,
    ICurrentUserPort usuarioActual, IClavesSoloSicetacPort reglasSoloSicetac)
    : IQueryHandler<clsObtenerCosteoQuery, clsSolicitudCosteoDto>
{
    public async Task<clsSolicitudCosteoDto> Handle(clsObtenerCosteoQuery query, CancellationToken ct = default)
    {
        var s = await solicitudes.ObtenerParaCosteoAsync(query.SolicitudId, ct)
            ?? throw new clsNotFoundException("SOLICITUD_NO_ENCONTRADA", "clsSolicitud no encontrada.");

        // Aislamiento por comercial: un Comercial no puede abrir la solicitud de otro, aunque tenga el Id.
        if (usuarioActual.Rol == RolUsuario.Comercial && s.CreadoPor != usuarioActual.Id)
            throw new clsForbiddenException("SOLICITUD_AJENA", "No tiene acceso a esta solicitud.");

        if (s.Estado == EstadoSolicitud.Descartada)
            throw new clsConflictException("SOLICITUD_DESCARTADA", "La solicitud está descartada y no puede costearse.");

        var ahora = clock.GetUtcNow();

        var claves = await reglasSoloSicetac.ClavesRutaVehiculoAsync(ct);
        var lineas = new List<clsLineaCosteoDto>();
        // Orden ESTABLE: NumeroLinea ascendente (las líneas sin número al final), luego fecha de creación y Id. NEXO numera por el orden del
        // arreglo de la captura.
        var ordenadas = s.Lineas
            .OrderBy(l => l.NumeroLinea is null).ThenBy(l => l.NumeroLinea)
            .ThenBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .ToList();

        // Una licitación trae miles de líneas y muchas repiten ruta, vehículo y tipología: cada consulta se hace una sola vez por combinación.
        var pisos = await PisosVigentesAsync(ordenadas, ct);
        var clavesHistoricas = ordenadas.Where(l => l.RutaId is not null).Select(l => (l.RutaId!.Value, l.Tipologia)).Distinct().ToList();
        var historicasPorClave = clavesHistoricas.Count == 0
            ? new Dictionary<(Guid, TipologiaCarga?), IReadOnlyList<clsHistoricaSugeridaDto>>()
            : await tarifas.HistoricasSugeridasAsync(clavesHistoricas, ahora, 5, ct);

        foreach (var l in ordenadas)
        {
            var piso = l.clsRuta is not null ? pisos[ClavePiso(l)] : null;
            IReadOnlyList<clsHistoricaSugeridaDto> historicas = l.RutaId is { } rutaId2 ? historicasPorClave[(rutaId2, l.Tipologia)] : [];

            lineas.Add(new clsLineaCosteoDto(
                l.Id, l.RutaId, l.clsRuta == null ? null : $"{l.clsRuta.Origen} → {l.clsRuta.Destino}",
                l.Tipologia, l.Peso, l.clsConfiguracionVehiculo?.TipoVehiculo, clsCarroceriaDeLinea.Efectiva(l.Carroceria, l.clsConfiguracionVehiculo?.Carroceria),
                clsPosicionCargaDto.Desde(l.Dimensiones), piso, historicas, l.HorasCargue, l.HorasDescargue,
                l.GrupoRutaId, l.IdRecomendacionVehiculo, l.ValorMercancia, l.NumeroLinea,
                // Para que la Mesa sepa cuándo NO ofrecer "Editar flete" (con regla responde 409).
                clsReglaSoloSicetacDeLinea.Tiene(
                    claves, l.ClaseViaje, l.clsRuta?.OrigenMunicipio?.CodigoDane, l.clsRuta?.DestinoMunicipio?.CodigoDane,
                    l.clsConfiguracionVehiculo?.TipoVehiculo),
                clsTexto.MinusculaInicial((EstadoLinea?)l.EstadoLinea), l.MotivoPendiente,
                clsTexto.MinusculaInicial(l.LineaNegocio), clsTexto.MinusculaInicial(l.ClaseViaje),
                l.ClaseViaje == ClaseViaje.Contenedor ? l.ClaseContenedor : null,
                l.clsRuta?.OrigenMunicipioId, l.clsRuta?.DestinoMunicipioId, l.MotivoRechazo, l.RetornaContenedor,
                l.CiudadDevolucionContenedor, l.LevanteContenedorDiferente, l.CiudadLevanteContenedor,
                l.CiudadLevanteMunicipioId, l.CiudadDevolucionMunicipioId));
        }

        // Al abrir, marca la solicitud en costeo (si estaba pendiente).
        if (s.Estado == EstadoSolicitud.Pendiente)
        {
            s.Estado = EstadoSolicitud.EnCosteo;
            await uow.SaveChangesAsync(ct);
        }

        var tiempos = clsCondicionesServicioDto.Desde(s.CondicionesServicio).TiemposLogisticos
            ?? clsTiemposLogisticosDto.PorDefecto;
        // Si el piso de TODAS las líneas faltó porque DWSice no trae el período del mes actual, se dice (en vez de un "sin piso" mudo); solo se
        // consulta si alguna línea quedó sin piso.
        var avisoSicetac = lineas.Any(l => l.PisoSicetac is null) ? await tarifas.MotivoSicetacNoUsadoAsync(ct) : null;
        return new clsSolicitudCosteoDto(s.ToDto(), tiempos, lineas, avisoSicetac);
    }

    /// <summary>
    /// Consultas de piso a DWSice en paralelo acotado: cada una usa su propio alcance de BD, así que no comparten contexto. Con 8 DWSice se saturaba
    /// (medido en QA: de ~90 ms a ~410 ms por consulta) y la apertura tardaba más que en serie.
    /// </summary>
    private const int ConcurrenciaPisos = 4;

    private static (string Origen, string Destino, string? Vehiculo, TipologiaCarga? Tipologia, string? Carroceria, string? OrigenDane, string? DestinoDane) ClavePiso(clsLineaSolicitud l) =>
        (l.clsRuta!.Origen, l.clsRuta.Destino, l.clsConfiguracionVehiculo?.TipoVehiculo, l.Tipologia,
            clsCarroceriaDeLinea.Efectiva(l.Carroceria, l.clsConfiguracionVehiculo?.Carroceria),
            l.clsRuta.OrigenMunicipio?.CodigoDane, l.clsRuta.DestinoMunicipio?.CodigoDane);

    private async Task<Dictionary<(string Origen, string Destino, string? Vehiculo, TipologiaCarga? Tipologia, string? Carroceria, string? OrigenDane, string? DestinoDane), clsPisoSicetacDto?>> PisosVigentesAsync(
        IEnumerable<clsLineaSolicitud> lineas, CancellationToken ct)
    {
        using var turno = new SemaphoreSlim(ConcurrenciaPisos);
        // Un turno por ruta y no por combinación: el adaptador consulta DWSice una vez por ruta y las demás combinaciones de esa ruta esperan esa
        // consulta; repartidas en varios turnos, una ruta lenta los dejaba todos esperando (medido en QA: 8 s con una sola consulta en curso).
        var porRuta = lineas.Where(l => l.clsRuta is not null).Select(ClavePiso).Distinct()
            .GroupBy(c => (c.OrigenDane ?? c.Origen, c.DestinoDane ?? c.Destino));
        var resultados = await Task.WhenAll(porRuta.Select(ruta => ConsultarRutaAsync(ruta.ToList(), turno, ct)));
        return resultados.SelectMany(r => r).ToDictionary(r => r.Clave, r => r.Piso);
    }

    private async Task<List<((string Origen, string Destino, string? Vehiculo, TipologiaCarga? Tipologia, string? Carroceria, string? OrigenDane, string? DestinoDane) Clave, clsPisoSicetacDto? Piso)>> ConsultarRutaAsync(
        List<(string Origen, string Destino, string? Vehiculo, TipologiaCarga? Tipologia, string? Carroceria, string? OrigenDane, string? DestinoDane)> claves, SemaphoreSlim turno, CancellationToken ct)
    {
        await turno.WaitAsync(ct);
        try
        {
            var pisos = new List<((string, string, string?, TipologiaCarga?, string?, string?, string?), clsPisoSicetacDto?)>(claves.Count);
            foreach (var c in claves)
                pisos.Add((c, await tarifas.PisoVigenteAsync(c.Origen, c.Destino, c.Vehiculo, c.Tipologia, c.Carroceria, c.OrigenDane, c.DestinoDane, ct)));
            return pisos;
        }
        finally { turno.Release(); }
    }
}
