using System.Text.Json;
using Nexo.Application.CasosDeUso.DiccionarioCliente.DTOs;
using Nexo.Application.CasosDeUso.DiccionarioCliente.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.DiccionarioCliente;

/// <summary>Un valor por guardar: lo mismo que un término de tipo valor (término, contexto y concepto). Cualquiera puede venir vacío: se rechaza ese valor, no la llamada.</summary>
public sealed record clsValorClienteInput(string? Termino, string? Contexto, string? Concepto);

/// <summary>
/// Guarda de una vez los valores que una persona confirmó para un cliente (vehículos, carrocerías, ciudades…): un upsert por término normalizado y contexto. No es todo o
/// nada: cada valor se valida por separado, los que no pasan vuelven en <c>Errores</c> con su posición y los demás se guardan juntos en una sola transacción.
/// El cliente se indica con <paramref name="ClienteId"/> o con <paramref name="ClienteNit"/> (con NIT se usa el cliente local o se crea con los datos del DW).
/// Solo guarda términos de tipo valor y solo del cliente: nunca términos generales.
/// </summary>
public sealed record clsGuardarValoresClienteCommand(Guid? ClienteId, string? ClienteNit, IReadOnlyList<clsValorClienteInput?>? Valores)
    : ICommand<clsGuardarValoresClienteResultDto>;

public sealed class clsGuardarValoresClienteCommandHandler(
    IDiccionarioClienteRepository repositorio, IMunicipiosRepository municipios, IAuditoriaPort auditoria, ICurrentUserPort usuarioActual,
    IUnitOfWork uow, clsClienteDeImportacion clienteDeImportacion, TimeProvider reloj)
    : ICommandHandler<clsGuardarValoresClienteCommand, clsGuardarValoresClienteResultDto>
{
    public const int MaxValores = 500;

    public Task<clsGuardarValoresClienteResultDto> Handle(clsGuardarValoresClienteCommand command, CancellationToken ct = default) =>
        Guardar(command, reintento: false, ct);

    private sealed record Valido(string Termino, string Normalizado, string Concepto, string Contexto);

    private async Task<clsGuardarValoresClienteResultDto> Guardar(clsGuardarValoresClienteCommand command, bool reintento, CancellationToken ct)
    {
        if (command.Valores is null) throw new clsValidationFailedException("VALORES_REQUERIDOS", "Envía los valores a guardar (la lista puede ir vacía).");
        if (command.Valores.Count > MaxValores)
            throw new clsValidationFailedException("DEMASIADOS_VALORES", $"Se pueden guardar hasta {MaxValores} valores por llamada.");

        var conNit = !string.IsNullOrWhiteSpace(command.ClienteNit);
        if (command.ClienteId is not null && conNit)
            throw new clsValidationFailedException("CLIENTE_AMBIGUO", "Indica el cliente con clienteId o con clienteNit, no con los dos.");
        if (command.ClienteId is null && !conNit)
            throw new clsValidationFailedException("CLIENTE_REQUERIDO", "Indica el cliente: clienteId o clienteNit.");

        Guid clienteId;
        if (command.ClienteId is { } id)
        {
            if (!await repositorio.ClienteExisteAsync(id, ct)) throw new clsValidationFailedException("CLIENTE_NO_ENCONTRADO", "El cliente no existe.");
            clienteId = id;
        }
        else
            clienteId = await clienteDeImportacion.ObtenerOCrearAsync(command.ClienteNit!, ct);

        // Cada valor se valida por separado; de los repetidos (mismo término normalizado y contexto) vale el último válido.
        var errores = new List<clsErrorValorClienteDto>();
        var validos = new Dictionary<(string Normalizado, string Contexto), Valido>();
        HashSet<string>? codigosDane = null;
        for (var i = 0; i < command.Valores.Count; i++)
        {
            var v = command.Valores[i];
            try
            {
                if (v is null) throw new clsValidationFailedException("TERMINO_REQUERIDO", "Indica el término tal como lo escribe el cliente.");
                var (termino, normalizado, _, concepto, contexto, _) =
                    clsDiccionarioClienteReglas.Validar(v.Termino, clsTerminoCliente.TipoValor, v.Concepto, v.Contexto, null);
                if (contexto == clsTerminoCliente.ContextoCiudad)
                {
                    // El catálogo de municipios se carga una sola vez y solo si hay alguna ciudad.
                    codigosDane ??= await clsDiccionarioClienteReglas.CodigosDaneDeColombiaAsync(municipios, ct);
                    if (!codigosDane.Contains(concepto)) throw clsDiccionarioClienteReglas.MunicipioNoEncontrado(concepto);
                }
                validos[(normalizado, contexto!)] = new Valido(termino, normalizado, concepto, contexto!);
            }
            catch (clsValidationFailedException ex)
            {
                errores.Add(new clsErrorValorClienteDto(i, v?.Termino, v?.Contexto, ex.Code, ex.Message));
            }
        }

        // Si ninguno pasa no se toca la base (y el cliente que se habría creado por NIT tampoco se guarda).
        if (validos.Count == 0) return new clsGuardarValoresClienteResultDto(0, 0, 0, errores);

        var existentes = (await repositorio.ValoresParaEditarAsync(clienteId, ct))
            .Where(t => t.Contexto is not null)
            .GroupBy(t => (t.TerminoNormalizado, t.Contexto!))
            .ToDictionary(g => g.Key, g => g.First());

        int creados = 0, actualizados = 0, sinCambios = 0;
        foreach (var v in validos.Values)
        {
            if (!existentes.TryGetValue((v.Normalizado, v.Contexto), out var actual))
            {
                var nuevo = new clsTerminoCliente
                {
                    ClienteId = clienteId, Termino = v.Termino, TerminoNormalizado = v.Normalizado, Tipo = clsTerminoCliente.TipoValor,
                    Concepto = v.Concepto, Contexto = v.Contexto, Activo = true,
                };
                repositorio.Agregar(nuevo);
                auditoria.Registrar(usuarioActual.Id, "diccionario_cliente", nuevo.Id, "crear_termino", clsDiccionarioClienteReglas.DiffJson(nuevo));
                creados++;
                continue;
            }

            // El concepto se compara exacto: «2l2» contra «2L2» cuenta como actualizado.
            if (actual.Activo && string.Equals(actual.Concepto, v.Concepto, StringComparison.Ordinal))
            {
                sinCambios++;
                continue;
            }

            var antes = clsDiccionarioClienteReglas.DiffJson(actual);
            actual.Concepto = v.Concepto;
            actual.Activo = true;
            actual.UpdatedAt = reloj.GetUtcNow();
            auditoria.Registrar(usuarioActual.Id, "diccionario_cliente", actual.Id, "editar_termino",
                JsonSerializer.Serialize(new { antes = JsonSerializer.Deserialize<JsonElement>(antes), despues = JsonSerializer.Deserialize<JsonElement>(clsDiccionarioClienteReglas.DiffJson(actual)) }));
            actualizados++;
        }

        if (creados + actualizados > 0)
        {
            try
            {
                await uow.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (repositorio.EsChoqueUnico(ex))
            {
                // Otra petición guardó primero el mismo término: se repite todo una sola vez con lo que ya quedó guardado (nunca 409).
                repositorio.DescartarCambiosPendientes();
                if (reintento) throw;
                return await Guardar(command, reintento: true, ct);
            }
        }
        return new clsGuardarValoresClienteResultDto(creados, actualizados, sinCambios, errores);
    }
}
