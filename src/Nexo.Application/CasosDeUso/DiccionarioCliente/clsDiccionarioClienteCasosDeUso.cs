using System.Text.Json;
using Nexo.Application.CasosDeUso.DiccionarioCliente.DTOs;
using Nexo.Application.CasosDeUso.DiccionarioCliente.Interfaces;
using System.Text.RegularExpressions;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.DiccionarioCliente;

/// <summary>Reglas compartidas por crear y editar un término del diccionario de clientes.</summary>
internal static class clsDiccionarioClienteReglas
{
    public const int MaxTermino = 200;
    public const int MaxConcepto = 100;
    public const int MaxEjemplo = 500;

    private static readonly Regex CodigoDane = new(@"^\d{5}$|^\d{8}$", RegexOptions.Compiled);

    /// <summary>
    /// El código DANE de una ciudad guardado siempre con 8 dígitos: se aceptan 5 u 8, sin espacios ni puntos («05.361» vale) y el de 5 lleva «000» al final (05361 → 05361000).
    /// </summary>
    public static string NormalizarDane(string concepto)
    {
        var solo = concepto.Replace(" ", string.Empty).Replace(".", string.Empty);
        if (!CodigoDane.IsMatch(solo))
            throw new clsValidationFailedException("CODIGO_DANE_INVALIDO", $"'{concepto}' no es un código DANE: usa 5 u 8 dígitos (el nombre de la ciudad no se guarda).");
        return solo.Length == 5 ? solo + "000" : solo;
    }

    /// <summary>Los códigos DANE (sin espacios a los lados) de los municipios de Colombia: el único catálogo contra el que vale la ciudad de un diccionario.</summary>
    public static async Task<HashSet<string>> CodigosDaneDeColombiaAsync(IMunicipiosRepository municipios, CancellationToken ct) =>
        (await municipios.ListarAsync(ct)).Where(m => m.Pais == "CO").Select(m => m.CodigoDane.Trim()).ToHashSet();

    public static clsValidationFailedException MunicipioNoEncontrado(string codigoDane) => new("MUNICIPIO_NO_ENCONTRADO",
        $"El código DANE {codigoDane} no está en el catálogo de municipios de Colombia.");

    /// <summary>Una ciudad (término de tipo valor con contexto ciudad): el municipio tiene que existir en Colombia.</summary>
    public static async Task ExigirMunicipioSiEsCiudadAsync(IMunicipiosRepository municipios, string tipo, string? contexto, string concepto, CancellationToken ct)
    {
        if (tipo != clsTerminoCliente.TipoValor || contexto != clsTerminoCliente.ContextoCiudad) return;
        if (!(await CodigosDaneDeColombiaAsync(municipios, ct)).Contains(concepto)) throw MunicipioNoEncontrado(concepto);
    }

    public static clsTerminoClienteDto ADto(clsTerminoCliente t) => new(
        t.Id, t.ClienteId, t.Cliente?.Nombre, t.Termino, t.Tipo, t.Concepto, t.Contexto, t.Ejemplo, t.Activo, t.CreatedAt, t.UpdatedAt);

    public static string ParsearTipo(string? tipo) =>
        clsTerminoCliente.Canonico(clsTerminoCliente.Tipos, tipo)
        ?? throw new clsValidationFailedException("TIPO_TERMINO_INVALIDO",
            $"El tipo debe ser uno de: {string.Join(", ", clsTerminoCliente.Tipos)}.");

