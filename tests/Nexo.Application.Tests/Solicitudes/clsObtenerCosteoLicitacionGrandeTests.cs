using Moq;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;

namespace Nexo.Application.Tests.Solicitudes;

/// <summary>
/// Abrir una licitación grande en la Mesa no hace una consulta de piso y otra de históricas por línea: cada combinación se consulta una vez y la
/// respuesta es la misma de siempre, línea por línea.
/// </summary>
public class clsObtenerCosteoLicitacionGrandeTests
{
    private static readonly Guid Dueno = Guid.NewGuid();
    private static readonly Guid SolicitudId = Guid.NewGuid();

    private readonly Mock<ITarifasCosteoPort> _tarifas = new();

    private static clsPisoSicetacDto Piso(string origen, string destino, string? vehiculo) =>
        new(Guid.Empty, origen.Length * 1000m + destino.Length, null, 8m, 202610, "vigente", vehiculo ?? "*", "General", "Furgón", "CARGADO");

    private clsObtenerCosteoQueryHandler Handler(clsSolicitud solicitud)
    {
        var repo = new Mock<ISolicitudesRepository>();
        repo.Setup(r => r.ObtenerParaCosteoAsync(SolicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(solicitud);
        var usuario = new Mock<ICurrentUserPort>();
        usuario.SetupGet(u => u.Id).Returns(Dueno);
        usuario.SetupGet(u => u.Rol).Returns(RolUsuario.Admin);
        var reglas = new Mock<IClavesSoloSicetacPort>();
        reglas.Setup(r => r.ClavesRutaVehiculoAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<string>());

        _tarifas.Setup(t => t.PisoVigenteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<TipologiaCarga?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns<string, string, string?, TipologiaCarga?, string?, string?, string?, CancellationToken>((o, d, v, _, _, _, _, _) => Task.FromResult<clsPisoSicetacDto?>(Piso(o, d, v)));
        _tarifas.Setup(t => t.HistoricasSugeridasAsync(It.IsAny<IReadOnlyCollection<(Guid, TipologiaCarga?)>>(), It.IsAny<DateTimeOffset>(), 5, It.IsAny<CancellationToken>()))
            .Returns<IReadOnlyCollection<(Guid RutaId, TipologiaCarga? Tipologia)>, DateTimeOffset, int, CancellationToken>((claves, _, _, _) =>
                Task.FromResult<IReadOnlyDictionary<(Guid, TipologiaCarga?), IReadOnlyList<clsHistoricaSugeridaDto>>>(
                    claves.ToDictionary(c => c, c => (IReadOnlyList<clsHistoricaSugeridaDto>)
                        [new clsHistoricaSugeridaDto(c.RutaId, 1m, new DateOnly(2026, 10, 1), c.Tipologia, "vigente")])));
        return new(repo.Object, _tarifas.Object, TimeProvider.System, new Mock<IUnitOfWork>().Object, usuario.Object, reglas.Object);
    }

    private static clsSolicitud Licitacion(int lineas, int rutasDistintas)
    {
        var rutas = Enumerable.Range(0, rutasDistintas).Select(i => new clsRuta { Origen = $"Origen {i}", Destino = $"Destino {i}" }).ToList();
        var camion = new clsConfiguracionVehiculo { TipoVehiculo = "C2", Carroceria = "FURGON" };
        var solicitud = new clsSolicitud { Id = SolicitudId, CreadoPor = Dueno, Estado = EstadoSolicitud.EnCosteo };
        for (var i = 0; i < lineas; i++)
        {
            var ruta = rutas[i % rutasDistintas];
            solicitud.Lineas.Add(new clsLineaSolicitud
            {
                SolicitudId = SolicitudId, NumeroLinea = i + 1, RutaId = ruta.Id, clsRuta = ruta,
                ConfigVehiculoId = camion.Id, clsConfiguracionVehiculo = camion, Peso = 1000 + i,
                Tipologia = i % 2 == 0 ? TipologiaCarga.CargaSeca : null,
            });
        }
        return solicitud;
    }

    [Fact]
    public async Task Cada_combinacion_de_ruta_vehiculo_y_tipologia_se_consulta_una_sola_vez()
    {
        var solicitud = Licitacion(lineas: 400, rutasDistintas: 20);

        var dto = await Handler(solicitud).Handle(new clsObtenerCosteoQuery(SolicitudId));

        Assert.Equal(400, dto.Lineas.Count);
        // El piso depende de ruta, vehículo (el mismo en todas) y tipología.
        var combinaciones = solicitud.Lineas.Select(l => (l.RutaId, l.Tipologia)).Distinct().Count();
        _tarifas.Verify(t => t.PisoVigenteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<TipologiaCarga?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()),
            Times.Exactly(combinaciones));
        _tarifas.Verify(t => t.HistoricasSugeridasAsync(It.IsAny<IReadOnlyCollection<(Guid, TipologiaCarga?)>>(), It.IsAny<DateTimeOffset>(), 5, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task La_respuesta_es_la_misma_linea_por_linea_y_en_el_mismo_orden()
    {
        var solicitud = Licitacion(lineas: 60, rutasDistintas: 7);

        var dto = await Handler(solicitud).Handle(new clsObtenerCosteoQuery(SolicitudId));

        Assert.Equal(solicitud.Lineas.Select(l => l.Id), dto.Lineas.Select(l => l.LineaId));
        foreach (var (entidad, linea) in solicitud.Lineas.Zip(dto.Lineas))
        {
            Assert.Equal(Piso(entidad.clsRuta!.Origen, entidad.clsRuta.Destino, "C2"), linea.PisoSicetac);
            var historica = Assert.Single(linea.Historicas);
            Assert.Equal(entidad.RutaId, historica.Id);
            Assert.Equal(entidad.Tipologia, historica.Tipologia);
        }
    }

    [Fact]
    public async Task Una_linea_sin_ruta_sale_sin_piso_ni_historicas_y_no_consulta_nada()
    {
        var solicitud = new clsSolicitud { Id = SolicitudId, CreadoPor = Dueno, Estado = EstadoSolicitud.EnCosteo };
        solicitud.Lineas.Add(new clsLineaSolicitud { SolicitudId = SolicitudId, NumeroLinea = 1, Peso = 500 });

        var dto = await Handler(solicitud).Handle(new clsObtenerCosteoQuery(SolicitudId));

        var linea = Assert.Single(dto.Lineas);
        Assert.Null(linea.PisoSicetac);
        Assert.Empty(linea.Historicas);
        _tarifas.Verify(t => t.PisoVigenteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<TipologiaCarga?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        _tarifas.Verify(t => t.HistoricasSugeridasAsync(It.IsAny<IReadOnlyCollection<(Guid, TipologiaCarga?)>>(), It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
