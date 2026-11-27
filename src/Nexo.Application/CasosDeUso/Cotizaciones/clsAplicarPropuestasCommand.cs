using Nexo.Application.CasosDeUso.Cotizaciones.DTOs;
using Nexo.Application.CasosDeUso.Cotizaciones.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.CasosDeUso.Cotizaciones.Mappers;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Cotizaciones.Entidades;
using Nexo.Domain.Enums;

namespace Nexo.Application.CasosDeUso.Cotizaciones;

/// <summary>
/// Precarga como flete el valor propuesto por la Biblioteca en cada línea sin flete, con su aprovisionamiento y retorno del contenedor si la
/// propuesta los trae. Se saltan las líneas sin valor, con motivo de pendiente y las rechazadas.
/// <paramref name="SoloAutomaticas"/> se conserva por compatibilidad y no cambia el resultado.
/// </summary>
public sealed record clsAplicarPropuestasCommand(Guid CotizacionId, bool SoloAutomaticas = false) : ICommand<clsAplicarPropuestasResultDto>;

public sealed class clsAplicarPropuestasCommandHandler(
    ICotizacionRepository cotizaciones,
    ILineasSolicitudPort lineasSolicitud,
    IPropuestaTarifaPort propuestas,
    ISolicitudesPort solicitudes,
    IAuditoriaPort auditoria,
    Common.ICurrentUserPort usuarioActual,
    IEstadoDeSolicitudPort estadoDeSolicitud,
    IUnitOfWork uow)
    : ICommandHandler<clsAplicarPropuestasCommand, clsAplicarPropuestasResultDto>
{
    public Task<clsAplicarPropuestasResultDto> Handle(clsAplicarPropuestasCommand command, CancellationToken ct = default) =>
        Aplicar(command, reintento: false, ct);

    private async Task<clsAplicarPropuestasResultDto> Aplicar(clsAplicarPropuestasCommand command, bool reintento, CancellationToken ct)
    {
        var c = await cotizaciones.ObtenerConLineasYConexosAsync(command.CotizacionId, ct)
            ?? throw new clsNotFoundException("COTIZACION_NO_ENCONTRADA", "Cotización no encontrada.");
        if (c.Estado != EstadoCotizacion.Borrador)
            throw new clsConflictException("COTIZACION_NO_EDITABLE", "La cotización ya fue entregada y no admite cambios.");

        var conFlete = c.Lineas.Where(l => l.LineaSolicitudId != null).Select(l => l.LineaSolicitudId!.Value).ToHashSet();

        // Idempotencia: si TODAS las líneas ya tienen flete no hay nada que aplicar (evita reejecutar la propuesta, consulta pesada a los DW,
        // ante doble clic o reintento).
        var totalLineas = await solicitudes.ContarLineasAsync(c.SolicitudId, ct);
        if (conFlete.Count >= totalLineas)
            return new clsAplicarPropuestasResultDto(c.ToDto(), 0);

        var propuesta = await propuestas.ProponerAsync(c.SolicitudId, ct);
        var lineasSol = await lineasSolicitud.ObtenerPorSolicitudAsync(c.SolicitudId, ct);

        var agregadas = 0;
        var lineasCosteadas = new List<Guid>();
        foreach (var p in propuesta.Lineas)
        {
            if (p.ValorPropuesto is not { } valor || conFlete.Contains(p.LineaId)) continue;
            // Una línea con motivo de pendiente nunca se aplica en bloque: sin piso contra el cual comparar sería guardar un flete sin validar.
            if (!p.Autocosteable) continue;
            // Una línea rechazada no se costea (ni en bloque): se rechazó a propósito, sin flete.
            if (lineasSol.GetValueOrDefault(p.LineaId)?.EstadoLinea == Nexo.Domain.Enums.EstadoLinea.Rechazada) continue;
            var linea = new clsCotizacionLinea
            {
                CotizacionId = c.Id,
                LineaSolicitudId = p.LineaId,
                ValorFlete = valor,
                ValorAprovisionamiento = p.AprovisionamientoContenedor?.Valor,
                ValorRetornoContenedor = p.RetornoContenedor?.Valor,
                // ORIGENTARIFA: SICETAC o TARIFARIO según la fuente ganadora.
                Fuente = p.FuentePropuesta switch
                {
                    "sicetac" => FuenteFlete.Sicetac,
                    "plaza" => FuenteFlete.Tarifario,
                    "historico_sap" => FuenteFlete.Historica,
                    _ => FuenteFlete.Manual,
                },
            };
            c.Lineas.Add(linea);
            lineasCosteadas.Add(p.LineaId);
            agregadas++;
        }

        if (agregadas > 0)
        {
            clsCotizacionCalculos.Recalcular(c);
            auditoria.Registrar(usuarioActual.Id, "cotizaciones", c.Id, "aplicar_propuestas", $"{{\"agregadas\":{agregadas}}}");
            try
            {
                await uow.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (cotizaciones.EsChoqueDeLineaDuplicada(ex))
            {
                // Otro pedido ya guardó esos fletes: se relee la cotización y no se agrega nada.
                cotizaciones.DescartarCambiosPendientes();
                if (reintento) throw new clsConflictException("LINEA_YA_COSTEADA", "Alguna línea ya tiene un flete en esta cotización. Vuelva a cargarla.");
                return await Aplicar(command, reintento: true, ct);
            }
            // Marca esas líneas como Revisada (gestión en la Mesa) para la bandeja.
            await lineasSolicitud.MarcarRevisadasAsync(lineasCosteadas, ct);
            // Esas líneas ya no son automáticas: una Autocosteada pasa a En Costeo.
            await estadoDeSolicitud.RecalcularAsync(c.SolicitudId, ct);
        }
        return new clsAplicarPropuestasResultDto(c.ToDto(), agregadas);
    }
}