    /// <summary>Los campos de un término ya validados y con su forma canónica; lanza 400 con el código del primer problema.</summary>
    public static (string Termino, string Normalizado, string Tipo, string Concepto, string? Contexto, string? Ejemplo) Validar(
        string? termino, string? tipo, string? concepto, string? contexto, string? ejemplo)
    {
        var texto = clsTexto.Limpiar(termino);
        var normalizado = clsResolucionDeCatalogos.Normalizar(texto);
        if (texto is null || normalizado.Length == 0)
            throw new clsValidationFailedException("TERMINO_REQUERIDO", "Indica el término tal como lo escribe el cliente.");
        if (texto.Length > MaxTermino || normalizado.Length > MaxTermino)
            throw new clsValidationFailedException("TERMINO_REQUERIDO", $"El término admite máximo {MaxTermino} caracteres.");

        var tipoCanonico = ParsearTipo(tipo);
        var conceptoLimpio = clsTexto.Limpiar(concepto);
        if (conceptoLimpio is null)
            throw new clsValidationFailedException("CONCEPTO_REQUERIDO", "Indica a qué concepto de NEXO corresponde el término.");
        if (conceptoLimpio.Length > MaxConcepto)
            throw new clsValidationFailedException("CONCEPTO_REQUERIDO", $"El concepto admite máximo {MaxConcepto} caracteres.");

        string? contextoCanonico = null;
        switch (tipoCanonico)
        {
            case clsTerminoCliente.TipoColumna:
                conceptoLimpio = clsTerminoCliente.Canonico(clsTerminoCliente.CamposDestino, conceptoLimpio)
                    ?? throw new clsValidationFailedException("CAMPO_DESTINO_INVALIDO",
                        $"'{conceptoLimpio}' no es un campo de NEXO. Valores válidos: {string.Join(", ", clsTerminoCliente.CamposDestino)}.");
                break;
            case clsTerminoCliente.TipoUnidad:
                conceptoLimpio = clsTerminoCliente.Canonico(clsTerminoCliente.Unidades, conceptoLimpio)
                    ?? throw new clsValidationFailedException("UNIDAD_INVALIDA",
                        $"'{conceptoLimpio}' no es una unidad canónica. Valores válidos: {string.Join(", ", clsTerminoCliente.Unidades)}.");
                break;
            default:
                // El valor de un cliente puede no estar en el catálogo oficial (el Turbo de un cliente es 2_7): no se valida contra él.
                contextoCanonico = clsTerminoCliente.Canonico(clsTerminoCliente.Contextos, contexto)
                    ?? throw new clsValidationFailedException("CONTEXTO_INVALIDO",
                        $"Un término de tipo valor necesita el campo al que pertenece. Valores válidos: {string.Join(", ", clsTerminoCliente.Contextos)}.");
                // Una ciudad guarda el código DANE del municipio, nunca el nombre.
                if (contextoCanonico == clsTerminoCliente.ContextoCiudad) conceptoLimpio = NormalizarDane(conceptoLimpio);
                break;
        }
        if (tipoCanonico != clsTerminoCliente.TipoValor && !string.IsNullOrWhiteSpace(contexto))
            throw new clsValidationFailedException("CONTEXTO_NO_APLICA", "El contexto solo se usa en los términos de tipo valor.");

        var ejemploLimpio = clsTexto.Limpiar(ejemplo);
        if (ejemploLimpio is { Length: > MaxEjemplo })
            throw new clsValidationFailedException("EJEMPLO_MUY_LARGO", $"El ejemplo admite máximo {MaxEjemplo} caracteres.");

        return (texto, normalizado, tipoCanonico, conceptoLimpio, contextoCanonico, ejemploLimpio);
    }

    public static clsConflictException Duplicado(clsTerminoCliente existente) => new("TERMINO_DUPLICADO",
        $"'{existente.Termino}' ya está en el diccionario de {(existente.ClienteId is null ? "todos los clientes" : "este cliente")} " +
        $"({existente.Tipo}, concepto {existente.Concepto}{(existente.Activo ? string.Empty : ", inactivo")}).");

    public static string DiffJson(clsTerminoCliente t) =>
        JsonSerializer.Serialize(new { clienteId = t.ClienteId, termino = t.Termino, tipo = t.Tipo, concepto = t.Concepto, contexto = t.Contexto, activo = t.Activo });
}

// ---------------------------------------------------------------- listar

