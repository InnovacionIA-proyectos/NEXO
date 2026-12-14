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
/// Medido en QA (2026-12-14, solicitud de 165 rutas): una consulta de ruta tardó 7,9 s y, como el adaptador hace una sola consulta por ruta, los otros
/// 3 trabajadores esperaban esa misma ruta con otros vehículos (8 s con una sola consulta en curso). Cada trabajador toma todas las líneas de una ruta:
/// una ruta lenta ocupa un turno y no los cuatro.
/// </summary>
public class clsObtenerCosteoPisoPorRutaTests
{
    private static readonly Guid Dueno = Guid.NewGuid();
    private static readonly Guid SolicitudId = Guid.NewGuid();

    private static clsObtenerCosteoQueryHandler Handler(Mock<ITarifasCosteoPort> tarifas, IEnumerable<clsLineaSolicitud> lineas)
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

    private static clsRuta Ruta(int i, string? origenDane = null, string? destinoDane = null, string? nombreDestino = null) => new()
    {
        Origen = "Cali", Destino = nombreDestino ?? $"Destino {i}",
        OrigenMunicipio = origenDane is null ? null : new clsMunicipio { CodigoDane = origenDane },
        DestinoMunicipio = destinoDane is null ? null : new clsMunicipio { CodigoDane = destinoDane },
    };

    private static clsLineaSolicitud Linea(clsRuta ruta, string vehiculo, int numero) => new()
    {
        SolicitudId = SolicitudId, Peso = 1000, NumeroLinea = numero, clsRuta = ruta, RutaId = ruta.Id,
        clsConfiguracionVehiculo = new clsConfiguracionVehiculo { TipoVehiculo = vehiculo },
    };

    /// <summary>Líneas de <paramref name="rutas"/> rutas por <paramref name="vehiculos"/> vehículos, con los vehículos de cada ruta seguidos (como llega una licitación).</summary>
    private static List<clsLineaSolicitud> Lineas(int rutas, int vehiculos)
    {
        var rs = Enumerable.Range(1, rutas).Select(i => Ruta(i)).ToList();
        var n = 0;
        return (from r in rs from v in Enumerable.Range(1, vehiculos) select Linea(r, $"V{v}", ++n)).ToList();
    }

    private static decimal ValorDe(string destino, string? vehiculo) => decimal.Parse(destino.Replace("Destino ", "")) * 1000 + decimal.Parse(vehiculo!.TrimStart('V'));

    private static clsPisoSicetacDto Piso(decimal valor) => new(Guid.Empty, valor, 0m, 8m, 202612, "vigente", "3S3", "General", "FURGON", "CARGADO");

