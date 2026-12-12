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
/// Medido en QA (solicitud de 461 líneas, 161 rutas): con 8 consultas de piso a la vez DWSice se saturaba (de ~90 ms a ~410 ms por consulta) y las rutas
/// cuyo texto no resolvía a un municipio caían a un LIKE de ~1,8 s. El piso se pide con el DANE de los municipios que la ruta ya tiene y a 4 por vez.
/// </summary>
public class clsObtenerCosteoPisoPorDaneTests
{
    private static readonly Guid Dueno = Guid.NewGuid();
    private static readonly Guid SolicitudId = Guid.NewGuid();

    private static clsObtenerCosteoQueryHandler Handler(Mock<ITarifasCosteoPort> tarifas, params clsLineaSolicitud[] lineas)
    {
        var solicitud = new clsSolicitud { Id = SolicitudId, CreadoPor = Dueno, Estado = EstadoSolicitud.EnCosteo };
        foreach (var l in lineas) solicitud.Lineas.Add(l);
        var repo = new Mock<ISolicitudesRepository>();
        repo.Setup(r => r.ObtenerParaCosteoAsync(SolicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(solicitud);
        var usuario = new Mock<ICurrentUserPort>();
        usuario.SetupGet(u => u.Id).Returns(Dueno);
        usuario.SetupGet(u => u.Rol).Returns(RolUsuario.Admin);
        var reglas = new Mock<IClavesSoloSicetacPort>();
        reglas.Setup(r => r.ClavesRutaVehiculoAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<string>());
        tarifas.Setup(t => t.HistoricasSugeridasAsync(It.IsAny<IReadOnlyCollection<(Guid, TipologiaCarga?)>>(), It.IsAny<DateTimeOffset>(), 5, It.IsAny<CancellationToken>()))
            .Returns<IReadOnlyCollection<(Guid RutaId, TipologiaCarga? Tipologia)>, DateTimeOffset, int, CancellationToken>((claves, _, _, _) =>
                Task.FromResult<IReadOnlyDictionary<(Guid, TipologiaCarga?), IReadOnlyList<clsHistoricaSugeridaDto>>>(
                    claves.ToDictionary(c => c, _ => (IReadOnlyList<clsHistoricaSugeridaDto>)[])));
        return new(repo.Object, tarifas.Object, TimeProvider.System, new Mock<IUnitOfWork>().Object, usuario.Object, reglas.Object);
    }

    private static clsLineaSolicitud Linea(clsRuta ruta, int numero) => new()
    {
        SolicitudId = SolicitudId, Peso = 1000, NumeroLinea = numero, clsRuta = ruta, RutaId = ruta.Id,
        clsConfiguracionVehiculo = new clsConfiguracionVehiculo { TipoVehiculo = "3S3" },
    };

    [Fact]
    public async Task El_piso_se_pide_con_el_DANE_de_los_municipios_de_la_ruta()
    {
        var ruta = new clsRuta
        {
            Origen = "Rionegro", Destino = "Bogotá",
            OrigenMunicipio = new clsMunicipio { CodigoDane = "05615000" },
            DestinoMunicipio = new clsMunicipio { CodigoDane = "11001000" },
        };
        var tarifas = new Mock<ITarifasCosteoPort>();

        await Handler(tarifas, Linea(ruta, 1)).Handle(new clsObtenerCosteoQuery(SolicitudId));

        tarifas.Verify(t => t.PisoVigenteAsync("Rionegro", "Bogotá", "3S3", null, It.IsAny<string?>(), "05615000", "11001000", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Una_ruta_sin_municipios_se_pide_sin_DANE_y_el_adaptador_resuelve_por_nombre()
    {
        var ruta = new clsRuta { Origen = "Texto libre", Destino = "Otro texto" };
        var tarifas = new Mock<ITarifasCosteoPort>();

        await Handler(tarifas, Linea(ruta, 1)).Handle(new clsObtenerCosteoQuery(SolicitudId));

        tarifas.Verify(t => t.PisoVigenteAsync("Texto libre", "Otro texto", "3S3", null, It.IsAny<string?>(), null, null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task El_piso_se_consulta_en_paralelo_sin_pasar_de_4_a_la_vez()
    {
        var lineas = Enumerable.Range(1, 20).Select(i => Linea(new clsRuta { Origen = "Cali", Destino = $"Destino {i}" }, i)).ToArray();
        var enCurso = 0;
        var maximo = 0;
        var candado = new object();
        var tarifas = new Mock<ITarifasCosteoPort>();
        tarifas.Setup(t => t.PisoVigenteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<TipologiaCarga?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                lock (candado) maximo = Math.Max(maximo, ++enCurso);
                await Task.Delay(20);
                lock (candado) enCurso--;
                return (clsPisoSicetacDto?)null;
            });

        var dto = await Handler(tarifas, lineas).Handle(new clsObtenerCosteoQuery(SolicitudId));

        Assert.Equal(20, dto.Lineas.Count);
        Assert.InRange(maximo, 2, 4);
    }
}
