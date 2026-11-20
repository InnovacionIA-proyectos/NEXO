using Nexo.Application.CasosDeUso.LecturaExcel;
using Nexo.Application.CasosDeUso.LecturaExcel.DTOs;
using Nexo.Application.CasosDeUso.MapeoExcel.DTOs;
using Nexo.Application.CasosDeUso.MapeoExcel.Normalizacion;
using Nexo.Application.CasosDeUso.Solicitudes.DTOs;

namespace Nexo.Application.CasosDeUso.ImportacionArchivos.DTOs;

/// <summary>Estados de una fila importada.</summary>
public static class clsEstadosDeImportacion
{
    /// <summary>Todo se resolvió: se puede capturar tal cual.</summary>
    public const string Listo = "listo";

    /// <summary>Se puede capturar, pero algo no se resolvió o lo resolvió la IA con poca seguridad: una persona debería mirarlo.</summary>
    public const string Revisar = "revisar";

    /// <summary>No se puede capturar: la fila no se entendió (ver <c>motivos</c>).</summary>
    public const string Error = "error";
}

/// <param name="Gravedad"><c>error</c> (la fila no entra), <c>revisar</c> (entra, pero conviene mirarla) o <c>info</c> (resuelto con ayuda de la IA o un diccionario; no pide acción).</param>
/// <param name="Candidatos">Solo <c>CIUDAD_AMBIGUA</c>: los municipios posibles.</param>
public sealed record clsMotivoDeFilaDto(
    string Gravedad, string Codigo, string? Campo, string Mensaje, IReadOnlyList<clsCandidatoCiudadDto>? Candidatos = null);

/// <summary>Una fila del archivo con lo que se entendió de ella y de dónde sale.</summary>
/// <param name="Hoja">La hoja del Excel (o <c>PDF</c>); con hojas unidas, <c>Todas las hojas</c>.</param>
/// <param name="Fila">El número de fila en esa hoja (la línea del PDF); 0 si no se conoce.</param>
/// <param name="Linea">La línea lista para <c>POST /api/captura-solicitudes</c>; null cuando el estado es <c>error</c>.</param>
public sealed record clsLineaDeImportacionDto(
    string Hoja, int Fila, string Estado, IReadOnlyList<clsMotivoDeFilaDto> Motivos, clsLineaParaCapturaDto? Linea);

/// <summary>Cuerpo de una línea de <c>POST /api/captura-solicitudes</c>, con los valores ya normalizados y los ids de municipio cuando se resolvieron.</summary>
public sealed record clsLineaParaCapturaDto(
    string Origen, string Destino, int? OrigenMunicipioId, int? DestinoMunicipioId, string? TipoVehiculo, string? Carroceria, string? Tipologia,
    string? LineaNegocio, string? ClaseViaje, string? ClaseContenedor, bool? Exclusivo, bool? Consolidado, bool? RetornaContenedor,
    string? CiudadDevolucionContenedor, bool? LevanteContenedorDiferente, string? CiudadLevanteContenedor, decimal? HorasCargue,
    decimal? HorasDescargue, decimal? Peso, decimal? ValorMercancia, IReadOnlyList<clsPosicionCargaDto>? Posiciones, string? Referencia,
    DateTimeOffset? Deadline);

/// <param name="OrigenMapeo"><c>enviado</c> (el de la persona), <c>plantilla</c>, <c>diccionario</c>, <c>ia</c> o <c>ninguno</c> (no se pudo armar).</param>
/// <param name="Error">Por qué no se pudo importar esta tabla (<c>CAMPO_REQUERIDO</c>…); las demás tablas siguen.</param>
public sealed record clsTablaImportadaDto(
    string Hoja, int FilaEncabezado, int TotalFilas, string OrigenMapeo, Guid? PlantillaId,
    IReadOnlyList<clsColumnaMapeadaDto> Columnas, IReadOnlyList<string> Dudas, string? Error, string? MensajeDeError,
    IReadOnlyList<clsLineaDeImportacionDto> Filas);

public sealed record clsTotalesDeImportacionDto(
    int FilasLeidas, int Listas, int PorRevisar, int ConError, int Vacias, int ErroresOmitidos);

/// <summary>Hasta dónde subió la importación en la escalera de costo (de la más barata a la más cara).</summary>
public static class clsEscaleraDeImportacion
{
    /// <summary>Formato guardado, plantilla, diccionario y reglas: ninguna llamada a la IA para leer ni mapear.</summary>
    public const string SinIa = "sin_ia";

    /// <summary>La lectura sin IA bastó para ubicar las tablas, pero el mapeo de columnas se pidió a la IA.</summary>
    public const string IaEnMapeo = "ia_en_mapeo";

    /// <summary>La IA entendió la estructura del archivo (receta) y mapeó las columnas.</summary>
    public const string IaEnRecetaYMapeo = "ia_en_receta_y_mapeo";

    /// <summary>La persona dio instrucciones: se consultó a la IA desde el principio.</summary>
    public const string IaDirecta = "ia_directa";
}

/// <summary>
/// Cuánto tardó cada parte, en milisegundos, y cuántas llamadas a la IA hizo (para saber dónde se va el tiempo).
/// <c>LlamadasIa</c> cuenta los pasos en los que la IA participó (receta, mapeo, normalización); un paso puede reintentar una vez.
/// <c>Escalera</c> dice hasta dónde hubo que subir: <c>sin_ia</c>, <c>ia_en_mapeo</c>, <c>ia_en_receta_y_mapeo</c> o <c>ia_directa</c>.
/// </summary>
public sealed record clsTiemposDeImportacionDto(
    long TotalMs, long LecturaMs, long MapeoMs, long AplicacionMs, long NormalizacionMs, long GuardadoMs, int LlamadasIa, string Escalera);

/// <param name="Formato"><c>excel</c> o <c>pdf</c>.</param>
/// <param name="FormatoGuardado">True si el formato (receta y mapeos) quedó guardado para el cliente; null si no se pidió guardarlo.</param>
/// <param name="Lectura">Cómo se leyó el archivo: la receta usada (reenviable en <c>receta</c> para repetir o ajustar la lectura) y de dónde salió.</param>
public sealed record clsImportacionDto(
    string Archivo, string Formato, Guid? ClienteId, clsLecturaDeImportacionDto Lectura, IReadOnlyList<clsTablaImportadaDto> Tablas,
    clsTotalesDeImportacionDto Totales, IReadOnlyList<string> Avisos, clsTiemposDeImportacionDto Tiempos, bool? FormatoGuardado);

public sealed record clsLecturaDeImportacionDto(
    string OrigenReceta, double? Similitud, Guid? RecetaGuardadaId, bool IaUsada, string? MotivoSinIa, clsRecetaLectura Receta,
    string? Resumen, IReadOnlyList<string> Dudas, clsCambiosDeFormatoDto? Cambios);
