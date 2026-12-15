using Nexo.Application.CasosDeUso.Metricas;
using Nexo.Application.CasosDeUso.Metricas.DTOs;
using Nexo.Application.CasosDeUso.Metricas.Interfaces;
using Nexo.Domain.Common;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;
using Nexo.Infrastructure.Common.Mensajeria.Saga;
using Nexo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Nexo.Infrastructure.Metricas.Adaptadores;

public sealed class clsMetricasAdapter(clsNexoDbContext db) : IMetricasPort
{
    public async Task<clsCumplimientoDto> CumplimientoAsync(DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct)
    {
        // Las 5 tarjetas de la cola cuentan solicitudes CREADAS en el rango; Descartadas no tiene fecha de descarte, se aproxima por la de creación.
        var solicitudes = db.Solicitudes.AsQueryable();
        if (desde is not null) solicitudes = solicitudes.Where(s => s.CreatedAt >= desde);
        if (hasta is not null) solicitudes = solicitudes.Where(s => s.CreatedAt <= hasta);

        var porEstado = await solicitudes.GroupBy(s => s.Estado)
            .Select(g => new { Estado = g.Key, N = g.Count() }).ToListAsync(ct);
        int Estado(EstadoSolicitud e) => porEstado.FirstOrDefault(x => x.Estado == e)?.N ?? 0;

        // Licitaciones SIN filtro: el Tablero no las muestra.
        var licitacionesTotal = await db.Solicitudes.CountAsync(s => s.Tipo == TipoSolicitud.Licitacion, ct);
        var licitacionesPerdidas = await db.Cotizaciones
            .CountAsync(c => c.Resultado == ResultadoCotizacion.Perdida && c.clsSolicitud!.Tipo == TipoSolicitud.Licitacion, ct);

        // Cumplimiento SLA filtra por EntregadaAt: % de cotizaciones entregadas con Deadline que llegaron a tiempo;
        // no cuenta las vencidas sin entregar.
        var cotizaciones = db.Cotizaciones
            .Where(c => c.EntregadaAt != null && c.clsSolicitud!.Deadline != null);
        if (desde is not null) cotizaciones = cotizaciones.Where(c => c.EntregadaAt >= desde);
        if (hasta is not null) cotizaciones = cotizaciones.Where(c => c.EntregadaAt <= hasta);
        var entregadas = await cotizaciones
            .Select(c => new { Entregada = c.EntregadaAt!.Value, Deadline = c.clsSolicitud!.Deadline!.Value })
            .ToListAsync(ct);
        // A tiempo = entregada a más tardar el día de la fecha límite (día de Colombia), no antes de la hora exacta del límite.
        bool ATiempo(DateTimeOffset atendida, DateTimeOffset limite) => clsFechaColombia.Hoy(atendida) <= clsFechaColombia.Hoy(limite);
        var aTiempo = entregadas.Count(x => ATiempo(x.Entregada, x.Deadline));

        // Una Autocosteada con fecha límite cuenta como atendida a tiempo si quedó autocosteada antes de ese límite; las que después se entregaron
        // ya no están en este estado y las cuenta su entrega. El rango filtra por la fecha en que quedó autocosteada.
        var autocosteadas = db.Solicitudes
            .Where(s => s.Estado == EstadoSolicitud.Autocosteada && s.AutocosteadaAt != null && s.Deadline != null);
        if (desde is not null) autocosteadas = autocosteadas.Where(s => s.AutocosteadaAt >= desde);
        if (hasta is not null) autocosteadas = autocosteadas.Where(s => s.AutocosteadaAt <= hasta);
        var autocosteadasConLimite = await autocosteadas
            .Select(s => new { Atendida = s.AutocosteadaAt!.Value, Deadline = s.Deadline!.Value }).ToListAsync(ct);
        var atendidas = entregadas.Count + autocosteadasConLimite.Count;
        aTiempo += autocosteadasConLimite.Count(x => ATiempo(x.Atendida, x.Deadline));

        var total = porEstado.Sum(x => x.N);
        return new clsCumplimientoDto(
            desde, hasta,
            total,
            Estado(EstadoSolicitud.Pendiente),
            Estado(EstadoSolicitud.EnCosteo),
            Estado(EstadoSolicitud.Autocosteada),
            Estado(EstadoSolicitud.Entregada),
            Estado(EstadoSolicitud.Descartada),
            licitacionesTotal,
            licitacionesPerdidas,
            licitacionesTotal == 0 ? 0 : Math.Round(100.0 * licitacionesPerdidas / licitacionesTotal, 1),
            atendidas,
            aTiempo,
            atendidas == 0 ? 0 : Math.Round(100.0 * aTiempo / atendidas, 1));
    }

