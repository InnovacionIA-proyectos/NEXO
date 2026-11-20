using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Nexo.Application.CasosDeUso.ImportacionArchivos.DTOs;
using Nexo.Application.CasosDeUso.LecturaExcel;
using Nexo.Application.CasosDeUso.LecturaExcel.DTOs;
using Nexo.Application.CasosDeUso.MapeoExcel;
using Nexo.Application.CasosDeUso.MapeoExcel.DTOs;
using Nexo.Application.CasosDeUso.MapeoExcel.Normalizacion;
using Nexo.Application.CasosDeUso.PlantillasMapeo;
using Nexo.Application.CasosDeUso.PlantillasMapeo.DTOs;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Common;
using static Nexo.Application.CasosDeUso.ImportacionArchivos.DTOs.clsEstadosDeImportacion;

namespace Nexo.Application.CasosDeUso.ImportacionArchivos;

/// <summary>
/// Importa un Excel o un PDF de un cliente en una sola llamada: lee la estructura, mapea las columnas, convierte las filas, normaliza los textos libres
/// y devuelve cada fila con su estado (<c>listo</c> · <c>revisar</c> · <c>error</c>) y su hoja y fila de origen. No captura nada: la captura sigue siendo una
/// confirmación aparte con las líneas que la persona acepte.
/// </summary>
/// <param name="RecetaJson">Una receta de lectura ya conocida (la de una respuesta anterior, ajustada o no); sin <paramref name="Instrucciones"/> se ejecuta tal cual.</param>
/// <param name="Mapeo">Un mapeo de columnas ya confirmado; se aplica a todas las tablas. Sin él se usa plantilla, diccionario y, si hace falta, la IA.</param>
/// <param name="GuardarFormato">Si hay filas válidas, guarda la receta y el mapeo para el cliente (los próximos archivos con ese formato no usan IA). Requiere cliente.</param>
public sealed record clsImportarArchivoCommand(
    Stream Archivo, string NombreArchivo, Guid? ClienteId, string? ClienteNit, string? Instrucciones, string? RecetaJson,
    IReadOnlyList<clsColumnaAAplicar>? Mapeo, bool GuardarFormato)
    : ICommand<clsImportacionDto>;

