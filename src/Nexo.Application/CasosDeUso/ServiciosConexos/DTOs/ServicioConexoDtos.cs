using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.CasosDeUso.ServiciosConexos.DTOs;

/// <summary>Las dimensiones que no aplican a este servicio vienen en <see cref="clsServicioConexo.NoAplica"/>.</summary>
public record clsServicioConexoDto(
    Guid Id, string CodigoServicio, string TipoServicio,
    string Origen, string Destino, string Puerto, string Ruta, string TipoMaquina,
    decimal CostoUnitario, string Unidad, DateOnly Vigencia, string Categoria, bool Activo, decimal? PrecioVenta = null,
    /// <summary>Id de <c>tbl_municipios</c> del origen y del destino del servicio; null en el precinto y en los que aún no lo tienen.</summary>
    int? OrigenMunicipioId = null, int? DestinoMunicipioId = null,
    /// <summary>Zonas SAP (<c>ZTC_...</c>) que cubre el servicio de región en cada extremo; vacías si el servicio no tiene. Un extremo con zonas no lleva municipio.</summary>
    IReadOnlyList<string>? OrigenZonas = null, IReadOnlyList<string>? DestinoZonas = null);

/// <summary>Página del catálogo de servicios: los ítems de la página y el total que cumple el filtro.</summary>
public record clsPaginaServiciosDto(IReadOnlyList<clsServicioConexoDto> Items, int Total);

/// <summary>
/// Resultado de una carga masiva desde Excel. <see cref="Actualizadas"/> distingue el upsert de una creación nueva;
/// <see cref="Duplicadas"/> cuenta solo las 6-dimensiones repetidas DENTRO del archivo; <see cref="Errores"/> trae el detalle
/// por fila inválida (máx. 20) y una fila inválida nunca descarta el archivo.
/// </summary>
public record clsImportarServiciosResultDto(
    int Filas, int Creadas, int Actualizadas, int Duplicadas, int Invalidas, IReadOnlyList<string> Errores);

/// <summary>Una fila ya verificada por el front para <c>POST api/servicios-conexos/lote</c>, con los ids de municipio que escogió la persona.</summary>
public record clsServicioEnLoteDto(
    string? CodigoServicio, string? TipoServicio, string? Origen, string? Destino, string? Puerto, string? Ruta, string? TipoMaquina,
    decimal? CostoUnitario, decimal? PrecioVenta, string? Unidad, DateOnly? Vigencia, string? Categoria, bool? Activo,
    int? OrigenMunicipioId, int? DestinoMunicipioId,
    IReadOnlyList<string>? OrigenZonas = null, IReadOnlyList<string>? DestinoZonas = null);

/// <param name="Fila">La posición de la fila en el arreglo enviado, desde 1.</param>
public record clsServicioOmitidoDto(int Fila, string Motivo);

/// <summary>Resultado de un lote: se crean las válidas y las demás se reportan con su motivo.</summary>
public record clsLoteServiciosResultDto(int Creadas, IReadOnlyList<clsServicioOmitidoDto> Omitidas);

/// <summary>Archivo generado (export de catálogo o plantilla por tipo) listo para descargar.</summary>
public record clsArchivoDto(byte[] Contenido, string NombreArchivo, string ContentType);
