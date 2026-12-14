using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Common;
using Nexo.Domain.Enums;
using Nexo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Nexo.Infrastructure.Solicitudes.Repositorios;

public sealed class clsEfTarifasCosteoRepository(clsNexoDbContext db, IPropuestaTarifaPort propuestas) : ITarifasCosteoPort
{
    /// <summary>Lee el piso de DWSice (solo trae el período actual): se usa solo si es el del mes y año actuales, sin mes de gracia;
    /// si no, devuelve null y <see cref="MotivoSicetacNoUsadoAsync"/> dice por qué.</summary>
    public async Task<clsPisoSicetacDto?> PisoVigenteAsync(
        string origen, string destino, string? vehiculo, TipologiaCarga? tipologia,
        string? carroceria, string? origenDane, string? destinoDane, CancellationToken ct)
    {
        var piso = await propuestas.PisoSicetacVigenteAsync(origen, destino, vehiculo, tipologia, carroceria, ct, origenDane, destinoDane);

        return piso is null ? null : new clsPisoSicetacDto(
            Guid.Empty, piso.ValorPiso, piso.ValorHora, piso.HorasPactadas, piso.Periodo,
            "vigente", piso.Configuracion, piso.TipoCarga, piso.UnidadTransporte, piso.CondicionCarga);
    }

    public Task<string?> MotivoSicetacNoUsadoAsync(CancellationToken ct) => propuestas.MotivoSicetacNoUsadoAsync(ct);

    /// <summary>Tamaño de cada IN (...) de rutas: por debajo del tope de parámetros de SQL Server.</summary>
    private const int RutasPorConsulta = 500;

    public async Task<IReadOnlyDictionary<(Guid RutaId, TipologiaCarga? Tipologia), IReadOnlyList<clsHistoricaSugeridaDto>>> HistoricasSugeridasAsync(
        IReadOnlyCollection<(Guid RutaId, TipologiaCarga? Tipologia)> claves, DateTimeOffset ahora, int top, CancellationToken ct)
    {
        var resultado = claves.Distinct().ToDictionary(c => c, _ => (IReadOnlyList<clsHistoricaSugeridaDto>)[]);

        // Una consulta por tipología (son pocas) y por tanda de rutas, en vez de una por línea: las filas con menos de `top` más recientes en su misma
        // ruta. Con fechas empatadas pueden venir de más; abajo se ordena y se recorta a `top`.
        foreach (var porTipologia in claves.Distinct().GroupBy(c => c.Tipologia))
        {
            var tipologia = porTipologia.Key;
            foreach (var tanda in porTipologia.Select(c => c.RutaId).Distinct().Chunk(RutasPorConsulta))
            {
                var hist = await db.TarifasHistoricas.AsNoTracking()
                    .Where(h => h.RutaId != null && tanda.Contains(h.RutaId.Value) && (h.Tipologia == tipologia || h.Tipologia == null))
                    .Where(h => db.TarifasHistoricas.Count(x =>
                        x.RutaId == h.RutaId && (x.Tipologia == tipologia || x.Tipologia == null) && x.Fecha > h.Fecha) < top)
                    .ToListAsync(ct);

                foreach (var g in hist.GroupBy(h => h.RutaId!.Value))
                    resultado[(g.Key, tipologia)] = g.OrderByDescending(h => h.Fecha).Take(top)
                        .Select(h => new clsHistoricaSugeridaDto(h.Id, h.Valor, h.Fecha, h.Tipologia, VigenciaHistorica(h.Fecha, ahora))).ToList();
            }
        }
        return resultado;
    }

    /// <summary>Vigencia de una tarifa histórica como referencia: máximo 1 semana; los últimos 2 días se marcan "por vencer".</summary>
    internal static string VigenciaHistorica(DateOnly fecha, DateTimeOffset ahora)
    {
        var dias = clsFechaColombia.Hoy(ahora).DayNumber - fecha.DayNumber;
        return dias <= 5 ? "vigente" : dias <= 7 ? "por_vencer" : "vencida";
    }
}