/// <summary>
/// Escalera de la más barata a la más cara, para que un formato conocido no pague IA:
/// A) <b>sin IA</b>: la receta guardada del cliente (o la lectura simple), la plantilla o el diccionario del cliente y las reglas exactas;
/// B) si A no convierte al menos el 60 % de las filas con datos (o una tabla queda sin mapeo), <b>IA solo para el mapeo</b>, reutilizando la lectura de A;
/// C) si tampoco alcanza, <b>IA también para la receta</b> (dónde están los encabezados y los datos);
/// y la normalización de los textos libres usa reglas y, solo para lo pendiente, UNA llamada a la IA.
/// Una instrucción de la persona va directo a la IA. Si la IA falla o llega al tope diario, el paso se hace sin ella y se avisa: nunca se pierde la importación.
/// </summary>
public sealed class clsImportarArchivoCommandHandler(
    ICommandHandler<clsLeerEstructuraCommand, clsLecturaEstructuraDto> leer,
    IQueryHandler<clsSugerirMapeoExcelQuery, clsSugerenciaMapeoDto> sugerir,
    IQueryHandler<clsAplicarMapeoExcelQuery, clsResultadoAplicarMapeoDto> aplicar,
    IQueryHandler<clsNormalizarValoresQuery, clsResultadoNormalizacionDto> normalizar,
    ICommandHandler<clsGuardarRecetaLecturaCommand, clsRecetaGuardadaResultadoDto> guardarReceta,
    ICommandHandler<clsGuardarPlantillaMapeoCommand, clsPlantillaGuardadaDto> guardarPlantilla,
    clsClienteDeImportacion clienteDeImportacion, IAsistenteIaPort ia)
    : ICommandHandler<clsImportarArchivoCommand, clsImportacionDto>
{
    /// <summary>Una pasada sin IA basta si convierte al menos esta parte de las filas con datos.</summary>
    public const double ProporcionSuficiente = 0.6;

    public const int MaxMotivosDeErrorPorFila = 5;
    private const int MaxValoresPorLlamada = clsNormalizarValoresQueryHandler.MaxValores;
    private const double ConfianzaSinRevision = 0.85;
    private const string Ignorar = "ignorar";

    private sealed record Tabla(
        clsHojaExcelDto Datos, string OrigenMapeo, Guid? PlantillaId, IReadOnlyList<clsColumnaMapeadaDto> Columnas, IReadOnlyList<string> Dudas,
        IReadOnlyList<clsColumnaAAplicar> Aplicadas, clsResultadoAplicarMapeoDto? Resultado, string? Error, string? MensajeDeError);

    private sealed class Medidas
    {
        public long LecturaMs, MapeoMs, AplicacionMs, NormalizacionMs, GuardadoMs;
        public int LlamadasIa;
    }

    private sealed record Pasada(clsLecturaEstructuraDto Lectura, IReadOnlyList<Tabla> Tablas)
    {
        public int Lineas => Tablas.Sum(t => t.Resultado?.Lineas.Count ?? 0);
        public int ConDatos => Tablas.Sum(t => (t.Resultado?.Lineas.Count ?? 0) + (t.Resultado?.FilasConErrores ?? 0));
        public bool Suficiente => Tablas.Count > 0 && Tablas.All(t => t.Error is null) && Lineas > 0 && Lineas >= ProporcionSuficiente * ConDatos;
    }

    public async Task<clsImportacionDto> Handle(clsImportarArchivoCommand command, CancellationToken ct = default)
    {
        var total = Stopwatch.StartNew();
        var medidas = new Medidas();
        var avisos = new List<string>();

        // El archivo se lee varias veces (cada paso lo recibe como stream): se guarda una sola vez en memoria.
        await using var archivo = new MemoryStream();
        await command.Archivo.CopyToAsync(archivo, ct);

        var clienteId = command.ClienteId ?? await clienteDeImportacion.BuscarLocalAsync(command.ClienteNit, ct);
        var instrucciones = clsTexto.Limpiar(command.Instrucciones);
        var recetaYMapeoDados = !string.IsNullOrWhiteSpace(command.RecetaJson) && command.Mapeo is { Count: > 0 };

        // Escalera: A) sin IA; B) IA solo para el mapeo, reutilizando la lectura de A; C) IA también para la receta. Una instrucción de la persona va directo a C.
        var escalera = instrucciones is null ? clsEscaleraDeImportacion.SinIa : clsEscaleraDeImportacion.IaDirecta;
        var pasada = await PasadaAsync(command, archivo, clienteId, instrucciones, iaReceta: instrucciones is not null, iaMapeo: instrucciones is not null, null, medidas, avisos, ct);

        if (!pasada.Suficiente && instrucciones is null && !recetaYMapeoDados && ia.Habilitada(clsFuncionIa.ImportacionExcel))
        {
            if (command.Mapeo is null && pasada.Lectura.Tablas.Any(t => t.Filas.Count > 0))
            {
                var soloMapeo = await PasadaAsync(command, archivo, clienteId, instrucciones, iaReceta: false, iaMapeo: true, pasada.Lectura, medidas, avisos, ct);
                if (pasada.Lineas == 0 || soloMapeo.Lineas > pasada.Lineas)
                {
                    pasada = soloMapeo;
                    escalera = clsEscaleraDeImportacion.IaEnMapeo;
                }
            }
            if (!pasada.Suficiente)
            {
                var completa = await PasadaAsync(command, archivo, clienteId, instrucciones, iaReceta: true, iaMapeo: true, null, medidas, avisos, ct);
                if (pasada.Lineas == 0 || completa.Lineas > pasada.Lineas)
                {
                    pasada = completa;
                    escalera = clsEscaleraDeImportacion.IaEnRecetaYMapeo;
                }
            }
            if (escalera != clsEscaleraDeImportacion.SinIa) avisos.Add("La lectura sin IA no dio suficientes filas; se usó la IA para entender el archivo.");
        }

        var resultado = await ArmarAsync(command, pasada, clienteId, medidas, avisos, ct);

        bool? guardado = null;
        if (command.GuardarFormato)
            guardado = await GuardarAsync(command, archivo, pasada, clienteId, medidas, avisos, ct);

        var lectura = pasada.Lectura;
        var tiempos = new clsTiemposDeImportacionDto(
            total.ElapsedMilliseconds, medidas.LecturaMs, medidas.MapeoMs, medidas.AplicacionMs, medidas.NormalizacionMs, medidas.GuardadoMs, medidas.LlamadasIa, escalera);

        var todas = resultado.SelectMany(t => t.Filas).ToList();
        var omitidos = pasada.Tablas.Sum(t => t.Resultado is null ? 0 : Math.Max(0, t.Resultado.TotalErrores - t.Resultado.Errores.Count));
        var totales = new clsTotalesDeImportacionDto(
            pasada.Tablas.Sum(t => t.Datos.TotalFilas),
            todas.Count(f => f.Estado == Listo),
            todas.Count(f => f.Estado == Revisar),
            pasada.Tablas.Sum(t => t.Resultado?.FilasConErrores ?? 0),
            pasada.Tablas.Sum(t => t.Resultado?.FilasVacias ?? 0),
            omitidos);

        avisos.AddRange(lectura.Avisos);
        if (pasada.Tablas.Count == 0) avisos.Add("El archivo no dio ninguna tabla con filas. Indica en las instrucciones qué hojas o tablas usar.");

        var formato = Path.GetExtension(command.NombreArchivo).Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "excel";
        return new clsImportacionDto(
            command.NombreArchivo, formato, clienteId, new clsLecturaDeImportacionDto(
                lectura.OrigenReceta, lectura.Similitud, lectura.RecetaGuardadaId, lectura.IaUsada, lectura.MotivoSinIa, lectura.Receta,
                lectura.Resumen, lectura.Dudas, lectura.Cambios),
            resultado, totales, avisos.Distinct().ToList(), tiempos, guardado);
    }

    // ---------------------------------------------------------------- una pasada: leer, mapear y aplicar

    private async Task<Pasada> PasadaAsync(
        clsImportarArchivoCommand command, MemoryStream archivo, Guid? clienteId, string? instrucciones, bool iaReceta, bool iaMapeo,
        clsLecturaEstructuraDto? lecturaPrevia, Medidas medidas, List<string> avisos, CancellationToken ct)
    {
        var lectura = lecturaPrevia;
        if (lectura is null)
        {
            var reloj = Stopwatch.StartNew();
            archivo.Position = 0;
            var comando = new clsLeerEstructuraCommand(archivo, command.NombreArchivo, clienteId, command.ClienteNit, instrucciones, command.RecetaJson, iaReceta);
            try
            {
                lectura = await leer.Handle(comando, ct);
            }
            catch (clsLimiteExcedidoException) when (iaReceta)
            {
                avisos.Add("Se superó el tope diario de IA: el archivo se leyó sin ella.");
                archivo.Position = 0;
                lectura = await leer.Handle(comando with { UsarIa = false }, ct);
                iaMapeo = false;
            }
            medidas.LecturaMs += reloj.ElapsedMilliseconds;
            if (lectura.IaUsada) medidas.LlamadasIa++;
        }

        var tablas = new List<Tabla>();
        foreach (var datos in lectura.Tablas)
        {
            if (datos.Filas.Count == 0)
            {
                avisos.Add($"La tabla «{datos.Nombre}» no tiene filas con datos.");
                continue;
            }
            tablas.Add(await ProcesarTablaAsync(command, datos, clienteId, iaMapeo, medidas, avisos, ct));
        }
        return new Pasada(lectura, tablas);
    }

    private async Task<Tabla> ProcesarTablaAsync(
        clsImportarArchivoCommand command, clsHojaExcelDto datos, Guid? clienteId, bool usarIa, Medidas medidas, List<string> avisos, CancellationToken ct)
    {
        var reloj = Stopwatch.StartNew();
        IReadOnlyList<clsColumnaMapeadaDto> columnas;
        IReadOnlyList<string> dudas = [];
        Guid? plantillaId = null;
        string origenMapeo;

        if (command.Mapeo is { Count: > 0 } dado)
        {
            columnas = dado.Select(c => new clsColumnaMapeadaDto(
                c.Indice, c.Indice < datos.Encabezados.Count ? datos.Encabezados[c.Indice] : string.Empty, c.Campo ?? Ignorar,
                c.Transformacion ?? clsTransformacionesMapeo.Ninguna, 1.0, "enviado", null)).ToList();
            origenMapeo = "enviado";
        }
        else
        {
            var consulta = new clsSugerirMapeoExcelQuery(clienteId, datos.Encabezados, datos.Filas, usarIa);
            clsSugerenciaMapeoDto sugerencia;
            try
            {
                sugerencia = await sugerir.Handle(consulta, ct);
            }
            catch (clsLimiteExcedidoException) when (usarIa)
            {
                avisos.Add("Se superó el tope diario de IA: el mapeo de columnas se hizo sin ella.");
                sugerencia = await sugerir.Handle(consulta with { UsarIa = false }, ct);
            }
            if (sugerencia.IaUsada) medidas.LlamadasIa++;
            columnas = sugerencia.Columnas;
            dudas = sugerencia.Dudas;
            plantillaId = sugerencia.PlantillaId;
            origenMapeo = OrigenDelMapeo(sugerencia);
        }
        medidas.MapeoMs += reloj.ElapsedMilliseconds;

        var aplicadas = columnas.Where(c => !string.Equals(c.Campo, Ignorar, StringComparison.OrdinalIgnoreCase))
            .Select(c => new clsColumnaAAplicar(c.Indice, c.Campo, c.Transformacion)).ToList();

        reloj.Restart();
        try
        {
            // Primera fila = 1: el número de fila que devuelve se traduce a la fila de la hoja con FilasOrigen.
            var resultado = await aplicar.Handle(new clsAplicarMapeoExcelQuery(clienteId, aplicadas, datos.Filas, PrimeraFila: 1), ct);
            medidas.AplicacionMs += reloj.ElapsedMilliseconds;
            return new Tabla(datos, origenMapeo, plantillaId, columnas, dudas, aplicadas, resultado, null, null);
        }
        catch (clsValidationFailedException ex)
        {
            // El mapeo de esta tabla no sirve (falta origen o destino, columnas repetidas…): las demás tablas siguen.
            medidas.AplicacionMs += reloj.ElapsedMilliseconds;
            return new Tabla(datos, origenMapeo, plantillaId, columnas, dudas, aplicadas, null, ex.Code, ex.Message);
        }
    }

    private static string OrigenDelMapeo(clsSugerenciaMapeoDto s)
    {
        if (s.PlantillaId is not null) return "plantilla";
        var usadas = s.Columnas.Where(c => !string.Equals(c.Campo, Ignorar, StringComparison.OrdinalIgnoreCase)).Select(c => c.Origen).ToList();
        if (usadas.Contains("ia")) return "ia";
        return usadas.Contains("diccionario") ? "diccionario" : "ninguno";
    }

    // ---------------------------------------------------------------- normalizar y armar las filas

    private async Task<IReadOnlyList<clsTablaImportadaDto>> ArmarAsync(
        clsImportarArchivoCommand command, Pasada pasada, Guid? clienteId, Medidas medidas, List<string> avisos, CancellationToken ct)
    {
        var normalizadas = await NormalizarAsync(pasada, clienteId, medidas, avisos, ct);

        var salida = new List<clsTablaImportadaDto>();
        foreach (var t in pasada.Tablas)
        {
            var filas = new List<clsLineaDeImportacionDto>();
            if (t.Resultado is { } r)
            {
                foreach (var l in r.Lineas)
                    filas.Add(ArmarLinea(t, l, normalizadas));
                foreach (var grupo in r.Errores.GroupBy(e => e.Fila))
                {
                    var motivos = grupo.Take(MaxMotivosDeErrorPorFila)
                        .Select(e => new clsMotivoDeFilaDto("error", e.Codigo, e.Campo, e.Mensaje)).ToList();
                    filas.Add(new clsLineaDeImportacionDto(t.Datos.Nombre, FilaDeOrigen(t.Datos, grupo.Key), Error, motivos, null));
                }
            }
            salida.Add(new clsTablaImportadaDto(
                t.Datos.Nombre, t.Datos.FilaEncabezado, t.Datos.TotalFilas, t.OrigenMapeo, t.PlantillaId, t.Columnas, t.Dudas, t.Error, t.MensajeDeError,
                filas.OrderBy(f => f.Fila).ToList()));
        }
        return salida;
    }

    private static int FilaDeOrigen(clsHojaExcelDto tabla, int fila) =>
        tabla.FilasOrigen is { } o && fila >= 1 && fila <= o.Count && o[fila - 1] > 0 ? o[fila - 1] : fila;

    private async Task<Dictionary<(string Campo, string Texto), clsValorNormalizadoDto>> NormalizarAsync(
        Pasada pasada, Guid? clienteId, Medidas medidas, List<string> avisos, CancellationToken ct)
    {
        var resultado = new Dictionary<(string, string), clsValorNormalizadoDto>();
        var distintos = new Dictionary<(string Campo, string Texto), clsValorANormalizar>();
        foreach (var l in pasada.Tablas.SelectMany(t => t.Resultado?.Lineas ?? []))
            foreach (var (campo, texto) in CamposAResolver(l))
                if (!string.IsNullOrWhiteSpace(texto) && texto.Length <= clsNormalizarValoresQueryHandler.MaxCaracteresPorValor)
                    distintos.TryAdd((campo, texto), new clsValorANormalizar(campo, texto));
        if (distintos.Count == 0) return resultado;

        var reloj = Stopwatch.StartNew();
        var usarIa = true;
        foreach (var bloque in distintos.Values.Chunk(MaxValoresPorLlamada))
        {
            clsResultadoNormalizacionDto respuesta;
            try
            {
                respuesta = await normalizar.Handle(new clsNormalizarValoresQuery(clienteId, bloque, usarIa), ct);
            }
            catch (clsLimiteExcedidoException) when (usarIa)
            {
                usarIa = false;
                avisos.Add("Se superó el tope diario de IA: los textos libres se normalizaron solo con reglas; revisa los que quedaron sin resolver.");
                respuesta = await normalizar.Handle(new clsNormalizarValoresQuery(clienteId, bloque, false), ct);
            }
            if (respuesta.IaUsada) medidas.LlamadasIa++;
            foreach (var v in respuesta.Valores) resultado[(v.Campo, v.Valor)] = v;
        }
        medidas.NormalizacionMs += reloj.ElapsedMilliseconds;
        return resultado;
    }

    private static IEnumerable<(string Campo, string? Texto)> CamposAResolver(clsLineaImportadaDto l)
    {
        yield return (clsNormalizarValoresQueryHandler.CampoVehiculo, l.TipoVehiculo);
        yield return (clsNormalizarValoresQueryHandler.CampoCarroceria, l.Carroceria);
        yield return (clsNormalizarValoresQueryHandler.CampoLineaNegocio, l.LineaNegocio);
        yield return (clsNormalizarValoresQueryHandler.CampoCiudad, l.Origen);
        yield return (clsNormalizarValoresQueryHandler.CampoCiudad, l.Destino);
        yield return (clsNormalizarValoresQueryHandler.CampoCiudad, l.CiudadDevolucionContenedor);
        yield return (clsNormalizarValoresQueryHandler.CampoCiudad, l.CiudadLevanteContenedor);
    }

    private static clsLineaDeImportacionDto ArmarLinea(Tabla t, clsLineaImportadaDto l, Dictionary<(string Campo, string Texto), clsValorNormalizadoDto> normalizadas)
    {
        var motivos = new List<clsMotivoDeFilaDto>();

        clsValorNormalizadoDto? Buscar(string campo, string? texto) =>
            !string.IsNullOrWhiteSpace(texto) && normalizadas.TryGetValue((campo, texto), out var v) ? v : null;

        // Devuelve el valor a enviar a la captura y deja el motivo cuando no se resolvió o lo propuso la IA con poca seguridad.
        string? Valor(string campo, string nombreCampo, string? texto, string codigoSinResolver, string mensaje, bool anularSiNoResuelve = false)
        {
            if (string.IsNullOrWhiteSpace(texto)) return texto;
            var v = Buscar(campo, texto);
            if (v is { Estado: clsNormalizarValoresQueryHandler.Resuelto, Codigo: { } codigo })
            {
                if (v.Origen == "ia")
                    motivos.Add(new(v.Confianza < ConfianzaSinRevision ? "revisar" : "info", "RESUELTO_POR_IA", nombreCampo,
                        $"«{texto}» se tomó como «{v.Descripcion ?? codigo}» con ayuda de la IA (confianza {v.Confianza:0.##})."));
                return codigo;
            }
            motivos.Add(new("revisar", codigoSinResolver, nombreCampo, mensaje.Replace("{texto}", texto)));
            return anularSiNoResuelve ? null : texto;
        }

        var vehiculo = Valor(clsNormalizarValoresQueryHandler.CampoVehiculo, "tipoVehiculo", l.TipoVehiculo, "VEHICULO_SIN_RESOLVER",
            "«{texto}» no está en el catálogo de vehículos; al capturar quedará en cuarentena hasta que se le asigne un vehículo.");
        var carroceria = Valor(clsNormalizarValoresQueryHandler.CampoCarroceria, "carroceria", l.Carroceria, "CARROCERIA_SIN_RESOLVER",
            "«{texto}» no es una carrocería del catálogo.");
        // Un texto de línea de negocio que no sea una de las seis hace fallar la captura entera: se deja vacío y se avisa.
        var lineaNegocio = Valor(clsNormalizarValoresQueryHandler.CampoLineaNegocio, "lineaNegocio", l.LineaNegocio, "LINEA_NEGOCIO_SIN_RESOLVER",
            "«{texto}» no corresponde a una línea de negocio de NEXO; se dejó vacía.", anularSiNoResuelve: true);

        var (origen, origenId) = Ciudad("origen", l.Origen, normalizadas, motivos);
        var (destino, destinoId) = Ciudad("destino", l.Destino, normalizadas, motivos);
        var devolucion = CiudadSinId("ciudadDevolucionContenedor", l.CiudadDevolucionContenedor, normalizadas, motivos);
        var levante = CiudadSinId("ciudadLevanteContenedor", l.CiudadLevanteContenedor, normalizadas, motivos);

        var linea = new clsLineaParaCapturaDto(
            origen ?? string.Empty, destino ?? string.Empty, origenId, destinoId, vehiculo, carroceria, l.Tipologia, lineaNegocio, l.ClaseViaje,
            l.ClaseContenedor, l.Exclusivo, l.Consolidado, l.RetornaContenedor, devolucion, l.LevanteContenedorDiferente, levante, l.HorasCargue,
            l.HorasDescargue, l.Peso, l.ValorMercancia, l.Posiciones, l.Referencia, l.Deadline);

        var estado = motivos.Any(m => m.Gravedad == "revisar") ? Revisar : Listo;
        return new clsLineaDeImportacionDto(t.Datos.Nombre, FilaDeOrigen(t.Datos, l.Fila), estado, motivos, linea);
    }

    private static (string? Texto, int? MunicipioId) Ciudad(
        string campo, string? texto, Dictionary<(string Campo, string Texto), clsValorNormalizadoDto> normalizadas, List<clsMotivoDeFilaDto> motivos)
    {
        if (string.IsNullOrWhiteSpace(texto)) return (texto, null);
        normalizadas.TryGetValue((clsNormalizarValoresQueryHandler.CampoCiudad, texto), out var v);
        if (v is { Estado: clsNormalizarValoresQueryHandler.Resuelto, MunicipioId: { } id })
        {
            if (v.Origen == "ia")
                motivos.Add(new(v.Confianza < ConfianzaSinRevision ? "revisar" : "info", "RESUELTO_POR_IA", campo,
                    $"«{texto}» se tomó como «{v.Descripcion}» con ayuda de la IA (confianza {v.Confianza:0.##})."));
            return (texto, id);
        }
        if (v is { Estado: clsNormalizarValoresQueryHandler.Ambiguo })
            motivos.Add(new("revisar", "CIUDAD_AMBIGUA", campo, $"«{texto}» puede ser varios municipios; elige uno.", v.Candidatos));
        else
            motivos.Add(new("revisar", "CIUDAD_SIN_RESOLVER", campo, $"«{texto}» no se encontró en el catálogo de municipios; se enviará como texto."));
        return (texto, null);
    }

    /// <summary>Las ciudades de contenedor no tienen id en la captura: solo se avisa si no se encontraron.</summary>
    private static string? CiudadSinId(
        string campo, string? texto, Dictionary<(string Campo, string Texto), clsValorNormalizadoDto> normalizadas, List<clsMotivoDeFilaDto> motivos) =>
        Ciudad(campo, texto, normalizadas, motivos).Texto;

    // ---------------------------------------------------------------- guardar el formato

    private async Task<bool?> GuardarAsync(
        clsImportarArchivoCommand command, MemoryStream archivo, Pasada pasada, Guid? clienteId, Medidas medidas, List<string> avisos, CancellationToken ct)
    {
        var buenas = pasada.Tablas.Where(t => t.Resultado is { Lineas.Count: > 0 }).ToList();
        if (buenas.Count == 0)
        {
            avisos.Add("El formato no se guardó: la importación no dio ninguna fila válida.");
            return false;
        }
        if (clienteId is null && string.IsNullOrWhiteSpace(command.ClienteNit))
        {
            avisos.Add("El formato no se guardó: indica el cliente (clienteId o clienteNit).");
            return false;
        }

        var reloj = Stopwatch.StartNew();
        try
        {
            if (pasada.Lectura.OrigenReceta != "guardada")
            {
                archivo.Position = 0;
                await guardarReceta.Handle(new clsGuardarRecetaLecturaCommand(
                    archivo, clienteId, command.ClienteNit, null, pasada.Lectura.Receta.ASerializado(), clsTexto.Limpiar(command.Instrucciones)), ct);
            }

            foreach (var t in buenas.Where(t => t.OrigenMapeo != "plantilla"))
                await guardarPlantilla.Handle(new clsGuardarPlantillaMapeoCommand(
                    clienteId, null, t.Datos.Encabezados.Cast<string?>().ToList(), t.Aplicadas, command.ClienteNit), ct);
            return true;
        }
        catch (clsValidationFailedException ex)
        {
            avisos.Add($"El formato no se guardó: {ex.Message}");
            return false;
        }
        finally
        {
            medidas.GuardadoMs += reloj.ElapsedMilliseconds;
        }
    }
}

public static class clsImportacionArchivosDependencyInjection
{
    public static IServiceCollection AddImportacionArchivosUseCases(this IServiceCollection services) => services
        .AddScoped<ICommandHandler<clsImportarArchivoCommand, clsImportacionDto>, clsImportarArchivoCommandHandler>();
}
