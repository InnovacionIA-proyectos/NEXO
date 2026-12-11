using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Mensajes.Bandeja;
using Nexo.Domain.Costeo.Reglas;
using Nexo.Domain.Enums;
using Nexo.Domain.Priorizacion.Reglas;
using Nexo.Domain.Solicitudes.Entidades;

namespace Nexo.Application.CasosDeUso.Solicitudes;

/// <summary>Alta de una solicitud spot (o cabecera de licitación; las líneas se cargan luego en bulk).</summary>
public sealed record clsCrearSolicitudCommand(
    Guid? ClienteId, string? ClienteBp, string Tipo, string? Modalidad, DateTimeOffset? Deadline,
    decimal? ValorEstimado, decimal? ProbabilidadCierre, clsCrearLineaInput? Linea) : ICommand<Guid>;

public sealed record clsCrearLineaInput(
    Guid? RutaId, Guid? ConfigVehiculoId, string? Tipologia, decimal? Peso, decimal? ValorMercancia,
    /// <summary>Horas de ESTA línea; null usa el default de la solicitud.</summary>
    decimal? HorasCargue = null, decimal? HorasDescargue = null,
    /// <summary>Id de ruta con que Cotifly agrupa las líneas de una misma carga heterogénea; lo pone SIEMPRE Cotifly, nunca NEXO.</summary>
    Guid? GrupoRutaId = null,
    /// <summary>Carrocería de la línea (código o nombre del catálogo); se guarda aunque la línea no tenga vehículo.</summary>
    string? Carroceria = null,
    /// <summary>Id de tbl_municipios de la ciudad de levante y de la de devolución del contenedor; opcionales.</summary>
    int? CiudadLevanteMunicipioId = null, int? CiudadDevolucionMunicipioId = null);

public sealed class clsCrearSolicitudCommandHandler(
    ISolicitudesRepository solicitudes, IClientesPort clientes, IClientesDwPort clientesDw, IAuditoriaPort auditoria,
    ICurrentUserPort usuarioActual, TimeProvider clock, IPublicadorDeMensajes publicador, IUnitOfWork uow,
    IMunicipiosRepository municipiosCatalogo, IRutasCatalogoPort rutasCatalogo)
    : ICommandHandler<clsCrearSolicitudCommand, Guid>
{
    public async Task<Guid> Handle(clsCrearSolicitudCommand command, CancellationToken ct = default)
    {
        // clienteBp resuelve o crea el espejo local por NIT: el buscador no trae un clienteId para clientes reales del DW.
        var clienteId = await clsResolucionDeCliente.ResolverAsync(command.ClienteId, command.ClienteBp, clientes, clientesDw, ct);

        var solicitud = new clsSolicitud
        {
            ClienteId = clienteId,
            Tipo = ParseEnum<TipoSolicitud>(command.Tipo, "tipo"),
            Modalidad = command.Modalidad is null ? null : ParseEnum<ModalidadSolicitud>(command.Modalidad, "modalidad"),
            Deadline = command.Deadline,
            ValorEstimado = command.ValorEstimado,
            ProbabilidadCierre = command.ProbabilidadCierre,
            Estado = EstadoSolicitud.Pendiente,
            CreadoPor = usuarioActual.Id,
            NombreComercial = clsNombreComercial.Resolver(null, usuarioActual.Nombre),
        };

        if (command.Linea is { } lr)
        {
            // Esta solicitud no serializa CondicionesServicio, así que el default de horas es siempre 4h+4h.
            var tiempos = clsCondicionesServicioDto.Desde(null).TiemposLogisticos!;
            var (horasCargue, horasDescargue) = clsResolucionHorasLinea.Resolver(
                lr.HorasCargue, lr.HorasDescargue, esDevolucionContenedor: false, tiempos.HorasCargue, tiempos.HorasDescargue);

            var ciudades = (await clsCiudadesDeContenedor.ResolverLineasAsync([lr], municipiosCatalogo, rutasCatalogo, ct))[0];

            solicitud.Lineas.Add(new clsLineaSolicitud
            {
                SolicitudId = solicitud.Id,
                RutaId = lr.RutaId,
                ConfigVehiculoId = lr.ConfigVehiculoId,
                Carroceria = clsCarroceriaDeLinea.Resolver(lr.Carroceria, null),
                Tipologia = lr.Tipologia is null ? null : ParseEnum<TipologiaCarga>(lr.Tipologia, "tipologia"),
                Peso = lr.Peso,
                ValorMercancia = lr.ValorMercancia,
                HorasCargue = horasCargue,
                HorasDescargue = horasDescargue,
                GrupoRutaId = lr.GrupoRutaId,
                RetornaContenedor = ciudades.RetornaContenedor,
                CiudadDevolucionContenedor = ciudades.CiudadDevolucion,
                CiudadDevolucionMunicipioId = ciudades.CiudadDevolucionMunicipioId,
                LevanteContenedorDiferente = ciudades.LevanteDiferente,
                CiudadLevanteContenedor = ciudades.CiudadLevante,
                CiudadLevanteMunicipioId = ciudades.CiudadLevanteMunicipioId,
                NumeroLinea = 1,
            });
        }

        var parametros = await solicitudes.ParametrosScoreAsync(ct);
        solicitud.ScorePrioridad = (decimal)clsScorePrioridadCalculator.Calcular(solicitud, parametros, clock.GetUtcNow()).Total;

        solicitudes.Agregar(solicitud);
        auditoria.Registrar(usuarioActual.Id, "solicitudes", solicitud.Id, "crear", $"{{\"tipo\":\"{solicitud.Tipo}\"}}");
        // La bandeja tiene una fila más. El aviso sale por el Outbox, o sea en la MISMA
        // transacción: no puede quedar la solicitud guardada sin avisar, ni avisado un alta
        // que se acabó revirtiendo.
        await publicador.PublicarAsync(
            new clsBandejaCambio(clsMotivoDeCambio.SolicitudNueva, clock.GetUtcNow()), ct);

        await uow.SaveChangesAsync(ct);
        return solicitud.Id;
    }

    private static T ParseEnum<T>(string value, string campo) where T : struct, Enum =>
        Enum.TryParse<T>(value, ignoreCase: true, out var v)
            ? v
            : throw new clsValidationFailedException("ENUM_INVALIDO", $"Valor inválido para '{campo}': '{value}'.");
}