    /// <summary>
    /// KPIs del piloto. El tiempo de resolución sale de dos fuentes que no se solapan:
    /// 1) las solicitudes con saga (clsEstadoAutoCosteo, cargues por lineas:bulk): saga Completado = TerminadoEn - SolicitadoEn; saga Parcial (hubo
    ///    intervención manual) = Cotizacion.EntregadaAt - Solicitud.CreatedAt, y sin entrega no entra. El filtro Desde/Hasta es por SolicitadoEn.
    /// 2) las solicitudes SIN saga (captura): ver <see cref="TiemposPorCapturaAsync"/>.
    /// Si una solicitud tiene saga, la saga manda y la captura no la vuelve a contar, aunque la saga siga en curso.
    /// </summary>
    public async Task<clsKpisPilotoDto> KpisPilotoAsync(
        DateTimeOffset? desde, DateTimeOffset? hasta, TamanoPliego? tamano, CancellationToken ct)
    {
        var sagas = await db.Set<clsEstadoAutoCosteo>()
            .Where(s => s.TerminadoEn != null)
            .Where(s => desde == null || s.SolicitadoEn >= desde)
            .Where(s => hasta == null || s.SolicitadoEn <= hasta)
            .Select(s => new { s.CurrentState, s.SolicitudId, s.SolicitadoEn, s.TotalLineas, Terminado = s.TerminadoEn!.Value })
            .ToListAsync(ct);

        // Tamaño por TotalLineas de la saga: el tiempo no es proporcional al número de líneas (se procesan en paralelo).
        if (tamano is { } t)
            sagas = sagas.Where(s => s.TotalLineas is { } n && clsTamanoPliego.Contiene(t, n)).ToList();

        var parciales = sagas
            .Where(s => s.CurrentState == nameof(clsAutoCosteoSaga.Parcial))
            .Select(s => s.SolicitudId).Distinct().ToList();

        var entregadaPorSolicitud = new Dictionary<Guid, DateTimeOffset>();
        var creadaPorSolicitud = new Dictionary<Guid, DateTimeOffset>();
        if (parciales.Count > 0)
        {
            entregadaPorSolicitud = (await db.Cotizaciones
                    .Where(c => parciales.Contains(c.SolicitudId) && c.EntregadaAt != null)
                    .Select(c => new { c.SolicitudId, Entregada = c.EntregadaAt!.Value })
                    .ToListAsync(ct))
                .GroupBy(c => c.SolicitudId)
                .ToDictionary(g => g.Key, g => g.Min(c => c.Entregada));
            creadaPorSolicitud = await db.Solicitudes
                .Where(s => parciales.Contains(s.Id))
                .Select(s => new { s.Id, s.CreatedAt })
                .ToDictionaryAsync(s => s.Id, s => s.CreatedAt, ct);
        }

        var lista = new List<double>();
        foreach (var s in sagas)
        {
            if (s.CurrentState == nameof(clsAutoCosteoSaga.Completado))
                lista.Add((s.Terminado - s.SolicitadoEn).TotalMinutes);
            else if (s.CurrentState == nameof(clsAutoCosteoSaga.Parcial)
                     && entregadaPorSolicitud.TryGetValue(s.SolicitudId, out var entregada)
                     && creadaPorSolicitud.TryGetValue(s.SolicitudId, out var creada))
                lista.Add((entregada - creada).TotalMinutes);
            // Parcial sin entregar (o sin solicitud): todavía no hay "cotización lista", no entra.
        }

        lista.AddRange(await TiemposPorCapturaAsync(desde, hasta, tamano, ct));

        var minutos = lista.OrderBy(m => m).ToList();
        double? promedio = minutos.Count == 0 ? null : Math.Round(minutos.Average(), 1);
        double? mediana = minutos.Count == 0 ? null : Math.Round(Mediana(minutos), 1);
        var bajo10 = minutos.Count(m => m <= 10.0);

        var lineasQuery = db.LineasSolicitud.AsQueryable();
        if (desde is not null) lineasQuery = lineasQuery.Where(l => l.CreatedAt >= desde);
        if (hasta is not null) lineasQuery = lineasQuery.Where(l => l.CreatedAt <= hasta);
        // Una línea RECHAZADA se dejó sin costear a propósito: no cuenta como "por costear" ni baja el porcentaje de autocosteo.
        lineasQuery = lineasQuery.Where(l => l.EstadoLinea != EstadoLinea.Rechazada);
        var totalLineas = await lineasQuery.CountAsync(ct);
        var autoCosteadas = await lineasQuery.CountAsync(l => l.EstadoLinea == EstadoLinea.AutoResuelta, ct);

        var cotizacionesQuery = db.Cotizaciones.Where(c => c.EntregadaAt != null);
        if (desde is not null) cotizacionesQuery = cotizacionesQuery.Where(c => c.EntregadaAt >= desde);
        if (hasta is not null) cotizacionesQuery = cotizacionesQuery.Where(c => c.EntregadaAt <= hasta);
        var cotizacionesEmitidas = await cotizacionesQuery.CountAsync(ct);

        // No se mide "fletes bajo el piso" literal: el piso SICE-TAC vigente al fijar cada flete no se persiste por línea.
        // Fuente=Manual (fuera de la regla automática RN-01/RN-02) es la señal para verificar a mano.
        var lineasManualQuery = db.Cotizaciones.SelectMany(c => c.Lineas).Where(l => l.Fuente == FuenteFlete.Manual);
        if (desde is not null) lineasManualQuery = lineasManualQuery.Where(l => l.CreatedAt >= desde);
        if (hasta is not null) lineasManualQuery = lineasManualQuery.Where(l => l.CreatedAt <= hasta);
        var lineasConFleteManual = await lineasManualQuery.CountAsync(ct);

        return new clsKpisPilotoDto(
            desde, hasta, minutos.Count, promedio, mediana, bajo10,
            minutos.Count == 0 ? null : Math.Round(100.0 * bajo10 / minutos.Count, 1),
            totalLineas, autoCosteadas,
            totalLineas == 0 ? null : Math.Round(100.0 * autoCosteadas / totalLineas, 1),
            cotizacionesEmitidas, lineasConFleteManual,
            tamano is { } tm ? clsTamanoPliego.Etiqueta(tm) : null);
    }

