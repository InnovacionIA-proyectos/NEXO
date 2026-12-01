using Nexo.Application.CasosDeUso.Cotizaciones.DTOs;
using Nexo.Application.CasosDeUso.Cotizaciones.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.CasosDeUso.Cotizaciones.Mappers;
using Nexo.Application.CasosDeUso.Cotizaciones.Validadores;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Cotizaciones.Entidades;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.Cotizaciones;

/// <summary>Agregar el flete costeado de una línea a la cotización (Administrador de Fletes).</summary>
public sealed record clsAgregarLineaCotizacionCommand(
    Guid CotizacionId,
    Guid? LineaSolicitudId,
    decimal ValorFlete,
    decimal? ValorRetornoContenedor,
    string Fuente) : ICommand<clsCotizacionDto>;

public sealed class clsAgregarLineaCotizacionCommandHandler(
    ICotizacionRepository cotizaciones,
    ILineasSolicitudPort lineasSolicitud,
    ITarifasHistoricasPort tarifasHistoricas,
    IPropuestaTarifaPort propuestas,
    IAuditoriaPort auditoria,
    Common.ICurrentUserPort usuarioActual,
    TimeProvider clock,
    IEstadoDeSolicitudPort estadoDeSolicitud,
    IUnitOfWork uow)
    : ICommandHandler<clsAgregarLineaCotizacionCommand, clsCotizacionDto>
{
    public async Task<clsCotizacionDto> Handle(clsAgregarLineaCotizacionCommand command, CancellationToken ct = default)
    {
        clsAgregarLineaCotizacionValidador.Validar(command);

        var c = await CargarEditableAsync(command.CotizacionId, ct);

        clsLineaSolicitud? lineaSol = null;
        clsPropuestaLineaDto? propuestaLinea = null;
        if (command.LineaSolicitudId is Guid lid)
        {
            lineaSol = await lineasSolicitud.ObtenerDeSolicitudAsync(lid, c.SolicitudId, ct)
                ?? throw new clsValidationFailedException("LINEA_INVALIDA", "La línea de solicitud no pertenece a esta cotización.");
            // Un flete por línea y cotización; para cambiarlo se edita.
            if (c.Lineas.Any(l => l.LineaSolicitudId == lid))
                throw LineaYaCosteada();
            // A una línea rechazada no se le agrega flete; si hay que costearla, primero se deshace el rechazo.
            if (lineaSol.EstadoLinea == EstadoLinea.Rechazada)
                throw new clsConflictException("LINEA_RECHAZADA",
                    "La línea está rechazada: deshaga el rechazo antes de agregarle un flete.");

            // Además de validar, se marca la línea como Revisada (gestión del Administrador de
            // Fletes) para distinguirla del auto-costeo en la bandeja.
            lineaSol.EstadoLinea = EstadoLinea.Revisada;

            // Mismo cálculo que la propuesta: nunca se guarda un flete bajo el piso SICE-TAC (tarifario, histórico o manual); el servidor no
            // confía en el bloqueo de pantalla.
            propuestaLinea = (await propuestas.ProponerAsync(c.SolicitudId, ct)).Lineas.FirstOrDefault(x => x.LineaId == lid);
            if (propuestaLinea?.Sicetac?.Valor is { } piso && command.ValorFlete < piso)
                throw new clsValidationFailedException("FLETE_BAJO_PISO_SICETAC",
                    $"El flete ({clsMoneda.Pesos(command.ValorFlete)}) está por debajo del piso SICE-TAC ({clsMoneda.Pesos(piso)}). No se puede guardar un valor por debajo del piso.");

            // El retorno del contenedor tiene su propio piso, aparte del del flete.
            clsPisoDeRetorno.Validar(lineaSol.RetornaContenedor, propuestaLinea?.RetornoContenedor?.Valor, command.ValorRetornoContenedor, esEdicion: false, confirmarSinPiso: false);
        }

        var fuente = Enum.Parse<FuenteFlete>(command.Fuente, ignoreCase: true);

        // Una tarifa histórica solo se reutiliza si (1) hay una "histórica sugerida" VIGENTE (≤ 1 semana) para la ruta/tipología, o (2) el valor
        // coincide con el candidato Histórico de ESTA propuesta (ventana de 3 meses, igual que "Aplicar propuestas").
        if (fuente == FuenteFlete.Historica && lineaSol is not null)
        {
            var hoy = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var hayHistoricaSugeridaVigente = await tarifasHistoricas.HayVigenteAsync(lineaSol.RutaId ?? Guid.Empty, lineaSol.Tipologia, hoy.AddDays(-7), hoy, ct);
            var coincideConLaPropuesta = propuestaLinea?.HistoricoSap?.Valor == command.ValorFlete;
            if (!hayHistoricaSugeridaVigente && !coincideConLaPropuesta)
                throw new clsConflictException("HISTORICA_VENCIDA",
                    "No se puede reutilizar una tarifa histórica vencida (más de 1 semana). Genere una nueva solicitud.");
        }

        var linea = new clsCotizacionLinea
        {
            CotizacionId = c.Id,
            LineaSolicitudId = command.LineaSolicitudId,
            ValorFlete = command.ValorFlete,
            ValorAprovisionamiento = lineaSol?.ValorAprovisionamiento,
            ValorRetornoContenedor = command.ValorRetornoContenedor,
            Fuente = fuente
        };
        c.Lineas.Add(linea);
        clsCotizacionCalculos.Recalcular(c);
        auditoria.Registrar(usuarioActual.Id, "cotizaciones", c.Id, "agregar_flete", $"{{\"valor\":{command.ValorFlete}}}");
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (command.LineaSolicitudId is not null && cotizaciones.EsChoqueDeLineaDuplicada(ex))
        {
            // Otro pedido guardó primero el flete de esta línea.
            cotizaciones.DescartarCambiosPendientes();
            throw LineaYaCosteada();
        }
        // Una línea con flete puesto por el administrador deja de ser automática: una Autocosteada pasa a En Costeo.
        await estadoDeSolicitud.RecalcularAsync(c.SolicitudId, ct);
        return c.ToDto();
    }

    private static clsConflictException LineaYaCosteada() => new("LINEA_YA_COSTEADA",
        "La línea ya tiene un flete en esta cotización: edítelo en lugar de agregar otro.");

    private async Task<clsCotizacion> CargarEditableAsync(Guid id, CancellationToken ct)
    {
        var c = await cotizaciones.ObtenerConLineasYConexosAsync(id, ct)
            ?? throw new clsNotFoundException("COTIZACION_NO_ENCONTRADA", "Cotización no encontrada.");
        if (c.Estado != EstadoCotizacion.Borrador)
            throw new clsConflictException("COTIZACION_NO_EDITABLE", "La cotización ya fue entregada y no admite cambios.");
        return c;
    }
}
