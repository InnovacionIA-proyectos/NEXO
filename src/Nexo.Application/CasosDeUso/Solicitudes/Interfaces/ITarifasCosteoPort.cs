using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Domain.Enums;

namespace Nexo.Application.CasosDeUso.Solicitudes.Interfaces;

/// <summary>Lectura del piso SICE-TAC y las tarifas históricas (locales, importadas) para el costeo por línea.</summary>
public interface ITarifasCosteoPort
{
    /// <summary>
    /// Piso SICE-TAC vigente. Con <paramref name="origenDane"/>/<paramref name="destinoDane"/> (los municipios de la ruta) se busca por código exacto;
    /// sin ellos se resuelven por el nombre. Debe admitir llamadas concurrentes: el costeo consulta varias claves a la vez.
    /// </summary>
    Task<clsPisoSicetacDto?> PisoVigenteAsync(
        string origen, string destino, string? vehiculo, TipologiaCarga? tipologia,
        string? carroceria, string? origenDane, string? destinoDane, CancellationToken ct);

    /// <summary>
    /// Las últimas <paramref name="top"/> tarifas históricas de cada ruta con la tipología pedida (o sin tipología), de la más reciente a la más antigua, para
    /// todas las claves en un solo viaje a la base. Toda clave pedida está en el resultado, con lista vacía si no tiene históricas.
    /// </summary>
    Task<IReadOnlyDictionary<(Guid RutaId, TipologiaCarga? Tipologia), IReadOnlyList<clsHistoricaSugeridaDto>>> HistoricasSugeridasAsync(
        IReadOnlyCollection<(Guid RutaId, TipologiaCarga? Tipologia)> claves, DateTimeOffset ahora, int top, CancellationToken ct);

    /// <summary>Motivo por el que el piso SICE-TAC NO se usa (el período cargado más reciente no es el del mes actual); null si se usa con normalidad.</summary>
    Task<string?> MotivoSicetacNoUsadoAsync(CancellationToken ct);
}
