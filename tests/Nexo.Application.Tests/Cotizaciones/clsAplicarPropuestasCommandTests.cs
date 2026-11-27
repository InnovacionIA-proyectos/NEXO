using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.CasosDeUso.Cotizaciones;
using Nexo.Application.CasosDeUso.Cotizaciones.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Costeo.Reglas;
using Nexo.Domain.Cotizaciones.Entidades;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;
using Moq;

namespace Nexo.Application.Tests.Cotizaciones;

/// <summary>
/// "Aplicar propuestas" guarda el flete de toda línea con valor propuesto y sin motivo de pendiente, con su
/// aprovisionamiento y su retorno del contenedor; <c>soloAutomaticas</c> se conserva por compatibilidad y ya no
/// cambia el resultado.
/// </summary>
public class clsAplicarPropuestasCommandTests
{
    private readonly Mock<ICotizacionRepository> _cotizaciones = new();
    private readonly Mock<ILineasSolicitudPort> _lineasSolicitud = new();
    private readonly Mock<IPropuestaTarifaPort> _propuestas = new();
    private readonly Mock<ISolicitudesPort> _solicitudes = new();
    private readonly Mock<IAuditoriaPort> _auditoria = new();
    private readonly Mock<ICurrentUserPort> _usuarioActual = new();
    private readonly Mock<IUnitOfWork> _uow = new();

    private clsAplicarPropuestasCommandHandler Handler() => new(
        _cotizaciones.Object, _lineasSolicitud.Object, _propuestas.Object, _solicitudes.Object,
        _auditoria.Object, _usuarioActual.Object, Mock.Of<IEstadoDeSolicitudPort>(), _uow.Object);

