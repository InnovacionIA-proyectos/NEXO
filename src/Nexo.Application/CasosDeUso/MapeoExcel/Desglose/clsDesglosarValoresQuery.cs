using System.Globalization;
using System.Text.Json;
using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Common;

namespace Nexo.Application.CasosDeUso.MapeoExcel.Desglose;

/// <summary>
/// Desglosa con IA los textos compuestos de una columna («Turbo Hasta 4.5 ton» → vehículo + peso), siguiendo la explicación que la persona escribe en el chat. No guarda nada.
/// Con <paramref name="ClienteId"/> o <paramref name="ClienteNit"/> y <paramref name="Campo"/> los textos que la persona ya confirmó para ese cliente y campo salen de una vez, sin IA, y los nuevos usan
/// la explicación del request o, si no trae, la guardada. Los textos se mandan a la IA en lotes de 25, hasta 4 llamadas a la vez; lo que devuelve solo vale si está en las listas enviadas.
/// </summary>
public sealed record clsDesglosarValoresQuery(
    string? Columna, string? Instrucciones, IReadOnlyList<string?>? Valores, clsOpcionesDesgloseInput? Opciones,
    Guid? ClienteId = null, string? ClienteNit = null, string? Campo = null)
    : IQuery<clsResultadoDesgloseDto>;