/// <summary>
/// Los términos del diccionario. Con <paramref name="ClienteId"/> trae los de ese cliente y, por defecto, también los generales; sin él,
/// los de todos. <paramref name="Tipo"/> = columna | unidad | valor. En lugar del id se puede indicar <paramref name="ClienteNit"/>
/// (manda el id): solo busca el cliente local, no lo crea; un NIT sin cliente local no tiene términos propios.
/// </summary>
public sealed record clsListarDiccionarioClienteQuery(
    Guid? ClienteId, bool IncluirGenerales, string? Tipo, string? Buscar, bool SoloActivos, string? ClienteNit = null)
    : IQuery<IReadOnlyList<clsTerminoClienteDto>>;

public sealed class clsListarDiccionarioClienteQueryHandler(IDiccionarioClienteRepository repositorio, clsClienteDeImportacion clienteDeImportacion)
    : IQueryHandler<clsListarDiccionarioClienteQuery, IReadOnlyList<clsTerminoClienteDto>>
{
    public async Task<IReadOnlyList<clsTerminoClienteDto>> Handle(clsListarDiccionarioClienteQuery query, CancellationToken ct = default)
    {
        var tipo = string.IsNullOrWhiteSpace(query.Tipo) ? null : clsDiccionarioClienteReglas.ParsearTipo(query.Tipo);

        var clienteId = query.ClienteId;
        if (clienteId is null && !string.IsNullOrWhiteSpace(query.ClienteNit))
        {
            clienteId = await clienteDeImportacion.BuscarLocalAsync(query.ClienteNit, ct);
            // Sin cliente local no hay términos propios: se filtra por un id que no existe y quedan, si se piden, los generales.
            clienteId ??= Guid.Empty;
        }

        var filas = await repositorio.ListarAsync(clienteId, query.IncluirGenerales, tipo, clsTexto.Limpiar(query.Buscar), query.SoloActivos, ct);
        return filas.Select(clsDiccionarioClienteReglas.ADto).ToList();
    }
}

// ---------------------------------------------------------------- opciones

public sealed record clsObtenerOpcionesDiccionarioClienteQuery : IQuery<clsOpcionesDiccionarioClienteDto>;

public sealed class clsObtenerOpcionesDiccionarioClienteQueryHandler
    : IQueryHandler<clsObtenerOpcionesDiccionarioClienteQuery, clsOpcionesDiccionarioClienteDto>
{
    public Task<clsOpcionesDiccionarioClienteDto> Handle(clsObtenerOpcionesDiccionarioClienteQuery query, CancellationToken ct = default) =>
        Task.FromResult(new clsOpcionesDiccionarioClienteDto(
            clsTerminoCliente.Tipos, clsTerminoCliente.CamposDestino, clsTerminoCliente.Unidades, clsTerminoCliente.Contextos));
}

// ---------------------------------------------------------------- crear

/// <summary>
/// Agrega un término. El cliente se indica con <paramref name="ClienteId"/> o con <paramref name="ClienteNit"/> (con NIT se usa el cliente
/// local o se crea con los datos del DW); sin ninguno aplica a todos los clientes. 400 CLIENTE_AMBIGUO si vienen los dos; 400 si el tipo,
/// el concepto o el contexto no son válidos; 400 CLIENTE_NO_ENCONTRADO si el id no existe; 400 CLIENTE_NIT_INVALIDO si el NIT no es de
/// ningún cliente ni prospecto; 409 TERMINO_DUPLICADO si el cliente ya tiene ese término (normalizado) con el mismo tipo y contexto.
/// </summary>
public sealed record clsCrearTerminoClienteCommand(
    Guid? ClienteId, string? Termino, string? Tipo, string? Concepto, string? Contexto, string? Ejemplo, bool Activo, string? ClienteNit = null)
    : ICommand<clsTerminoClienteDto>;

