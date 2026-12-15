using Nexo.Application.CasosDeUso.Biblioteca.DTOs;
using Nexo.Application.CasosDeUso.Biblioteca.Interfaces;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Enums;
using Nexo.Infrastructure.External;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Nexo.Infrastructure.Biblioteca.Adaptadores;

/// <summary>
/// Consulta de solo lectura a la matriz SICE-TAC del Data Warehouse (DWSice.dbo.tblRutasSicetac). Sin periodo explícito usa el más reciente.
/// </summary>
public sealed class clsBibliotecaSicetacAdapter(clsDwSiceDbContext dw, IMemoryCache cache) : IBibliotecaSicetacPort
{
    private const int MaxTop = 200;
    private const int MaxPeriodos = 12;
    // Los periodos y los valores de los filtros cambian una vez al mes, por eso el TTL largo.
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);
    // La matriz se recarga una vez al mes: repetir la misma búsqueda no necesita volver al DW cada vez.
    private static readonly TimeSpan CacheBusquedaTtl = TimeSpan.FromMinutes(15);

    /// <summary>Clave de caché de una búsqueda: un record y no un texto concatenado, para que un valor con el separador dentro no se confunda con otro filtro.</summary>
    private sealed record ClaveBusqueda(
        int Periodo, string? Configuracion, string? TipoCarga, string? UnidadTransporte, string? CondicionCarga,
        string? ViaEstandar, string? OrigenDane, string? DestinoDane, int Top, int Page);

    private static string? Limpio(string? valor) => string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    public async Task<clsMatrizSicetacResultDto> BuscarAsync(
        string? q, int? periodo, string? configuracion, string? tipoCarga, string? unidadTransporte,
        string? condicionCarga, string? viaEstandar, int top, int page = 1, string? origenDane = null, string? destinoDane = null,
        CancellationToken ct = default)
    {
        top = Math.Clamp(top, 1, MaxTop);
        page = Math.Max(1, page);
        var periodoEfectivo = periodo ?? await PeriodoMasRecienteAsync(ct);

        // El texto libre (LIKE '%q%') es la dimensión que no se acota: no se guarda para no llenar la memoria con búsquedas que no se repiten.
        // El resto de los filtros salen de listas cortas (periodo, configuración, DANE...) y sí se reutilizan.
        if (!string.IsNullOrWhiteSpace(q))
            return await ConsultarAsync(q, periodoEfectivo, configuracion, tipoCarga, unidadTransporte, condicionCarga, viaEstandar, top, page, origenDane, destinoDane, ct);

        var clave = new ClaveBusqueda(periodoEfectivo, Limpio(configuracion), Limpio(tipoCarga), Limpio(unidadTransporte), Limpio(condicionCarga),
            Limpio(viaEstandar), Limpio(origenDane), Limpio(destinoDane), top, page);
        var resultado = await cache.GetOrCreateAsync(clave, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = CacheBusquedaTtl;
            return await ConsultarAsync(q, periodoEfectivo, configuracion, tipoCarga, unidadTransporte, condicionCarga, viaEstandar, top, page, origenDane, destinoDane, ct);
        });
        return resultado!;
    }

    private async Task<clsMatrizSicetacResultDto> ConsultarAsync(
        string? q, int periodoEfectivo, string? configuracion, string? tipoCarga, string? unidadTransporte,
        string? condicionCarga, string? viaEstandar, int top, int page, string? origenDane, string? destinoDane,
        CancellationToken ct)
    {
        var query = dw.RutasSicetac.Where(r => r.Periodo == periodoEfectivo);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(r => r.NombreRuta.Contains(term));
        }
        // Igualdad exacta contra el código de la ciudad: usa el índice y no mezcla rutas que solo se le parecen.
        if (!string.IsNullOrWhiteSpace(origenDane))
            query = query.Where(r => r.Origen == origenDane);
        if (!string.IsNullOrWhiteSpace(destinoDane))
            query = query.Where(r => r.Destino == destinoDane);
        if (!string.IsNullOrWhiteSpace(configuracion))
            query = query.Where(r => r.Configuracion == configuracion.Trim());
        if (!string.IsNullOrWhiteSpace(tipoCarga))
            query = query.Where(r => r.NombreTipoCarga == tipoCarga.Trim());
        if (!string.IsNullOrWhiteSpace(unidadTransporte))
            query = query.Where(r => r.NombreUnidadTransporte == unidadTransporte.Trim());
        if (!string.IsNullOrWhiteSpace(condicionCarga))
            query = query.Where(r => r.CondicionCarga == condicionCarga.Trim());
        if (!string.IsNullOrWhiteSpace(viaEstandar))
            query = query.Where(r => r.ViaEstandar == viaEstandar.Trim());

        // DWSice corre en compatibility level 100 (SQL 2008): no soporta el OFFSET/FETCH que genera Skip().Take().
        // Se usa Take(page*top) (TOP) y el Skip se aplica en memoria; MaxTop acota el costo.
        var candidatos = await query
            // El Id desempata: varias filas de una ruta comparten ruta, configuración y unidad (cambian en tipo de carga o condición), y sin un orden total
            // cada página, que es una consulta aparte, podía devolver esos empates en otro orden y repetir o saltarse filas.
            .OrderBy(r => r.NombreRuta).ThenBy(r => r.Configuracion).ThenBy(r => r.NombreUnidadTransporte).ThenBy(r => r.Id)
            .Take(page * top)
            .Select(r => new clsRutaSicetacItemDto(
                r.Id, r.Periodo, r.NombreRuta, r.Origen, r.Destino,
                r.Configuracion, r.NombreTipoCarga, r.NombreUnidadTransporte, r.CondicionCarga,
                r.Valor, r.ValorHora, r.ValorSiceConHora, r.HorasRecorrido, r.HorasPactadas,
                r.ViaEstandar, r.FechaCreacion, r.FechaModificacion))
            .ToListAsync(ct);
        var items = candidatos.Skip((page - 1) * top).ToList();

        // Si el TOP no se llenó, esas son todas las filas que cumplen los filtros y no hace falta contarlas aparte.
        var total = candidatos.Count < page * top ? candidatos.Count : await query.CountAsync(ct);

        return new clsMatrizSicetacResultDto(periodoEfectivo, total, items);
    }

    public async Task<IReadOnlyList<int>> PeriodosAsync(CancellationToken ct = default)
    {
        var periodos = await cache.GetOrCreateAsync("dwsice:periodos", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = CacheTtl;
            return await PeriodosRecientesAsync(ct);
        });
        return periodos!;
    }

    /// <summary>
    /// Los periodos más recientes, de mayor a menor, con un MAX por periodo (una búsqueda por el índice cada una) en lugar de un DISTINCT que recorre
    /// todas las filas de la tabla.
    /// </summary>
    private async Task<List<int>> PeriodosRecientesAsync(CancellationToken ct)
    {
        var periodos = new List<int>(MaxPeriodos);
        var tope = int.MaxValue;
        while (periodos.Count < MaxPeriodos)
        {
            var limite = tope;
            var siguiente = await dw.RutasSicetac.Where(r => r.Periodo > 0 && r.Periodo < limite).MaxAsync(r => (int?)r.Periodo, ct);
            if (siguiente is null) break;
            periodos.Add(siguiente.Value);
            tope = siguiente.Value;
        }
        return periodos;
    }

    public async Task<clsSicetacFiltrosDto> FiltrosAsync(CancellationToken ct = default)
    {
        var filtros = await cache.GetOrCreateAsync("dwsice:filtros", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = CacheTtl;
            var periodos = await PeriodosAsync(ct);
            var p = periodos.Count > 0 ? periodos[0] : 0;
            var baseQuery = dw.RutasSicetac.Where(r => r.Periodo == p);

            var configuraciones = await baseQuery.Select(r => r.Configuracion).Distinct().OrderBy(x => x).ToListAsync(ct);
            var tiposCarga = await baseQuery.Select(r => r.NombreTipoCarga).Distinct().OrderBy(x => x).ToListAsync(ct);
            var unidades = await baseQuery.Select(r => r.NombreUnidadTransporte).Distinct().OrderBy(x => x).ToListAsync(ct);

            return new clsSicetacFiltrosDto(periodos, configuraciones, tiposCarga, unidades);
        });
        return filtros!;
    }

    private async Task<int> PeriodoMasRecienteAsync(CancellationToken ct)
    {
        var periodos = await PeriodosAsync(ct);
        if (periodos.Count == 0)
            throw new clsServiceUnavailableException("DWSICE_SIN_DATOS", "La matriz SICE-TAC del Data Warehouse no tiene periodos cargados.");
        return periodos[0];
    }
}