    /// <summary>Puerto falso que registra, por ruta, cuántas consultas hay en curso; con <paramref name="lenta"/> esa ruta espera a que se abra la compuerta.</summary>
    private sealed class clsPuertoRegistrador
    {
        private readonly object _candado = new();
        private readonly Dictionary<string, int> _enCursoPorRuta = [];
        public int MaximoPorRuta { get; private set; }
        public int MaximoGlobal { get; private set; }
        public int MaximoRutasDistintas { get; private set; }
        public int Llamadas { get; private set; }
        public TaskCompletionSource Compuerta { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? Lenta { get; init; }
        public string? Falla { get; init; }

        public Mock<ITarifasCosteoPort> Mock()
        {
            var m = new Mock<ITarifasCosteoPort>();
            m.Setup(t => t.PisoVigenteAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<TipologiaCarga?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .Returns<string, string, string?, TipologiaCarga?, string?, string?, string?, CancellationToken>(async (origen, destino, vehiculo, _, _, oDane, dDane, ct) =>
                {
                    var ruta = $"{oDane ?? origen}|{dDane ?? destino}";
                    lock (_candado)
                    {
                        Llamadas++;
                        _enCursoPorRuta[ruta] = _enCursoPorRuta.GetValueOrDefault(ruta) + 1;
                        MaximoPorRuta = Math.Max(MaximoPorRuta, _enCursoPorRuta[ruta]);
                        MaximoGlobal = Math.Max(MaximoGlobal, _enCursoPorRuta.Values.Sum());
                        MaximoRutasDistintas = Math.Max(MaximoRutasDistintas, _enCursoPorRuta.Count(kv => kv.Value > 0));
                    }
                    try
                    {
                        if (destino == Falla) throw new InvalidOperationException("DWSice no responde");
                        if (destino == Lenta) await Compuerta.Task.WaitAsync(ct);
                        else await Task.Delay(5, ct);
                        return destino.StartsWith("Destino ") ? Piso(ValorDe(destino, vehiculo)) : Piso(1m);
                    }
                    finally { lock (_candado) _enCursoPorRuta[ruta]--; }
                });
            return m;
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 50)]
    [InlineData(3, 7)]
    [InlineData(4, 5)]
    [InlineData(40, 3)]
    [InlineData(165, 3)]
    public async Task Las_lineas_de_una_misma_ruta_nunca_se_consultan_a_la_vez_y_cada_una_recibe_su_piso(int rutas, int vehiculos)
    {
        var puerto = new clsPuertoRegistrador();
        var lineas = Lineas(rutas, vehiculos);

        var dto = await Handler(puerto.Mock(), lineas).Handle(new clsObtenerCosteoQuery(SolicitudId));

        Assert.Equal(1, puerto.MaximoPorRuta);
        Assert.InRange(puerto.MaximoGlobal, 1, 4);
        Assert.Equal(rutas * vehiculos, puerto.Llamadas);
        Assert.Equal(rutas * vehiculos, dto.Lineas.Count);
        foreach (var (linea, original) in dto.Lineas.Zip(lineas))
            Assert.Equal(ValorDe(original.clsRuta!.Destino, original.clsConfiguracionVehiculo!.TipoVehiculo), linea.PisoSicetac!.ValorPiso);
    }

    [Fact]
    public async Task Con_varias_rutas_se_trabajan_cuatro_rutas_distintas_a_la_vez()
    {
        var puerto = new clsPuertoRegistrador();

        await Handler(puerto.Mock(), Lineas(8, 5)).Handle(new clsObtenerCosteoQuery(SolicitudId));

        Assert.Equal(4, puerto.MaximoRutasDistintas);
    }

    [Fact]
    public async Task Una_ruta_lenta_ocupa_un_solo_turno_y_las_demas_rutas_terminan_mientras_tanto()
    {
        var puerto = new clsPuertoRegistrador { Lenta = "Destino 1" };
        var lineas = Lineas(12, 4);

        var apertura = Handler(puerto.Mock(), lineas).Handle(new clsObtenerCosteoQuery(SolicitudId));
        // Sin la ruta lenta: 11 rutas × 4 vehículos más la primera consulta de la lenta, que queda esperando.
        var limite = DateTime.UtcNow.AddSeconds(10);
        while (puerto.Llamadas < 11 * 4 + 1 && DateTime.UtcNow < limite) await Task.Delay(10);

        Assert.Equal(11 * 4 + 1, puerto.Llamadas);
        Assert.False(apertura.IsCompleted);
        puerto.Compuerta.SetResult();
        var dto = await apertura;
        Assert.Equal(48, dto.Lineas.Count);
        Assert.Equal(1, puerto.MaximoPorRuta);
    }

    [Fact]
    public async Task La_misma_ruta_por_DANE_con_nombres_distintos_se_trata_como_una_sola_ruta()
    {
        var puerto = new clsPuertoRegistrador();
        var lineas = new[]
        {
            Linea(Ruta(1, "76001000", "11001000", "Bogotá"), "V1", 1),
            Linea(Ruta(2, "76001000", "11001000", "Bogota D.C."), "V2", 2),
            Linea(Ruta(3, "76001000", "11001000", "BOGOTA"), "V3", 3),
        };

        var dto = await Handler(puerto.Mock(), lineas).Handle(new clsObtenerCosteoQuery(SolicitudId));

        Assert.Equal(1, puerto.MaximoPorRuta);
        Assert.Equal(3, dto.Lineas.Count(l => l.PisoSicetac is not null));
    }

    [Fact]
    public async Task Las_lineas_repetidas_consultan_una_sola_vez_por_combinacion()
    {
        var puerto = new clsPuertoRegistrador();
        var ruta = Ruta(1);
        var lineas = Enumerable.Range(1, 30).Select(i => Linea(ruta, i % 2 == 0 ? "V1" : "V2", i)).ToList();

        var dto = await Handler(puerto.Mock(), lineas).Handle(new clsObtenerCosteoQuery(SolicitudId));

        Assert.Equal(2, puerto.Llamadas);
        Assert.All(dto.Lineas, l => Assert.NotNull(l.PisoSicetac));
    }

    [Fact]
    public async Task Si_una_ruta_falla_la_apertura_falla_como_antes()
    {
        var puerto = new clsPuertoRegistrador { Falla = "Destino 3" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Handler(puerto.Mock(), Lineas(6, 2)).Handle(new clsObtenerCosteoQuery(SolicitudId)));
    }

    [Fact]
    public async Task Una_apertura_cancelada_termina_con_cancelacion()
    {
        var puerto = new clsPuertoRegistrador { Lenta = "Destino 1" };
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Handler(puerto.Mock(), Lineas(6, 3)).Handle(new clsObtenerCosteoQuery(SolicitudId), cts.Token));
    }
}
