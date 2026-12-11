using System.Text.Json;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.MapeoExcel.Desglose;

// ---------------------------------------------------------------- leer

/// <summary>
/// Los desgloses que una persona confirmó para un cliente y un campo, con su explicación. El cliente por <paramref name="ClienteId"/> o <paramref name="ClienteNit"/> (manda el id); el campo se valida primero.
/// Un cliente que no existe, o un NIT sin cliente local, devuelve vacío (no da error ni crea nada).
/// </summary>
public sealed record clsObtenerDesglosesClienteQuery(Guid? ClienteId, string? ClienteNit, string? Campo) : IQuery<clsDesglosesClienteDto>;

public sealed class clsObtenerDesglosesClienteQueryHandler(IDesglosesClienteRepository repositorio, clsClienteDeImportacion clienteDeImportacion)
    : IQueryHandler<clsObtenerDesglosesClienteQuery, clsDesglosesClienteDto>
{
    public async Task<clsDesglosesClienteDto> Handle(clsObtenerDesglosesClienteQuery query, CancellationToken ct = default)
    {
        var campo = clsDesgloseCampos.Exigir(query.Campo);
        if (query.ClienteId is null && string.IsNullOrWhiteSpace(query.ClienteNit))
            throw new clsValidationFailedException("CLIENTE_REQUERIDO", "Indica el cliente (clienteId o clienteNit).");

        var clienteId = query.ClienteId ?? await clienteDeImportacion.BuscarLocalAsync(query.ClienteNit, ct);
        if (clienteId is not { } id) return new clsDesglosesClienteDto(null, []);

        var filas = await repositorio.ListarAsync(id, campo, ct);
        var instrucciones = (await repositorio.ObtenerInstruccionesAsync(id, campo, ct))?.Instrucciones;
        return new clsDesglosesClienteDto(
            instrucciones,
            filas.OrderBy(f => f.Texto, StringComparer.OrdinalIgnoreCase)
                .Select(f => new clsDesgloseGuardadoDto(f.Texto, clsValoresDeDesglose.Leer(f.Valores), f.UpdatedAt ?? f.CreatedAt))
                .ToList());
    }
}

// ---------------------------------------------------------------- guardar

/// <summary>Un texto con los valores que la persona confirmó. Los valores llegan como texto, número o true/false; sin valores el texto se borra.</summary>
public sealed record clsDesgloseInput(string? Texto, IReadOnlyDictionary<string, JsonElement>? Valores);

/// <summary>
/// Guarda lo que la persona confirmó al desglosar los textos de una columna de un cliente, y su explicación. Es un upsert por texto normalizado; los textos que no se envían quedan como estaban;
/// un texto sin valores se borra. O todo o nada: primero se valida todo el cuerpo y el cliente se valida (o se crea con los datos del DW) después, y se guarda en un solo <c>SaveChangesAsync</c>.
/// <paramref name="Instrucciones"/>: sin enviar o null deja la guardada; vacío la borra; con texto la reemplaza.
/// </summary>
public sealed record clsGuardarDesglosesClienteCommand(
    Guid? ClienteId, string? ClienteNit, string? Campo, string? Instrucciones, IReadOnlyList<clsDesgloseInput?>? Desgloses)
    : ICommand<clsGuardarDesglosesResultDto>;

