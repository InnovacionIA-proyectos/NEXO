using Nexo.Application.CasosDeUso.ServiciosConexos.DTOs;
using Nexo.Application.CasosDeUso.ServiciosConexos.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.ServiciosConexos;

/// <summary>
/// Crea los servicios que el front ya verificó, cada uno con los ids de municipio que escogió la persona. Es parcial: crea los válidos y reporta los omitidos con su fila y su motivo
/// (municipio que falta o que no está en el catálogo, ya existe, dato inválido). Nunca adivina el municipio por el nombre.
/// </summary>
public sealed record clsCrearServiciosConexosEnLoteCommand(IReadOnlyList<clsServicioEnLoteDto> Servicios) : ICommand<clsLoteServiciosResultDto>;

public sealed class clsCrearServiciosConexosEnLoteCommandHandler(
    IServiciosConexosRepository repo, IMunicipiosRepository municipios, ICurrentUserPort usuarioActual, IUnitOfWork uow)
    : ICommandHandler<clsCrearServiciosConexosEnLoteCommand, clsLoteServiciosResultDto>
{
    public const int MaxServiciosPorLote = 1000;

    public async Task<clsLoteServiciosResultDto> Handle(clsCrearServiciosConexosEnLoteCommand command, CancellationToken ct = default)
    {
        if (command.Servicios is null || command.Servicios.Count == 0)
            throw new clsValidationFailedException("SERVICIOS_REQUERIDOS", "Envía al menos un servicio.");
        if (command.Servicios.Count > MaxServiciosPorLote)
            throw new clsValidationFailedException("DEMASIADOS_SERVICIOS", $"Un lote admite hasta {MaxServiciosPorLote:N0} servicios.");

        var catalogo = await clsMunicipiosDelServicio.CargarAsync(municipios, ct);
        var claves = new HashSet<string>(await repo.ClavesDimensionesAsync(ct), StringComparer.OrdinalIgnoreCase);

        var nuevos = new List<clsServicioConexo>();
        var omitidos = new List<clsServicioOmitidoDto>();
        for (var i = 0; i < command.Servicios.Count; i++)
        {
            var fila = i + 1;
            var s = command.Servicios[i];
            try
            {
                if (s is null) throw new clsValidationFailedException("SERVICIO_INVALIDO", "La fila viene vacía.");
                if (string.IsNullOrWhiteSpace(s.Unidad) || s.Vigencia is null)
                    throw new clsValidationFailedException("SERVICIO_INVALIDO", "La unidad y la vigencia son obligatorias.");
                if (s.CostoUnitario is null or < 0)
                    throw new clsValidationFailedException("SERVICIO_INVALIDO", "El costo unitario es obligatorio y no puede ser negativo.");

                var tipo = s.TipoServicio?.Trim() ?? string.Empty;
                var ubicacion = clsMunicipiosDelServicio.Validar(
                    tipo, s.OrigenMunicipioId, s.OrigenZonas, s.DestinoMunicipioId, s.DestinoZonas, catalogo, causa => $"Fila {fila}: {causa}");

                var servicio = clsCrearServicioConexoCommandHandler.Armar(new clsCrearServicioConexoCommand(
                    s.CodigoServicio ?? string.Empty, tipo, s.Origen, s.Destino, s.Puerto, s.Ruta, s.TipoMaquina, s.CostoUnitario.Value, s.Unidad!, s.Vigencia.Value,
                    s.Categoria, s.Activo ?? true, s.PrecioVenta, ubicacion.OrigenMunicipioId, ubicacion.DestinoMunicipioId,
                    ubicacion.OrigenZonas, ubicacion.DestinoZonas), usuarioActual.Id);

                var clave = ClaveDe(servicio);
                if (!claves.Add(clave))
                    throw new clsConflictException("SERVICIO_DUPLICADO", $"Ya existe un servicio '{servicio.CodigoServicio}' con esa misma combinación de origen/destino/puerto/ruta/tipo de máquina.");
                nuevos.Add(servicio);
            }
            catch (clsAppException ex)
            {
                omitidos.Add(new clsServicioOmitidoDto(fila, ex.Message.StartsWith("Fila ") ? ex.Message : $"Fila {fila}: {ex.Message}"));
            }
        }

        if (nuevos.Count > 0)
        {
            foreach (var n in nuevos) repo.Agregar(n);
            await uow.SaveChangesAsync(ct);
        }
        return new clsLoteServiciosResultDto(nuevos.Count, omitidos);
    }

    internal static string ClaveDe(clsServicioConexo s) => $"{s.CodigoServicio}|{s.Origen}|{s.Destino}|{s.Puerto}|{s.Ruta}|{s.TipoMaquina}";
}