    /// <summary>
    /// Tiempo de costeo de las solicitudes que NO tienen saga (las creadas por captura, que costean por su cuenta):
    /// - con <c>AutocosteadaAt</c> y en estado Autocosteada o Entregada (el costeo automático terminó con todas las líneas auto-costeadas) =
    ///   AutocosteadaAt - CreatedAt; el momento lo fija el recálculo de estado en la petición y en el segundo plano;
    /// - con intervención manual = primera Cotizacion.EntregadaAt - CreatedAt; si no se ha entregado, no entra.
    /// Una Autocosteada que volvió a EnCosteo conserva AutocosteadaAt pero ya no entra por el primer caso. Las que quedaron Autocosteadas
    /// antes de que existiera AutocosteadaAt no tienen momento guardado y se dejan por fuera.
    /// Desde/Hasta filtran por la creación de la solicitud; el tamaño usa su número de líneas.
    /// </summary>
    private async Task<List<double>> TiemposPorCapturaAsync(
        DateTimeOffset? desde, DateTimeOffset? hasta, TamanoPliego? tamano, CancellationToken ct)
    {
        var solicitudes = db.Solicitudes.AsNoTracking()
            .Where(s => !db.Set<clsEstadoAutoCosteo>().Any(g => g.SolicitudId == s.Id))
            .Where(s => s.AutocosteadaAt != null || db.Cotizaciones.Any(c => c.SolicitudId == s.Id && c.EntregadaAt != null));
        if (desde is not null) solicitudes = solicitudes.Where(s => s.CreatedAt >= desde);
        if (hasta is not null) solicitudes = solicitudes.Where(s => s.CreatedAt <= hasta);

        var filas = await solicitudes.Select(s => new
        {
            s.CreatedAt,
            s.Estado,
            s.AutocosteadaAt,
            Entregada = db.Cotizaciones.Where(c => c.SolicitudId == s.Id && c.EntregadaAt != null).Min(c => c.EntregadaAt),
            Lineas = s.Lineas.Count(),
        }).ToListAsync(ct);

        var tiempos = new List<double>();
        foreach (var f in filas)
        {
            if (tamano is { } t && !clsTamanoPliego.Contiene(t, f.Lineas)) continue;

            if (f.AutocosteadaAt is { } autocosteada && f.Estado is EstadoSolicitud.Autocosteada or EstadoSolicitud.Entregada)
                tiempos.Add((autocosteada - f.CreatedAt).TotalMinutes);
            else if (f.Entregada is { } entregada)
                tiempos.Add((entregada - f.CreatedAt).TotalMinutes);
        }
        return tiempos;
    }

    private static double Mediana(List<double> ordenadoAscendente)
    {
        var n = ordenadoAscendente.Count;
        return n % 2 == 1
            ? ordenadoAscendente[n / 2]
            : (ordenadoAscendente[n / 2 - 1] + ordenadoAscendente[n / 2]) / 2.0;
    }
}
