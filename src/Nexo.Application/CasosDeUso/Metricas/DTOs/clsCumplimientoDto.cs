namespace Nexo.Application.CasosDeUso.Metricas.DTOs;

/// <param name="Desde">Eco del filtro, igual que en <see cref="clsKpisPilotoDto"/>; null = sin límite. Las tarjetas de la cola filtran por <c>Solicitud.CreatedAt</c>
/// (Descartadas se aproxima por la creación); Cumplimiento SLA, por <c>Cotizacion.EntregadaAt</c>. Las licitaciones no se filtran.</param>
/// <param name="Autocosteadas">Solicitudes en estado Autocosteada (todas sus líneas con flete automático).</param>
/// <param name="EntregadasConDeadline">Atendidas con fecha límite: las cotizaciones entregadas y las solicitudes que están Autocosteadas.</param>
/// <param name="EntregadasATiempo">De esas, las atendidas antes de su fecha límite: entregada a tiempo, o autocosteada con <c>AutocosteadaAt</c> anterior o igual al límite.</param>
public record clsCumplimientoDto(
    DateTimeOffset? Desde,
    DateTimeOffset? Hasta,
    int TotalSolicitudes,
    int Pendientes,
    int EnCosteo,
    int Autocosteadas,
    int Entregadas,
    int Descartadas,
    int LicitacionesTotal,
    int LicitacionesPerdidas,
    double PorcentajeLicitacionesPerdidas,
    int EntregadasConDeadline,
    int EntregadasATiempo,
    double CumplimientoSla);