public sealed class clsGuardarDesglosesClienteCommandHandler(
    IDesglosesClienteRepository repositorio, ICurrentUserPort usuarioActual, IUnitOfWork uow, clsClienteDeImportacion clienteDeImportacion, TimeProvider reloj)
    : ICommandHandler<clsGuardarDesglosesClienteCommand, clsGuardarDesglosesResultDto>
{
    public const int MaxInstrucciones = 4000;
    public const int MaxDesgloses = 300;
    public const int MaxTexto = 150;

    private sealed record Validado(string Texto, string Normalizado, SortedDictionary<string, string> Valores);

    public Task<clsGuardarDesglosesResultDto> Handle(clsGuardarDesglosesClienteCommand command, CancellationToken ct = default) =>
        Guardar(command, reintento: false, ct);

    private async Task<clsGuardarDesglosesResultDto> Guardar(clsGuardarDesglosesClienteCommand command, bool reintento, CancellationToken ct)
    {
        // 1) Todo el cuerpo se valida antes de tocar el cliente.
        var campo = clsDesgloseCampos.Exigir(command.Campo);

        var tocarInstrucciones = command.Instrucciones is not null;
        var nuevasInstrucciones = tocarInstrucciones ? clsTexto.Limpiar(command.Instrucciones) : null;
        if (nuevasInstrucciones is { Length: > MaxInstrucciones })
            throw new clsValidationFailedException("INSTRUCCIONES_DEMASIADO_LARGAS", $"Las instrucciones admiten máximo {MaxInstrucciones:N0} caracteres.");

        var desgloses = command.Desgloses ?? [];
        if (desgloses.Count > MaxDesgloses)
            throw new clsValidationFailedException("DEMASIADOS_DESGLOSES", $"Se pueden guardar hasta {MaxDesgloses} desgloses por llamada.");

        // Si un texto llega repetido (mismo normalizado) vale el último, pero todos se validan.
        var porTexto = new Dictionary<string, Validado>();
        foreach (var d in desgloses)
        {
            var texto = clsTexto.Limpiar(d?.Texto)
                ?? throw new clsValidationFailedException("TEXTO_REQUERIDO", "Indica el texto que se desglosó.");
            if (texto.Length > MaxTexto)
                throw new clsValidationFailedException("TEXTO_DEMASIADO_LARGO", $"El texto admite máximo {MaxTexto} caracteres.");
            var valores = clsValoresDeDesglose.Validar(texto, d!.Valores);
            var normalizado = clsResolucionDeCatalogos.Normalizar(texto);
            porTexto[normalizado] = new Validado(texto, normalizado, valores);
        }

        // 2) El cliente: con id debe existir; con NIT se usa el local o se crea con los datos del DW (sin guardar todavía).
        Guid clienteId;
        if (command.ClienteId is { } id)
        {
            if (!await repositorio.ClienteExisteAsync(id, ct)) throw new clsValidationFailedException("CLIENTE_NO_ENCONTRADO", "El cliente no existe.");
            clienteId = id;
        }
        else if (!string.IsNullOrWhiteSpace(command.ClienteNit))
            clienteId = await clienteDeImportacion.ObtenerOCrearAsync(command.ClienteNit, ct);
        else
            throw new clsValidationFailedException("CLIENTE_REQUERIDO", "Indica el cliente (clienteId o clienteNit).");

        // 3) Los textos.
        var ahora = reloj.GetUtcNow();
        var existentes = new Dictionary<string, clsDesgloseCliente>();
        foreach (var e in await repositorio.ListarParaEditarAsync(clienteId, campo, ct)) existentes.TryAdd(e.TextoNormalizado, e);

        int creados = 0, actualizados = 0, borrados = 0;
        foreach (var v in porTexto.Values)
        {
            existentes.TryGetValue(v.Normalizado, out var actual);
            if (v.Valores.Count == 0)
            {
                if (actual is null) continue;
                repositorio.Eliminar(actual);
                borrados++;
                continue;
            }

            var json = clsValoresDeDesglose.ASerializado(v.Valores);
            if (actual is null)
            {
                repositorio.Agregar(new clsDesgloseCliente
                {
                    ClienteId = clienteId, Campo = campo, Texto = v.Texto, TextoNormalizado = v.Normalizado, Valores = json,
                    CreadoPor = usuarioActual.Id, CreatedAt = ahora,
                });
                creados++;
            }
            else if (actual.Valores != json || actual.Texto != v.Texto)
            {
                // Se guarda con la escritura de esta vez: si solo cambia la escritura, cuenta como actualizado.
                actual.Texto = v.Texto;
                actual.Valores = json;
                actual.ActualizadoPor = usuarioActual.Id;
                actual.UpdatedAt = ahora;
                actualizados++;
            }
        }

        // 4) La explicación.
        var guardada = await repositorio.ObtenerInstruccionesParaEditarAsync(clienteId, campo, ct);
        var queda = guardada?.Instrucciones;
        if (tocarInstrucciones)
        {
            if (nuevasInstrucciones is null)
            {
                if (guardada is not null) repositorio.EliminarInstrucciones(guardada);
                queda = null;
            }
            else if (guardada is null)
            {
                repositorio.AgregarInstrucciones(new clsInstruccionesDesgloseCliente
                {
                    ClienteId = clienteId, Campo = campo, Instrucciones = nuevasInstrucciones, CreadoPor = usuarioActual.Id, CreatedAt = ahora,
                });
                queda = nuevasInstrucciones;
            }
            else
            {
                if (guardada.Instrucciones != nuevasInstrucciones)
                {
                    guardada.Instrucciones = nuevasInstrucciones;
                    guardada.ActualizadoPor = usuarioActual.Id;
                    guardada.UpdatedAt = ahora;
                }
                queda = nuevasInstrucciones;
            }
        }

        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (repositorio.EsChoqueUnico(ex))
        {
            // Otra petición guardó primero lo mismo: se repite todo una sola vez con lo que ya quedó guardado.
            repositorio.DescartarCambiosPendientes();
            if (reintento) throw;
            return await Guardar(command, reintento: true, ct);
        }
        return new clsGuardarDesglosesResultDto(creados, actualizados, borrados, queda);
    }
}