public sealed class clsCrearTerminoClienteCommandHandler(
    IDiccionarioClienteRepository repositorio, IAuditoriaPort auditoria, ICurrentUserPort usuarioActual, IUnitOfWork uow,
    clsClienteDeImportacion clienteDeImportacion, IMunicipiosRepository municipios)
    : ICommandHandler<clsCrearTerminoClienteCommand, clsTerminoClienteDto>
{
    public Task<clsTerminoClienteDto> Handle(clsCrearTerminoClienteCommand command, CancellationToken ct = default) =>
        Crear(command, reintento: false, ct);

    private async Task<clsTerminoClienteDto> Crear(clsCrearTerminoClienteCommand command, bool reintento, CancellationToken ct)
    {
        var (termino, normalizado, tipo, concepto, contexto, ejemplo) =
            clsDiccionarioClienteReglas.Validar(command.Termino, command.Tipo, command.Concepto, command.Contexto, command.Ejemplo);
        // Las validaciones del DANE van antes que las del cliente.
        await clsDiccionarioClienteReglas.ExigirMunicipioSiEsCiudadAsync(municipios, tipo, contexto, concepto, ct);

        var conNit = !string.IsNullOrWhiteSpace(command.ClienteNit);
        if (command.ClienteId is not null && conNit)
            throw new clsValidationFailedException("CLIENTE_AMBIGUO", "Indica el cliente con clienteId o con clienteNit, no con los dos.");

        Guid? clienteId = command.ClienteId;
        if (clienteId is { } id)
        {
            if (!await repositorio.ClienteExisteAsync(id, ct))
                throw new clsValidationFailedException("CLIENTE_NO_ENCONTRADO", "El cliente no existe.");
        }
        else if (conNit)
            clienteId = await clienteDeImportacion.ObtenerOCrearAsync(command.ClienteNit!, ct);

        var existente = await repositorio.BuscarDuplicadoAsync(clienteId, normalizado, tipo, contexto, excluirId: null, ct);
        if (existente is not null) throw clsDiccionarioClienteReglas.Duplicado(existente);

        var nuevo = new clsTerminoCliente
        {
            ClienteId = clienteId, Termino = termino, TerminoNormalizado = normalizado, Tipo = tipo,
            Concepto = concepto, Contexto = contexto, Ejemplo = ejemplo, Activo = command.Activo,
        };
        repositorio.Agregar(nuevo);
        auditoria.Registrar(usuarioActual.Id, "diccionario_cliente", nuevo.Id, "crear_termino", clsDiccionarioClienteReglas.DiffJson(nuevo));
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (repositorio.EsChoqueUnico(ex))
        {
            // Otra petición insertó primero el mismo término (o creó el mismo cliente por NIT): se vuelve a mirar con lo ya guardado.
            repositorio.DescartarCambiosPendientes();
            var yaGuardado = await repositorio.BuscarDuplicadoAsync(clienteId, normalizado, tipo, contexto, excluirId: null, ct);
            if (yaGuardado is not null) throw clsDiccionarioClienteReglas.Duplicado(yaGuardado);
            if (reintento) throw;
            return await Crear(command, reintento: true, ct);
        }

        // Con el nombre del cliente ya resuelto para la respuesta.
        var guardado = await repositorio.ObtenerAsync(nuevo.Id, ct) ?? nuevo;
        return clsDiccionarioClienteReglas.ADto(guardado);
    }
}

// ---------------------------------------------------------------- editar

/// <summary>
/// Reemplaza los campos editables de un término (el cliente no cambia: para pasarlo a otro se borra y se crea). 404 si no existe; las
/// mismas validaciones que al crear; 409 TERMINO_DUPLICADO si el cambio choca con otro término del mismo cliente.
/// </summary>
public sealed record clsEditarTerminoClienteCommand(
    Guid Id, string? Termino, string? Tipo, string? Concepto, string? Contexto, string? Ejemplo, bool Activo)
    : ICommand<clsTerminoClienteDto>;

