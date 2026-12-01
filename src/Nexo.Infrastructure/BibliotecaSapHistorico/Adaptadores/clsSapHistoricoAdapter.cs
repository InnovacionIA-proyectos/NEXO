using Nexo.Application.CasosDeUso.AjustesVigenciaPlaza.Interfaces;
using Nexo.Application.CasosDeUso.Biblioteca;
using Nexo.Application.CasosDeUso.BibliotecaSapHistorico.DTOs;
using Nexo.Application.CasosDeUso.BibliotecaSapHistorico.Interfaces;
using Nexo.Domain.Common;
using Nexo.Domain.Enums;
using Nexo.Infrastructure.External;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Nexo.Infrastructure.BibliotecaSapHistorico.Adaptadores;

/// <summary>Consulta de solo lectura a las tarifas SAP TM: el histórico sale de tblSAPTarifasLog y las de plaza de tblSAPTarifas,
/// por vigencia descendente y con catálogos/filtros cacheados. El ajuste local de vigencia viene de IAjustesVigenciaPlazaRepository.MapaAsync.</summary>
public sealed class clsSapHistoricoAdapter(
    clsDbSolucionesTiDbContext db, IMemoryCache cache, IAjustesVigenciaPlazaRepository ajustes) : ISapHistoricoPort
{
    private const int MaxTop = 200;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(15);
    private static readonly IReadOnlyDictionary<int, DateTime> SinAjustes = new Dictionary<int, DateTime>();

    public Task<clsSapHistoricoResultDto> BuscarAsync(
        string? q, int? lineaNegocio, string? tipoVehiculo, string? tipoCarroseria, int? claseViaje,
        int top, int page = 1, IReadOnlyList<string>? origenes = null, IReadOnlyList<string>? destinos = null, CancellationToken ct = default)
        // El histórico se identifica por Id de log (no de tarifa de plaza): sin ajustes.
        => BuscarCoreAsync(db.TarifasLogSap, SinAjustes, q, lineaNegocio, tipoVehiculo, tipoCarroseria, claseViaje, top, ct, page, origenes, destinos);

    public async Task<clsSapHistoricoResultDto> BuscarPlazaAsync(
        string? q, int? lineaNegocio, string? tipoVehiculo, string? tipoCarroseria, int? claseViaje,
        int top, int page = 1, IReadOnlyList<string>? origenes = null, IReadOnlyList<string>? destinos = null, CancellationToken ct = default)
    {
        var mapaAjustes = await ajustes.MapaAsync(ct);
        return await BuscarCoreAsync(db.TarifasPlazaSap, mapaAjustes, q, lineaNegocio, tipoVehiculo, tipoCarroseria, claseViaje, top, ct, page, origenes, destinos);
    }

    public Task<clsSapHistoricoFiltrosDto> FiltrosAsync(CancellationToken ct = default)
        => FiltrosCoreAsync(db.TarifasLogSap, "saplog:filtros", ct);

    public Task<clsSapHistoricoFiltrosDto> FiltrosPlazaAsync(CancellationToken ct = default)
        => FiltrosCoreAsync(db.TarifasPlazaSap, "sapplaza:filtros", ct);

    private async Task<clsSapHistoricoResultDto> BuscarCoreAsync<T>(
        IQueryable<T> origen, IReadOnlyDictionary<int, DateTime> ajustesVigencia,
        string? q, int? lineaNegocio, string? tipoVehiculo, string? tipoCarroseria, int? claseViaje,
        int top, CancellationToken ct, int page = 1, IReadOnlyList<string>? origenes = null, IReadOnlyList<string>? destinos = null) where T : clsSapTarifaBase
    {
        top = Math.Clamp(top, 1, MaxTop);
        page = Math.Max(1, page);

        var query = origen.AsQueryable();

        if (!string.IsNullOrWhiteSpace(q))
        {
            // El filtro de texto opera sobre las columnas comunes (el log no tiene detalles).
            var term = q.Trim();
            query = query.Where(t => t.Origen.Contains(term) || t.Destino.Contains(term));
        }
        query = FiltrarPorRuta(query, origenes, destinos);
        if (lineaNegocio.HasValue)
            query = query.Where(t => t.LineaNegocio == lineaNegocio.Value);
        if (!string.IsNullOrWhiteSpace(tipoVehiculo))
            query = query.Where(t => t.TipoVehiculo == tipoVehiculo.Trim());
        if (!string.IsNullOrWhiteSpace(tipoCarroseria))
            query = query.Where(t => t.TipoCarroseria == tipoCarroseria.Trim());
        if (claseViaje.HasValue)
            query = query.Where(t => t.ClaseViaje == claseViaje.Value);

        var total = await query.CountAsync(ct);
        var filas = await query
            // Orden estable: con empates en Vigencia y FechaCreacion el motor podía repetir o saltarse filas entre páginas; el Id desempata.
            .OrderByDescending(t => t.Vigencia).ThenByDescending(t => t.FechaCreacion).ThenByDescending(t => t.Id)
            .Skip((page - 1) * top)
            .Take(top)
            .ToListAsync(ct);

        var nombres = await NombresDaneAsync(ct);
        var catalogos = await CatalogosAsync(ct);
        var items = filas.Select(t =>
        {
            // Detalles, flags y fecha de modificación solo existen en la tabla de plaza.
            var plaza = t as clsSapTarifaPlaza;
            return new clsSapTarifaHistoricoItemDto(
                t.Id,
                t.LineaNegocio, catalogos.Lineas.GetValueOrDefault(t.LineaNegocio),
                t.Origen, nombres.GetValueOrDefault(t.Origen),
                t.Destino, nombres.GetValueOrDefault(t.Destino),
                ParseValor(t.Valor), t.Valor, t.Vigencia,
                t.ClaseContenedor, Limpiar(t.TamanoContenedor), t.RangoPesoInf, t.RangoPesoSup,
                Limpiar(t.TipoVehiculo), NombreVehiculo(catalogos, t.TipoVehiculo),
                Limpiar(t.TipoCarroseria), Limpiar(t.TipoCarroseria) == null ? null : catalogos.Carrocerias.GetValueOrDefault(t.TipoCarroseria.Trim()),
                Limpiar(t.PesoLimite),
                t.ClaseViaje, catalogos.ClasesViaje.GetValueOrDefault(t.ClaseViaje),
                t.Devolucion, plaza?.Consolidado, plaza?.Exclusivo,
                Limpiar(plaza?.DetallesTarifa), t.FechaCreacion, plaza?.FechaModificacion ?? t.FechaCreacion,
                ajustesVigencia.TryGetValue(t.Id, out var vaj) ? vaj : null,
                clsFiltroDeRuta.EsDeZona(t.Origen, t.Destino));
        }).ToList();

        return new clsSapHistoricoResultDto(total, items);
    }

    /// <summary>
    /// El origen (y el destino) de la tarifa tiene que ser EXACTAMENTE uno de los códigos SAP del municipio escogido, nunca «contiene»: «Iza» está dentro de «Manizales».
    /// Una lista vacía (el municipio no tiene código SAP) no trae nada.
    /// </summary>
    public static IQueryable<T> FiltrarPorRuta<T>(IQueryable<T> query, IReadOnlyList<string>? origenes, IReadOnlyList<string>? destinos) where T : clsSapTarifaBase
    {
        if (origenes is not null)
        {
            var codigos = origenes.ToList();
            query = query.Where(t => codigos.Contains(t.Origen));
        }
        if (destinos is not null)
        {
            var codigos = destinos.ToList();
            query = query.Where(t => codigos.Contains(t.Destino));
        }
        return query;
    }

    private async Task<clsSapHistoricoFiltrosDto> FiltrosCoreAsync<T>(
        IQueryable<T> origen, string cacheKey, CancellationToken ct) where T : clsSapTarifaBase
    {
        var filtros = await cache.GetOrCreateAsync(cacheKey, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = CacheTtl;
            var catalogos = await CatalogosAsync(ct);

            // Solo los valores realmente usados en la tabla (~10-25 K filas: barato).
            var lineas = await origen.Select(t => t.LineaNegocio).Distinct().OrderBy(x => x).ToListAsync(ct);
            var vehiculos = await origen.Select(t => t.TipoVehiculo).Distinct().ToListAsync(ct);
            var carrocerias = await origen.Select(t => t.TipoCarroseria).Distinct().ToListAsync(ct);
            var clasesViaje = await origen.Select(t => t.ClaseViaje).Distinct().OrderBy(x => x).ToListAsync(ct);

            return new clsSapHistoricoFiltrosDto(
                lineas.Select(id => new clsOpcionFiltroDto(id.ToString(), catalogos.Lineas.GetValueOrDefault(id) ?? $"Línea {id}")).ToList(),
                vehiculos.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v.Trim()).Distinct()
                    .Select(v => new clsOpcionFiltroDto(v, NombreVehiculo(catalogos, v) ?? $"Vehículo {v}"))
                    .OrderBy(o => o.Etiqueta).ToList(),
                carrocerias.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct()
                    .Select(c => new clsOpcionFiltroDto(c, catalogos.Carrocerias.GetValueOrDefault(c) ?? $"Carrocería {c}"))
                    .OrderBy(o => o.Etiqueta).ToList(),
                clasesViaje.Select(id => new clsOpcionFiltroDto(id.ToString(), catalogos.ClasesViaje.GetValueOrDefault(id) ?? $"Clase {id}")).ToList());
        });
        return filtros!;
    }

    /// <summary>Catálogo DANE como diccionario código → nombre; estable, cacheado 1 hora.</summary>
    private async Task<Dictionary<string, string>> NombresDaneAsync(CancellationToken ct)
    {
        var dict = await cache.GetOrCreateAsync("saphist:dane", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            var centros = await db.CentrosPobladosDane
                .Select(d => new { d.CodigoCentroPoblado, d.NombreMostrar, d.NombreCentroPoblado, d.NombreDepartamento })
                .ToListAsync(ct);

            var map = new Dictionary<string, string>(centros.Count);
            foreach (var c in centros)
            {
                // NOMBREMOSTRAR viene vacío en parte del catálogo: se compone un nombre legible.
                var nombre = !string.IsNullOrWhiteSpace(c.NombreMostrar)
                    ? c.NombreMostrar.Trim()
                    : $"{c.NombreCentroPoblado.Trim()} ({c.NombreDepartamento.Trim()})";
                map.TryAdd(c.CodigoCentroPoblado.Trim(), nombre);
            }
            return map;
        });
        return dict!;
    }

    /// <summary>Catálogos SAP en memoria (cache 1 hora). LINEANEGOCIO y TIPOVEHICULO referencian el ID del catálogo; TIPOCARROSERIA el CODIGO.</summary>
    private async Task<clsCatalogosSap> CatalogosAsync(CancellationToken ct)
    {
        var cat = await cache.GetOrCreateAsync("saphist:catalogos", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            var lineas = await db.LineasNegocio.ToDictionaryAsync(l => l.Id, l => l.Descripcion.Trim(), ct);
            var vehiculos = await db.TiposVehiculo.ToDictionaryAsync(v => v.Id, v => $"{v.Codigo.Trim()} · {v.Descripcion.Trim()}", ct);
            var carrocerias = new Dictionary<string, string>();
            foreach (var c in await db.TiposCarroseria.ToListAsync(ct))
                carrocerias.TryAdd(c.Codigo.Trim(), c.Descripcion.Trim());
            var clasesViaje = await db.ClasesViaje.ToDictionaryAsync(c => c.Id, c => c.Descripcion.Trim(), ct);
            return new clsCatalogosSap(lineas, vehiculos, carrocerias, clasesViaje);
        });
        return cat!;
    }

    /// <summary>TIPOVEHICULO llega como texto ("1", "6", "") y referencia el ID del catálogo.</summary>
    private static string? NombreVehiculo(clsCatalogosSap catalogos, string? tipoVehiculo) =>
        int.TryParse(tipoVehiculo, out var id) ? catalogos.Vehiculos.GetValueOrDefault(id) : null;

    private sealed record clsCatalogosSap(
        Dictionary<int, string> Lineas,
        Dictionary<int, string> Vehiculos,
        Dictionary<string, string> Carrocerias,
        Dictionary<int, string> ClasesViaje);

    private static decimal? ParseValor(string valor) => clsImporteParser.Parse(valor);

    /// <summary>SAP envía cadenas vacías en vez de null en varios campos.</summary>
    private static string? Limpiar(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
