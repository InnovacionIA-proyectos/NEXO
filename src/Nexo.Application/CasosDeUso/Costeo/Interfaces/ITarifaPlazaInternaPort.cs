using Nexo.Application.Common.Dtos;

namespace Nexo.Application.CasosDeUso.Costeo.Interfaces;

/// <summary>
/// Consulta de tarifa de plaza/histórico contra las tablas propias de NEXO. Si la ruta trae municipio Id se usan directo;
/// solo si son null se resuelve por nombre contenido en Origen/Destino (siempre obligatorios, también para el Detalle).
/// LineaNegocio/ClaseViaje viajan ya resueltos al NOMBRE del catálogo externo, nunca a un Id.
/// </summary>
public sealed record clsConsultaTarifaPlazaInterna(
    string Origen, string Destino, string? LineaNegocio, string? ClaseViaje, string? ClaseContenedor,
    string? TipoVehiculo, decimal? Peso, int? OrigenMunicipioId = null, int? DestinoMunicipioId = null,
    bool ClaseContenedorEstricta = false,
    /// <summary>Carrocería de la línea (la suya o la de su vehículo). Es un filtro estricto: una tarifa con carrocería solo aplica a líneas con esa carrocería; una sin carrocería aplica a cualquiera.</summary>
    string? Carroceria = null);

/// <summary>
/// Vigencia es la fecha HASTA la que vale la tarifa, como en SAP: el día del vencimiento todavía cuenta (hora de Colombia).
/// <paramref name="Vencida"/> es la tarifa de referencia con la vigencia pasada y solo viene si no hay una vigente.
/// </summary>
public sealed record clsResultadoPlazaInterna(clsCandidatoTarifaDto? Vigente, clsCandidatoTarifaDto? Vencida);

public interface ITarifaPlazaInternaPort
{
    Task<clsResultadoPlazaInterna> BuscarAsync(clsConsultaTarifaPlazaInterna consulta, CancellationToken ct = default);
}

/// <summary>
/// Mismo matching contra <c>tbl_tarifas_plaza_historico</c>: ventana de 3 meses por <c>ReemplazadoAt</c>, deduplicado
/// al último registro por <c>TarifaPlazaId</c>; no separa vigente/vencida.
/// </summary>
public interface IHistoricoPlazaInternoPort
{
    Task<clsCandidatoTarifaDto?> BuscarAsync(clsConsultaTarifaPlazaInterna consulta, CancellationToken ct = default);
}
