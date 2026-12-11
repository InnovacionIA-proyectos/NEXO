using Nexo.Application.CasosDeUso.ServiciosConexos.DTOs;
using Nexo.Application.CasosDeUso.ServiciosConexos.Interfaces;
using Nexo.Application.CasosDeUso.ServiciosConexos.Mappers;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.ServiciosConexos;

/// <summary>Origen/Destino/Puerto/Ruta/TipoMaquina son opcionales: cada tipo de servicio usa solo su subconjunto y las que no vienen se normalizan a "NO APLICA".</summary>
public sealed record clsCrearServicioConexoCommand(
    string CodigoServicio, string TipoServicio, string? Origen, string? Destino, string? Puerto,
    string? Ruta, string? TipoMaquina, decimal CostoUnitario, string Unidad, DateOnly Vigencia,
    string? Categoria, bool Activo, decimal? PrecioVenta = null, int? OrigenMunicipioId = null, int? DestinoMunicipioId = null,
    IReadOnlyList<string>? OrigenZonas = null, IReadOnlyList<string>? DestinoZonas = null)
    : ICommand<clsServicioConexoDto>;

public sealed class clsCrearServicioConexoCommandHandler(
    IServiciosConexosRepository repo, IMunicipiosRepository municipios, ICurrentUserPort usuarioActual, IUnitOfWork uow)
    : ICommandHandler<clsCrearServicioConexoCommand, clsServicioConexoDto>
{
    public async Task<clsServicioConexoDto> Handle(clsCrearServicioConexoCommand command, CancellationToken ct = default)
    {
        var codigo = command.CodigoServicio.Trim();
        var tipo = command.TipoServicio.Trim();
        if (codigo.Length == 0 || tipo.Length == 0)
            throw new clsValidationFailedException("SERVICIO_INVALIDO", "Código y tipo de servicio son obligatorios.");

        // Almacenamiento, ITR y acompañamiento llevan el municipio (o las zonas SAP) que escogió la persona; el precinto no lleva ninguno.
        var ubicacion = clsMunicipiosDelServicio.Validar(
            tipo, command.OrigenMunicipioId, command.OrigenZonas, command.DestinoMunicipioId, command.DestinoZonas,
            await clsMunicipiosDelServicio.CargarAsync(municipios, ct), clsMunicipiosDelServicio.Oracion);

        var servicio = Armar(command with
        {
            OrigenMunicipioId = ubicacion.OrigenMunicipioId, DestinoMunicipioId = ubicacion.DestinoMunicipioId,
            OrigenZonas = ubicacion.OrigenZonas, DestinoZonas = ubicacion.DestinoZonas,
        }, usuarioActual.Id);

        if (await repo.ExisteDimensionesAsync(codigo, servicio.Origen, servicio.Destino, servicio.Puerto, servicio.Ruta, servicio.TipoMaquina, null, ct))
            throw new clsConflictException("SERVICIO_DUPLICADO",
                $"Ya existe un servicio '{codigo}' con esa misma combinación de origen/destino/puerto/ruta/tipo de máquina.");

        repo.Agregar(servicio);
        await uow.SaveChangesAsync(ct);
        return servicio.ToDto();
    }

    /// <summary>La entidad del comando (los municipios y las zonas ya validados por quien llama): el código y el tipo sin espacios, las dimensiones que no vienen en «NO APLICA» y la categoría validada.</summary>
    public static clsServicioConexo Armar(clsCrearServicioConexoCommand command, Guid usuarioId)
    {
        var codigo = command.CodigoServicio.Trim();
        var tipo = command.TipoServicio.Trim();
        if (codigo.Length == 0 || tipo.Length == 0)
            throw new clsValidationFailedException("SERVICIO_INVALIDO", "Código y tipo de servicio son obligatorios.");

        var servicio = new clsServicioConexo
        {
            CodigoServicio = codigo,
            TipoServicio = tipo,
            Origen = Normalizar(command.Origen),
            Destino = Normalizar(command.Destino),
            Puerto = Normalizar(command.Puerto),
            Ruta = Normalizar(command.Ruta),
            TipoMaquina = Normalizar(command.TipoMaquina),
            OrigenMunicipioId = command.OrigenMunicipioId,
            DestinoMunicipioId = command.DestinoMunicipioId,
            CostoUnitario = command.CostoUnitario,
            PrecioVenta = command.PrecioVenta is { } pv ? Math.Round(pv, 2, MidpointRounding.AwayFromZero) : null,
            Unidad = command.Unidad.Trim(),
            Vigencia = command.Vigencia,
            Categoria = clsServicioConexoCategoria.Validada(command.Categoria),
            Activo = command.Activo,
            ActualizadoPor = usuarioId,
        };
        foreach (var z in command.OrigenZonas ?? [])
            servicio.Zonas.Add(new clsServicioConexoZona { ServicioConexoId = servicio.Id, Extremo = clsServicioConexoZona.Origen, ZonaTarificacion = z });
        foreach (var z in command.DestinoZonas ?? [])
            servicio.Zonas.Add(new clsServicioConexoZona { ServicioConexoId = servicio.Id, Extremo = clsServicioConexoZona.Destino, ZonaTarificacion = z });
        return servicio;
    }

    private static string Normalizar(string? dimension) =>
        string.IsNullOrWhiteSpace(dimension) ? clsServicioConexo.NoAplica : dimension.Trim();
}