public sealed class clsDesglosarValoresQueryHandler(
    IAsistenteIaPort ia,
    IAliasCatalogoPort alias,
    IDesglosesClienteRepository desgloses,
    clsClienteDeImportacion clienteDeImportacion,
    ICurrentUserPort usuarioActual)
    : IQueryHandler<clsDesglosarValoresQuery, clsResultadoDesgloseDto>
{
    public const int MaxColumna = 100;
    public const int MaxValores = 300;
    public const int MaxCaracteresPorValor = 150;
    public const int TextosPorLote = 25;
    public const int LotesEnParalelo = 4;
    public const int MaxOpcionesPorLista = 200;
    public const int MaxApodosPorCodigo = 12;
    public const int MaxCaracteresApodo = 30;
    public const int MaxDudas = 3;

    public const string AvisoProveedor = "La IA no respondió para una parte de los textos; quedaron sin desglose.";
    public const string AvisoIlegible = "La IA respondió algo que no se pudo leer para una parte de los textos; quedaron sin desglose.";
    public const string AvisoTope = "Se alcanzó el tope diario de IA: los textos nuevos quedaron sin desglose (los guardados sí salieron).";
    public const string NotaSinTexto = "La IA no devolvió este texto.";

    /// <summary>Lo que dijo el modelo de un texto, sin validar.</summary>
    private sealed record ItemIa(
        string? LineaNegocio, string? ClaseViaje, string? ClaseContenedor, string? TipoVehiculo, string? Carroceria, decimal? PesoKg, string? CiudadDevolucion,
        bool? RetornaContenedor, bool? LevanteContenedorDiferente, bool? Exclusivo, bool? Consolidado, double Confianza, string? Nota);

    private sealed record Lote(
        int Inicio, int Cantidad, bool Ok, string? Codigo, bool Ilegible, bool Tope, Dictionary<int, ItemIa> Items, string? Resumen, IReadOnlyList<string> Dudas)
    {
        public static Lote Fallo(int inicio, int cantidad, string codigo, bool ilegible = false, bool tope = false) =>
            new(inicio, cantidad, false, codigo, ilegible, tope, [], null, []);
    }

    private sealed record Listas(
        IReadOnlyList<string> LineasNegocio, IReadOnlyList<string> ClasesViaje, IReadOnlyList<string> ClasesContenedor,
        IReadOnlyList<string> Carrocerias, IReadOnlyList<clsVehiculoOpcionInput> Vehiculos);

    public async Task<clsResultadoDesgloseDto> Handle(clsDesglosarValoresQuery query, CancellationToken ct = default)
    {
        var columna = query.Columna?.Trim();
        if (columna is { Length: > MaxColumna })
            throw new clsValidationFailedException("COLUMNA_DEMASIADO_LARGA", $"La columna admite máximo {MaxColumna} caracteres.");
        var instrucciones = string.IsNullOrWhiteSpace(query.Instrucciones) ? null : query.Instrucciones.Trim();
        if (instrucciones is { Length: > clsPromptDesglose.MaxCaracteresInstrucciones })
            throw new clsValidationFailedException("INSTRUCCIONES_DEMASIADO_LARGAS", $"Las instrucciones admiten máximo {clsPromptDesglose.MaxCaracteresInstrucciones} caracteres.");

        var textos = ValoresDistintos(query.Valores);
        var (clienteId, campo) = await ClienteYCampoAsync(query, ct);

        // Lo que la persona ya confirmó para este cliente y campo.
        var guardados = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        string? instruccionesGuardadas = null;
        if (clienteId is { } cid && campo is not null)
        {
            foreach (var g in await desgloses.ListarAsync(cid, campo, ct))
                guardados.TryAdd(g.TextoNormalizado, clsValoresDeDesglose.Leer(g.Valores));
            instruccionesGuardadas = (await desgloses.ObtenerInstruccionesAsync(cid, campo, ct))?.Instrucciones;
        }
        // «Con cliente» es traer cliente y campo, aunque el cliente no exista en NEXO.
        var conCliente = campo is not null;

        var entradas = new Dictionary<string, clsValorDesglosadoDto>();
        var nuevos = new List<string>();
        foreach (var t in textos)
        {
            if (guardados.TryGetValue(clsResolucionDeCatalogos.Normalizar(t), out var valores)) entradas[t] = DeGuardado(t, valores);
            else nuevos.Add(t);
        }

        IReadOnlyList<clsValorDesglosadoDto> EnOrden() => textos.Select(t => entradas[t]).ToList();
        static clsValorDesglosadoDto Vacio(string t, string? nota = null) => new(t, null, null, null, null, null, null, null, null, null, null, null, 0, nota, clsOrigenesDesglose.SinIa, null);

        if (nuevos.Count == 0)
            return new clsResultadoDesgloseDto(false, clsMotivosSinIa.NoUsada, null, [], EnOrden(), []);

        if (!ia.Habilitada(clsFuncionIa.ImportacionExcel))
        {
            foreach (var t in nuevos) entradas[t] = Vacio(t);
            return new clsResultadoDesgloseDto(false, clsMotivosSinIa.Desactivada, null, [], EnOrden(), []);
        }

        var listas = Limpiar(query.Opciones);
        var apodos = await ApodosAsync(ct);
        var explicacion = instrucciones ?? instruccionesGuardadas;
        var clases = listas.ClasesContenedor.Select(c => new clsPromptDesglose.ClaseContenedor(c, ApodosDe(apodos, c))).ToList();
        var vehiculos = listas.Vehiculos.Select(v => new clsPromptDesglose.Vehiculo(v.Codigo!, v.Descripcion, ApodosDe(apodos, v.Codigo!))).ToList();

        var lotes = await EjecutarLotesAsync(nuevos, conCliente, columna, explicacion, listas, clases, vehiculos, ct);

        var avisos = new List<string>();
        if (lotes.Any(l => !l.Ok && !l.Ilegible && !l.Tope)) avisos.Add(AvisoProveedor);
        if (lotes.Any(l => l.Ilegible)) avisos.Add(AvisoIlegible);
        if (lotes.Any(l => l.Tope)) avisos.Add(AvisoTope);

        if (lotes.All(l => !l.Ok))
        {
            foreach (var t in nuevos) entradas[t] = Vacio(t);
            return new clsResultadoDesgloseDto(false, lotes.First().Codigo, null, [], EnOrden(), lotes.Any(l => l.Tope) ? [AvisoTope] : []);
        }

        for (var i = 0; i < nuevos.Count; i++)
        {
            var lote = lotes.First(l => i >= l.Inicio && i < l.Inicio + l.Cantidad);
            entradas[nuevos[i]] = lote.Ok && lote.Items.TryGetValue(i, out var item)
                ? DeLaIa(nuevos[i], item, listas)
                : Vacio(nuevos[i], NotaSinTexto);
        }

        var resumen = lotes.Where(l => l.Ok).Select(l => l.Resumen).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));
        var dudas = lotes.Where(l => l.Ok).SelectMany(l => l.Dudas).Distinct(StringComparer.Ordinal).Take(MaxDudas).ToList();
        return new clsResultadoDesgloseDto(true, null, resumen, dudas, EnOrden(), avisos);
    }

    // ---------------------------------------------------------------- el request

    private static List<string> ValoresDistintos(IReadOnlyList<string?>? valores)
    {
        var distintos = new List<string>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var v in valores ?? [])
        {
            var t = v?.Trim();
            if (string.IsNullOrEmpty(t)) continue;
            if (vistos.Add(t)) distintos.Add(t);
        }
        if (distintos.Count == 0) throw new clsValidationFailedException("VALORES_REQUERIDOS", "Envía los textos a desglosar.");
        if (distintos.Count > MaxValores)
            throw new clsValidationFailedException("DEMASIADOS_VALORES", $"Se pueden desglosar hasta {MaxValores} textos distintos por llamada.");
        if (distintos.Any(t => t.Length > MaxCaracteresPorValor))
            throw new clsValidationFailedException("VALOR_DEMASIADO_LARGO", $"Un texto a desglosar admite máximo {MaxCaracteresPorValor} caracteres.");
        return distintos;
    }

    /// <summary>
    /// «Con cliente» es traer <c>clienteId</c> o <c>clienteNit</c> y <c>campo</c> (aunque el cliente no exista en NEXO). Con NIT solo se busca el cliente local: no se crea.
    /// El campo se valida antes que el cliente.
    /// </summary>
    private async Task<(Guid? ClienteId, string? Campo)> ClienteYCampoAsync(clsDesglosarValoresQuery query, CancellationToken ct)
    {
        var conCampo = !string.IsNullOrWhiteSpace(query.Campo);
        var conCliente = query.ClienteId is not null || !string.IsNullOrWhiteSpace(query.ClienteNit);

        var campo = conCampo ? clsDesgloseCampos.Exigir(query.Campo) : null;
        if (conCampo && !conCliente) throw new clsValidationFailedException("CLIENTE_REQUERIDO", "Con campo indica también el cliente (clienteId o clienteNit).");
        if (!conCampo && conCliente) throw new clsValidationFailedException("CAMPO_REQUERIDO", "Con cliente indica también el campo de NEXO al que se mapeó la columna.");
        if (!conCampo) return (null, null);

        return (query.ClienteId ?? await clienteDeImportacion.BuscarLocalAsync(query.ClienteNit, ct), campo);
    }

    // ---------------------------------------------------------------- las listas y los apodos

    private static IReadOnlyList<string> LimpiarLista(IReadOnlyList<string?>? lista)
    {
        var resultado = new List<string>();
        var vistos = new HashSet<string>();
        foreach (var x in lista ?? [])
        {
            var t = x?.Trim();
            if (string.IsNullOrEmpty(t) || t.Length > MaxCaracteresPorValor) continue;
            if (vistos.Add(clsTexto.Normalizar(t))) resultado.Add(t);
            if (resultado.Count == MaxOpcionesPorLista) break;
        }
        return resultado;
    }

    private static Listas Limpiar(clsOpcionesDesgloseInput? o)
    {
        var vehiculos = new List<clsVehiculoOpcionInput>();
        var vistos = new HashSet<string>();
        foreach (var v in o?.Vehiculos ?? [])
        {
            var codigo = v?.Codigo?.Trim();
            if (string.IsNullOrEmpty(codigo) || codigo.Length > 30) continue;
            if (!vistos.Add(clsTexto.Normalizar(codigo))) continue;
            vehiculos.Add(new clsVehiculoOpcionInput(codigo, string.IsNullOrWhiteSpace(v!.Descripcion) ? null : v.Descripcion.Trim()));
            if (vehiculos.Count == MaxOpcionesPorLista) break;
        }
        return new Listas(LimpiarLista(o?.LineasNegocio), LimpiarLista(o?.ClasesViaje), LimpiarLista(o?.ClasesContenedor), LimpiarLista(o?.Carrocerias), vehiculos);
    }

    /// <summary>
    /// Los apodos de <c>tbl_alias_elementos</c> por código (sin filtrar por tipo de elemento): solo activos, sin el que es igual al propio código, de máximo 30 caracteres, los más cortos primero
    /// (a igual largo, alfabético sin distinguir mayúsculas), sin repetidos que solo cambian en mayúsculas o tildes y máximo 12 por código. Si la consulta falla se sigue sin ellos.
    /// </summary>
    private async Task<Dictionary<string, IReadOnlyList<string>>> ApodosAsync(CancellationToken ct)
    {
        try
        {
            return (await alias.ListarAsync(null, ct))
                .Where(a => a.Activo)
                .GroupBy(a => clsTexto.Normalizar(a.Codigo))
                .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g
                    .Select(a => a.Alias.Trim())
                    .Where(a => a.Length is > 0 and <= MaxCaracteresApodo && clsTexto.Normalizar(a) != g.Key)
                    .OrderBy(a => a.Length).ThenBy(a => a, StringComparer.OrdinalIgnoreCase)
                    .DistinctBy(clsTexto.Normalizar)
                    .Take(MaxApodosPorCodigo)
                    .ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> ApodosDe(Dictionary<string, IReadOnlyList<string>> apodos, string codigo) =>
        apodos.TryGetValue(clsTexto.Normalizar(codigo), out var a) ? a : [];

    // ---------------------------------------------------------------- las llamadas a la IA

    private async Task<IReadOnlyList<Lote>> EjecutarLotesAsync(
        IReadOnlyList<string> nuevos, bool conCliente, string? columna, string? explicacion, Listas listas,
        IReadOnlyList<clsPromptDesglose.ClaseContenedor> clases, IReadOnlyList<clsPromptDesglose.Vehiculo> vehiculos, CancellationToken ct)
    {
        var esquema = clsPromptDesglose.EsquemaDeSalida();
        var enParalelo = new SemaphoreSlim(LotesEnParalelo);
        var tareas = new List<Task<Lote>>();
        for (var inicio = 0; inicio < nuevos.Count; inicio += TextosPorLote)
        {
            var desde = inicio;
            var cantidad = Math.Min(TextosPorLote, nuevos.Count - inicio);
            tareas.Add(Task.Run(async () =>
            {
                await enParalelo.WaitAsync(ct);
                try { return await LlamarAsync(desde, cantidad, nuevos, conCliente, columna, explicacion, listas, clases, vehiculos, esquema, ct); }
                finally { enParalelo.Release(); }
            }, ct));
        }
        return await Task.WhenAll(tareas);
    }

    private async Task<Lote> LlamarAsync(
        int inicio, int cantidad, IReadOnlyList<string> nuevos, bool conCliente, string? columna, string? explicacion, Listas listas,
        IReadOnlyList<clsPromptDesglose.ClaseContenedor> clases, IReadOnlyList<clsPromptDesglose.Vehiculo> vehiculos, string esquema, CancellationToken ct)
    {
        var textos = Enumerable.Range(inicio, cantidad).Select(i => new clsPromptDesglose.Texto(i, nuevos[i])).ToList();
        var mensaje = clsPromptDesglose.Mensaje(columna, explicacion, listas.LineasNegocio, listas.ClasesViaje, clases, listas.Carrocerias, vehiculos, textos);

        clsRespuestaIa respuesta;
        try
        {
            respuesta = await ia.CompletarAsync(new clsPeticionIa(
                clsFuncionIa.ImportacionExcel, clsPromptDesglose.Instrucciones(), [new clsMensajeIa(clsMensajeIa.RolUsuario, mensaje)], esquema,
                MaxTokensSalida: clsPromptDesglose.MaxTokensSalida, UsuarioId: usuarioActual.Id), ct);
        }
        catch (clsLimiteExcedidoException ex) when (conCliente)
        {
            // Con cliente y campo el tope no corta la respuesta: los guardados salen igual y los nuevos quedan sin desglose.
            return Lote.Fallo(inicio, cantidad, ex.Code, tope: true);
        }
        catch (clsIaRespuestaNoUtilException ex)
        {
            return Lote.Fallo(inicio, cantidad, ex.Code, ilegible: true);
        }
        catch (clsServiceUnavailableException ex)
        {
            return Lote.Fallo(inicio, cantidad, ex.Code);
        }

        try
        {
            return Interpretar(respuesta.JsonEstructurado ?? respuesta.Texto, inicio, cantidad);
        }
        catch (JsonException)
        {
            return Lote.Fallo(inicio, cantidad, "IA_RESPUESTA_INVALIDA", ilegible: true);
        }
    }

    /// <summary>Lo que respondió el modelo para un lote. Un <c>i</c> que no pertenece al lote se ignora y, si se repite, vale el primero.</summary>
    private static Lote Interpretar(string? json, int inicio, int cantidad)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new JsonException("Respuesta vacía.");
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("valores", out var lista) || lista.ValueKind != JsonValueKind.Array)
            throw new JsonException("La respuesta no trae «valores».");

        static string? Texto(JsonElement e, string nombre) =>
            e.TryGetProperty(nombre, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        static bool? Booleano(JsonElement e, string nombre) =>
            e.TryGetProperty(nombre, out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.GetBoolean() : null;

        var items = new Dictionary<int, ItemIa>();
        foreach (var el in lista.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            if (!el.TryGetProperty("i", out var iEl) || !iEl.TryGetInt32(out var i) || i < inicio || i >= inicio + cantidad || items.ContainsKey(i)) continue;

            decimal? peso = null;
            if (el.TryGetProperty("pesoKg", out var pEl) && pEl.ValueKind == JsonValueKind.Number)
            {
                if (pEl.TryGetDecimal(out var d)) peso = d;
                else if (pEl.TryGetDouble(out var db) && db is > -1e15 and < 1e15) peso = (decimal)db;
            }
            var confianza = el.TryGetProperty("confianza", out var cEl) && cEl.ValueKind == JsonValueKind.Number && cEl.TryGetDouble(out var c) ? Math.Clamp(c, 0, 1) : 0;
            var nota = Texto(el, "nota")?.Trim();
            items[i] = new ItemIa(
                Texto(el, "lineaNegocio"), Texto(el, "claseViaje"), Texto(el, "claseContenedor"), Texto(el, "tipoVehiculo"), Texto(el, "carroceria"), peso, Texto(el, "ciudadDevolucion"),
                Booleano(el, "retornaContenedor"), Booleano(el, "levanteContenedorDiferente"), Booleano(el, "exclusivo"), Booleano(el, "consolidado"), confianza,
                string.IsNullOrEmpty(nota) ? null : nota);
        }

        var resumen = Texto(doc.RootElement, "resumen")?.Trim();
        var dudas = doc.RootElement.TryGetProperty("dudas", out var dEl) && dEl.ValueKind == JsonValueKind.Array
            ? dEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!.Trim()).Where(x => x.Length > 0).ToList()
            : [];
        return new Lote(inicio, cantidad, true, null, false, false, items, string.IsNullOrEmpty(resumen) ? null : resumen, dudas);
    }

    // ---------------------------------------------------------------- lo guardado y lo que dice el modelo

    private static clsValorDesglosadoDto DeGuardado(string texto, IReadOnlyDictionary<string, string> v)
    {
        string? De(string clave) => v.TryGetValue(clave, out var x) ? x : null;
        decimal? Numero(string clave) => De(clave) is { } x ? clsValoresDeDesglose.LeerNumero(x) : null;
        return new clsValorDesglosadoDto(
            texto, De("lineaNegocio"), De("claseViaje"), De("claseContenedor"), De("tipoVehiculo"), De("carroceria"), Numero("peso"), De("ciudadDevolucion"),
            clsValoresDeDesglose.ASiNo(De("retornaContenedorSiNo")), clsValoresDeDesglose.ASiNo(De("levanteContenedorDiferente")),
            clsValoresDeDesglose.ASiNo(De("exclusivo")), clsValoresDeDesglose.ASiNo(De("consolidado")),
            1, null, clsOrigenesDesglose.Guardado, Numero("valorMercancia"));
    }

    /// <summary>
    /// Lo que el modelo dijo, validado en código: cada valor de lista debe estar en la lista enviada (sin importar mayúsculas ni tildes y con los espacios repetidos colapsados; sale con la escritura
    /// de la lista) o sale null con una nota; el peso se redondea a 2 decimales y vale de más de 0 a 100.000 kg; la ciudad es texto (máximo 150); la confianza va de 0 a 1.
    /// </summary>
    private static clsValorDesglosadoDto DeLaIa(string texto, ItemIa i, Listas listas)
    {
        var extras = new List<string>();

        string? EnLista(string? crudo, IReadOnlyList<string> opciones, string nombreLista)
        {
            var t = crudo?.Trim();
            if (string.IsNullOrEmpty(t)) return null;
            var normalizado = clsTexto.Normalizar(t);
            var valor = opciones.FirstOrDefault(o => clsTexto.Normalizar(o) == normalizado);
            if (valor is null) extras.Add($"«{t}» no está en la lista de {nombreLista}.");
            return valor;
        }

        var linea = EnLista(i.LineaNegocio, listas.LineasNegocio, "líneas de negocio");
        var viaje = EnLista(i.ClaseViaje, listas.ClasesViaje, "clases de viaje");
        var contenedor = EnLista(i.ClaseContenedor, listas.ClasesContenedor, "clases de contenedor");
        var vehiculo = EnLista(i.TipoVehiculo, listas.Vehiculos.Select(v => v.Codigo!).ToList(), "vehículos");
        var carroceria = EnLista(i.Carroceria, listas.Carrocerias, "carrocerías");

        decimal? peso = null;
        if (i.PesoKg is { } bruto)
        {
            var r = Math.Round(bruto, 2);
            if (r > 0 && r <= clsValoresDeDesglose.PesoMaximoKg) peso = r;
            else extras.Add($"El peso {bruto.ToString("0.####", CultureInfo.InvariantCulture)} kg no es válido.");
        }

        var ciudad = i.CiudadDevolucion?.Trim();
        if (string.IsNullOrEmpty(ciudad)) ciudad = null;
        else if (ciudad.Length > MaxCaracteresPorValor) ciudad = ciudad[..MaxCaracteresPorValor];

        var nota = string.Join(" ", new[] { i.Nota }.Concat(extras).Where(n => !string.IsNullOrWhiteSpace(n)));
        return new clsValorDesglosadoDto(
            texto, linea, viaje, contenedor, vehiculo, carroceria, peso, ciudad, i.RetornaContenedor, i.LevanteContenedorDiferente, i.Exclusivo, i.Consolidado,
            Math.Clamp(i.Confianza, 0, 1), nota.Length == 0 ? null : nota, clsOrigenesDesglose.Ia, null);
    }
}