    private clsCotizacion PrepararCotizacionVacia(Guid solicitudId)
    {
        var cotizacion = new clsCotizacion { SolicitudId = solicitudId, Estado = EstadoCotizacion.Borrador };
        _cotizaciones.Setup(c => c.ObtenerConLineasYConexosAsync(cotizacion.Id, It.IsAny<CancellationToken>())).ReturnsAsync(cotizacion);
        _solicitudes.Setup(s => s.ContarLineasAsync(solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(2);
        _lineasSolicitud.Setup(l => l.ObtenerPorSolicitudAsync(solicitudId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyDictionary<Guid, clsLineaSolicitud>)new Dictionary<Guid, clsLineaSolicitud>());
        return cotizacion;
    }

    [Fact]
    public async Task Sin_soloAutomaticas_aplica_tanto_las_automaticas_como_ConsultaCompleta()
    {
        var solicitudId = Guid.NewGuid();
        var cotizacion = PrepararCotizacionVacia(solicitudId);
        var lineaAuto = Guid.NewGuid();
        var lineaManual = Guid.NewGuid();
        _propuestas.Setup(p => p.ProponerAsync(solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(
            new clsPropuestaSolicitudDto(solicitudId, [
                new clsPropuestaLineaDto(lineaAuto, "A → B", "C2", 1000, null, null, null, 1_000_000m, "plaza", "Plaza vigente mayor.", ModoDecision: nameof(ModoDecision.PlazaVigenteMayor)),
                new clsPropuestaLineaDto(lineaManual, "C → D", "C2", 1000, null, null, null, 2_500_000m, "sicetac", "Solo piso.", ModoDecision: nameof(ModoDecision.ConsultaCompleta)),
            ], []));

        var resultado = await Handler().Handle(new clsAplicarPropuestasCommand(cotizacion.Id, SoloAutomaticas: false));

        Assert.Equal(2, resultado.Agregadas);
        Assert.Equal(2, cotizacion.Lineas.Count);
    }

    [Fact]
    public async Task Con_soloAutomaticas_aplica_igual_las_lineas_de_proceso_completo_con_valor()
    {
        var solicitudId = Guid.NewGuid();
        var cotizacion = PrepararCotizacionVacia(solicitudId);
        var lineaAuto = Guid.NewGuid();
        var lineaManual = Guid.NewGuid();
        _propuestas.Setup(p => p.ProponerAsync(solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(
            new clsPropuestaSolicitudDto(solicitudId, [
                new clsPropuestaLineaDto(lineaAuto, "A → B", "C2", 1000, null, null, null, 1_000_000m, "plaza", "Plaza vigente mayor.", ModoDecision: nameof(ModoDecision.PlazaVigenteMayor)),
                new clsPropuestaLineaDto(lineaManual, "C → D", "C2", 1000, null, null, null, 2_500_000m, "sicetac", "Solo piso.", ModoDecision: nameof(ModoDecision.ConsultaCompleta)),
            ], []));

        var resultado = await Handler().Handle(new clsAplicarPropuestasCommand(cotizacion.Id, SoloAutomaticas: true));

        Assert.Equal(2, resultado.Agregadas);
    }

    [Fact]
    public async Task Aplicar_guarda_el_aprovisionamiento_y_el_retorno_que_trae_la_propuesta()
    {
        var solicitudId = Guid.NewGuid();
        var cotizacion = PrepararCotizacionVacia(solicitudId);
        var linea = Guid.NewGuid();
        _propuestas.Setup(p => p.ProponerAsync(solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(
            new clsPropuestaSolicitudDto(solicitudId, [
                new clsPropuestaLineaDto(linea, "A → B", "2S2", 15000, null, null, null, 4_738_322m, "sicetac", "Solo piso.",
                    RetornoContenedor: new clsCandidatoTarifaDto("retorno_contenedor", 2_547_021m, "", "", 1),
                    ModoDecision: nameof(ModoDecision.SoloSicetac),
                    AprovisionamientoContenedor: new clsCandidatoTarifaDto("aprovisionamiento_contenedor", 2_110_711m, "", "", 1)),
            ], []));

        await Handler().Handle(new clsAplicarPropuestasCommand(cotizacion.Id));

        var fila = Assert.Single(cotizacion.Lineas);
        Assert.Equal(4_738_322m, fila.ValorFlete);
        Assert.Equal(2_110_711m, fila.ValorAprovisionamiento);
        Assert.Equal(2_547_021m, fila.ValorRetornoContenedor);
        Assert.Equal(9_396_054m, cotizacion.Total);
    }

    // #300: sin piso SICE-TAC (su período no es el del mes actual) la línea trae un motivo propio de pendiente y NO se
    // aplica en bloque, ni siquiera sin soloAutomaticas: aplicarla sería guardar un flete sin validar contra ningún piso.
    [Fact]
    public async Task Una_linea_con_motivo_de_pendiente_no_se_aplica_en_bloque_aunque_traiga_valor()
    {
        var solicitudId = Guid.NewGuid();
        var cotizacion = PrepararCotizacionVacia(solicitudId);
        var lineaSinPiso = Guid.NewGuid();
        var lineaAuto = Guid.NewGuid();
        _propuestas.Setup(p => p.ProponerAsync(solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(
            new clsPropuestaSolicitudDto(solicitudId, [
                new clsPropuestaLineaDto(lineaSinPiso, "A → B", "C2", 1000, null, null, null, 2_000_000m, "plaza", "Solo plaza.",
                    ModoDecision: nameof(ModoDecision.ConsultaCompleta),
                    MotivoPendiente: "SICE-TAC no se usa: el período más reciente cargado es 202609 y el del mes actual es 202610 (sin mes de gracia)."),
                new clsPropuestaLineaDto(lineaAuto, "C → D", "C2", 1000, null, null, null, 1_000_000m, "plaza", "Plaza vigente mayor.", ModoDecision: nameof(ModoDecision.PlazaVigenteMayor)),
            ], []));

        var resultado = await Handler().Handle(new clsAplicarPropuestasCommand(cotizacion.Id, SoloAutomaticas: false));

        Assert.Equal(1, resultado.Agregadas);
        Assert.Equal(lineaAuto, Assert.Single(cotizacion.Lineas).LineaSolicitudId);
    }

    // S6-HU-24.3/#320: una línea rechazada no se costea ni en bloque: se rechazó a propósito, sin flete.
    [Fact]
    public async Task Una_linea_rechazada_no_se_aplica_en_bloque_aunque_traiga_valor_propuesto()
    {
        var solicitudId = Guid.NewGuid();
        var cotizacion = PrepararCotizacionVacia(solicitudId);
        var lineaRechazada = Guid.NewGuid();
        var lineaAuto = Guid.NewGuid();
        _lineasSolicitud.Setup(l => l.ObtenerPorSolicitudAsync(solicitudId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyDictionary<Guid, clsLineaSolicitud>)new Dictionary<Guid, clsLineaSolicitud>
            {
                [lineaRechazada] = new() { Id = lineaRechazada, EstadoLinea = EstadoLinea.Rechazada },
                [lineaAuto] = new() { Id = lineaAuto, EstadoLinea = EstadoLinea.PorCostear },
            });
        _propuestas.Setup(p => p.ProponerAsync(solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(
            new clsPropuestaSolicitudDto(solicitudId, [
                new clsPropuestaLineaDto(lineaRechazada, "A → B", "C2", 1000, null, null, null, 2_000_000m, "plaza", "x", ModoDecision: nameof(ModoDecision.PlazaVigenteMayor)),
                new clsPropuestaLineaDto(lineaAuto, "C → D", "C2", 1000, null, null, null, 1_000_000m, "plaza", "x", ModoDecision: nameof(ModoDecision.PlazaVigenteMayor)),
            ], []));

        var resultado = await Handler().Handle(new clsAplicarPropuestasCommand(cotizacion.Id, SoloAutomaticas: false));

        Assert.Equal(1, resultado.Agregadas);
        Assert.Equal(lineaAuto, Assert.Single(cotizacion.Lineas).LineaSolicitudId);
    }
}