public sealed class clsEditarTerminoClienteCommandHandler(
    IDiccionarioClienteRepository repositorio, IAuditoriaPort auditoria, ICurrentUserPort usuarioActual, IUnitOfWork uow, TimeProvider reloj,
    IMunicipiosRepository municipios)
    : ICommandHandler<clsEditarTerminoClienteCommand, clsTerminoClienteDto>
{
    public async Task<clsTerminoClienteDto> Handle(clsEditarTerminoClienteCommand command, CancellationToken ct = default)
    {
        var actual = await repositorio.ObtenerAsync(command.Id, ct)
            ?? throw new clsNotFoundException("TERMINO_NO_ENCONTRADO", "El término no existe.");

        var (termino, normalizado, tipo, concepto, contexto, ejemplo) =
            clsDiccionarioClienteReglas.Validar(command.Termino, command.Tipo, command.Concepto, command.Contexto, command.Ejemplo);
        // Mientras el término quede como ciudad se vuelve a exigir el municipio, aunque el concepto no cambie (por ejemplo, solo para desactivarlo).
        await clsDiccionarioClienteReglas.ExigirMunicipioSiEsCiudadAsync(municipios, tipo, contexto, concepto, ct);

        var existente = await repositorio.BuscarDuplicadoAsync(actual.ClienteId, normalizado, tipo, contexto, excluirId: actual.Id, ct);
        if (existente is not null) throw clsDiccionarioClienteReglas.Duplicado(existente);

        var antes = clsDiccionarioClienteReglas.DiffJson(actual);
        actual.Termino = termino;
        actual.TerminoNormalizado = normalizado;
        actual.Tipo = tipo;
        actual.Concepto = concepto;
        actual.Contexto = contexto;
        actual.Ejemplo = ejemplo;
        actual.Activo = command.Activo;
        actual.UpdatedAt = reloj.GetUtcNow();

        auditoria.Registrar(usuarioActual.Id, "diccionario_cliente", actual.Id, "editar_termino",
            JsonSerializer.Serialize(new { antes = JsonSerializer.Deserialize<JsonElement>(antes), despues = JsonSerializer.Deserialize<JsonElement>(clsDiccionarioClienteReglas.DiffJson(actual)) }));
        try
        {
            await uow.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (repositorio.EsChoqueUnico(ex))
        {
            // Otra petición guardó primero el mismo término: se responde igual que si ya hubiera estado.
            var clienteDelTermino = actual.ClienteId;
            repositorio.DescartarCambiosPendientes();
            var yaGuardado = await repositorio.BuscarDuplicadoAsync(clienteDelTermino, normalizado, tipo, contexto, excluirId: command.Id, ct);
            if (yaGuardado is null) throw;
            throw clsDiccionarioClienteReglas.Duplicado(yaGuardado);
        }

        return clsDiccionarioClienteReglas.ADto(actual);
    }
}

// ---------------------------------------------------------------- eliminar

/// <summary>Borra un término. 404 si no existe.</summary>
public sealed record clsEliminarTerminoClienteCommand(Guid Id) : ICommand<Unit>;

public sealed class clsEliminarTerminoClienteCommandHandler(
    IDiccionarioClienteRepository repositorio, IAuditoriaPort auditoria, ICurrentUserPort usuarioActual, IUnitOfWork uow)
    : ICommandHandler<clsEliminarTerminoClienteCommand, Unit>
{
    public async Task<Unit> Handle(clsEliminarTerminoClienteCommand command, CancellationToken ct = default)
    {
        var termino = await repositorio.ObtenerAsync(command.Id, ct)
            ?? throw new clsNotFoundException("TERMINO_NO_ENCONTRADO", "El término no existe.");

        repositorio.Eliminar(termino);
        auditoria.Registrar(usuarioActual.Id, "diccionario_cliente", termino.Id, "eliminar_termino", clsDiccionarioClienteReglas.DiffJson(termino));
        await uow.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
