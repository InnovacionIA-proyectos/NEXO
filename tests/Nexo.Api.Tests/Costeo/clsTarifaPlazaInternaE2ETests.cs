using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Biblioteca.Interfaces;
using Nexo.Application.CasosDeUso.Costeo.Interfaces;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Common;
using Nexo.Domain.Costeo.Entidades;
using Nexo.Infrastructure.Biblioteca.Adaptadores;
using Nexo.Infrastructure.Persistence;

namespace Nexo.Api.Tests.Costeo;

/// <summary>
/// La tarifa de plaza propia (<c>tbl_tarifas_plaza</c>) contra la base real: matching exacto y tolerante, y la vigencia como fecha HASTA
/// (el día del vencimiento todavía vale, en hora de Colombia; una vencida solo queda como referencia). Cada prueba crea sus propios
/// municipios y tarifas con una marca única y los borra al terminar, así no depende de lo que tenga cargada la tabla.
/// </summary>
[Collection("api")]
public class clsTarifaPlazaInternaE2ETests(clsApiFixture fixture) : IDisposable
{
    private const string Linea = "Oferta de Expedición Puerto a interior";
    private readonly string _marca = $"T457{Guid.NewGuid():N}"[..13].ToUpperInvariant();
    private readonly List<int> _municipios = [];
    private readonly List<int> _bandasCreadas = [];
    private readonly List<Guid> _solicitudes = [];

    public void Dispose() => fixture.WithDb(db =>
    {
        foreach (var solicitud in _solicitudes)
        {
            db.LineasSolicitud.Where(l => l.SolicitudId == solicitud).ExecuteDelete();
            db.Solicitudes.Where(x => x.Id == solicitud).ExecuteDelete();
        }
        db.Rutas.Where(r => r.Origen.StartsWith(_marca)).ExecuteDelete();
        db.ConfiguracionesVehiculo.Where(v => v.Carroceria == _marca).ExecuteDelete();
        db.TarifasPlaza.Where(t => _municipios.Contains(t.OrigenMunicipioId)).ExecuteDelete();
        db.Municipios.Where(m => _municipios.Contains(m.Id)).ExecuteDelete();
        db.RangosPeso.Where(r => _bandasCreadas.Contains(r.Id)).ExecuteDelete();
        return 0;
    });

    private static DateOnly HoyColombia => clsFechaColombia.Hoy(DateTimeOffset.UtcNow);

    private int _rutas;

    private (int Origen, int Destino, string NombreOrigen, string NombreDestino) Ruta()
    {
        var n = ++_rutas;
        int Nuevo(string sufijo) => fixture.WithDb(db =>
        {
            var m = new clsMunicipio { CodigoDane = $"{_marca}{n}{sufijo}".PadLeft(20, '0')[^20..], Municipio = $"{_marca} {n}{sufijo}", Departamento = "PRUEBA", Pais = "CO" };
            db.Municipios.Add(m);
            db.SaveChanges();
            return m.Id;
        });
        var o = Nuevo("O");
        var d = Nuevo("D");
        _municipios.AddRange([o, d]);
        return (o, d, $"{_marca} {n}O", $"{_marca} {n}D");
    }

    /// <summary>La banda de peso que contiene 10.000 kg y otra distinta, para que el peso sea lo único que separa dos tarifas (se crean solo si el catálogo no las trae).</summary>
    private (int Banda, int Otra) Bandas() => fixture.WithDb(db =>
    {
        int Crear(int minimo, int maximo)
        {
            var r = new clsRangoPeso { PesoMinimo = minimo, PesoMaximo = maximo };
            db.RangosPeso.Add(r);
            db.SaveChanges();
            _bandasCreadas.Add(r.Id);
            return r.Id;
        }

        var banda = db.RangosPeso.FirstOrDefault(r => r.PesoMinimo <= 10_000 && (r.PesoMaximo == null || 10_000 <= r.PesoMaximo))?.Id ?? Crear(9_000, 11_000);
        var otra = db.RangosPeso.FirstOrDefault(r => r.Id != banda)?.Id ?? Crear(50_000, 60_000);
        return (banda, otra);
    });

    private void Tarifa(int origen, int destino, int? peso, decimal valor, DateOnly vigencia, string vehiculo = "2S2") => fixture.WithDb(db =>
    {
        db.TarifasPlaza.Add(new clsTarifaPlaza
        {
            LineaNegocio = Linea, ClaseViaje = "Contenedor", OrigenMunicipioId = origen, DestinoMunicipioId = destino,
            ClaseContenedor = "CNT40.HC", PesoId = peso, TipoVehiculo = vehiculo, Valor = valor, Vigencia = vigencia, DetallesTarifa = "prueba",
        });
        return db.SaveChanges();
    });

    private static clsConsultaTarifaPlazaInterna Consulta(int origen, int destino, string? linea = Linea, decimal? peso = 10_000m) =>
        new("origen", "destino", linea, "Contenedor", "CNT40.HC", "2S2", peso, origen, destino);

    private async Task<clsResultadoPlazaInterna> Buscar(clsConsultaTarifaPlazaInterna consulta)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ITarifaPlazaInternaPort>().BuscarAsync(consulta);
    }

    private sealed class RelojFijo(DateTimeOffset ahora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahora;
    }

    private async Task<clsResultadoPlazaInterna> BuscarConReloj(clsConsultaTarifaPlazaInterna consulta, DateTimeOffset ahora)
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var adaptador = new clsTarifaPlazaInternaAdapter(
            scope.ServiceProvider.GetRequiredService<clsNexoDbContext>(), new RelojFijo(ahora),
            new MemoryCache(new MemoryCacheOptions()), scope.ServiceProvider.GetRequiredService<IMapeoVehiculoTarifarioPort>());
        return await adaptador.BuscarAsync(consulta);
    }

    // ------------------------------------------------------------ matching

    [Fact]
    public async Task Nivel_exacto_encuentra_la_tarifa_de_la_banda_de_peso_de_la_linea()
    {
        var (o, d, _, _) = Ruta();
        var (banda, otra) = Bandas();
        Tarifa(o, d, banda, 3_300_000m, HoyColombia.AddDays(30));
        Tarifa(o, d, otra, 3_400_000m, HoyColombia.AddDays(30));

        var resultado = await Buscar(Consulta(o, d));

        Assert.Equal(3_300_000m, resultado.Vigente!.Valor);
        Assert.Equal("NEXO", resultado.Vigente.TablaOrigen);
        Assert.Contains("nivel exacto", resultado.Vigente.Criterio);
        Assert.Null(resultado.Vencida);
    }

    [Fact]
    public async Task Nivel_tolerante_encuentra_la_fila_aunque_la_linea_de_negocio_no_coincida()
    {
        var (o, d, _, _) = Ruta();
        var (banda, _) = Bandas();
        Tarifa(o, d, banda, 3_300_000m, HoyColombia.AddDays(30));

        var resultado = await Buscar(Consulta(o, d, linea: "Línea de negocio que no existe"));

        Assert.Equal(3_300_000m, resultado.Vigente!.Valor);
        Assert.Contains("nivel tolerante", resultado.Vigente.Criterio);
    }

    [Fact]
    public async Task Sin_peso_en_la_consulta_no_filtra_por_banda_y_toma_el_mayor_entre_las_bandas()
    {
        var (o, d, _, _) = Ruta();
        var (banda, otra) = Bandas();
        Tarifa(o, d, banda, 3_300_000m, HoyColombia.AddDays(30));
        Tarifa(o, d, otra, 3_400_000m, HoyColombia.AddDays(30));

        var resultado = await Buscar(Consulta(o, d, peso: null));

        Assert.Equal(3_400_000m, resultado.Vigente!.Valor);
    }

    [Fact]
    public async Task Sin_ninguna_fila_para_el_par_de_municipios_no_hay_candidato()
    {
        var resultado = await Buscar(new clsConsultaTarifaPlazaInterna(
            "Ciudad que no existe en ningún municipio", "Otra ciudad inexistente", null, null, null, null, null));

        Assert.Null(resultado.Vigente);
        Assert.Null(resultado.Vencida);
    }

    [Fact]
    public async Task Historico_interno_no_revienta_contra_una_ruta_sin_historico()
    {
        using var scope = fixture.Factory.Services.CreateScope();
        var puertoHistorico = scope.ServiceProvider.GetRequiredService<IHistoricoPlazaInternoPort>();

        // El histórico solo se llena por trigger al editar; lo que importa es que la consulta no lance.
        var historico = await puertoHistorico.BuscarAsync(new clsConsultaTarifaPlazaInterna("Buenaventura", "Pereira", null, null, null, null, null));

        _ = historico;
    }

    // ------------------------------------------------------------ la vigencia es fecha HASTA

    [Fact]
    public async Task Una_tarifa_con_vigencia_futura_es_vigente()
    {
        var (o, d, _, _) = Ruta();
        Tarifa(o, d, null, 4_500_000m, HoyColombia.AddMonths(1));

        var resultado = await Buscar(Consulta(o, d, peso: null));

        Assert.Equal(4_500_000m, resultado.Vigente!.Valor);
        Assert.Null(resultado.Vencida);
        Assert.Contains("vigente hasta", resultado.Vigente.Detalle);
    }

    [Fact]
    public async Task Una_tarifa_con_vigencia_pasada_no_se_propone_como_vigente_y_queda_como_referencia_vencida()
    {
        var (o, d, _, _) = Ruta();
        Tarifa(o, d, null, 4_500_000m, HoyColombia.AddDays(-1));

        var resultado = await Buscar(Consulta(o, d, peso: null));

        Assert.Null(resultado.Vigente);
        Assert.Equal(4_500_000m, resultado.Vencida!.Valor);
        Assert.Contains("venció el", resultado.Vencida.Detalle);
    }

    [Fact]
    public async Task El_dia_del_vencimiento_la_tarifa_todavia_vale()
    {
        var (o, d, _, _) = Ruta();
        Tarifa(o, d, null, 4_500_000m, HoyColombia);

        var resultado = await Buscar(Consulta(o, d, peso: null));

        Assert.Equal(4_500_000m, resultado.Vigente!.Valor);
        Assert.Null(resultado.Vencida);
    }

    [Fact]
    public async Task Con_una_vigente_y_una_vencida_gana_la_vigente_aunque_valga_menos()
    {
        var (o, d, _, _) = Ruta();
        var (banda, otra) = Bandas();
        Tarifa(o, d, banda, 9_000_000m, HoyColombia.AddDays(-5));
        Tarifa(o, d, otra, 3_000_000m, HoyColombia.AddDays(5));

        var resultado = await Buscar(Consulta(o, d, peso: null));

        Assert.Equal(3_000_000m, resultado.Vigente!.Valor);
        Assert.Null(resultado.Vencida);
    }

    /// <summary>Una línea de contenedor con 2S2 entre los municipios de la prueba, lista para que el motor proponga.</summary>
    private Guid LineaDeContenedor(int origen, int destino, string nombreOrigen, string nombreDestino) => fixture.WithDb(db =>
    {
        var solicitud = new Nexo.Domain.Solicitudes.Entidades.clsSolicitud
        {
            ClienteId = db.Clientes.First().Id, Tipo = Nexo.Domain.Enums.TipoSolicitud.Spot, Estado = Nexo.Domain.Enums.EstadoSolicitud.Pendiente,
            CreadoPor = db.Usuarios.First().Id, CondicionesServicio = "{\"tiemposLogisticos\":{\"horasCargue\":4,\"horasDescargue\":4}}",
        };
        var ruta = new clsRuta { Origen = nombreOrigen, Destino = nombreDestino, OrigenMunicipioId = origen, DestinoMunicipioId = destino };
        var vehiculo = new clsConfiguracionVehiculo { TipoVehiculo = "2S2", Carroceria = _marca, EsCatalogoOficial = true };
        var linea = new Nexo.Domain.Solicitudes.Entidades.clsLineaSolicitud
        {
            SolicitudId = solicitud.Id, clsRuta = ruta, RutaId = ruta.Id, clsConfiguracionVehiculo = vehiculo, ConfigVehiculoId = vehiculo.Id,
            Peso = 10_000, ClaseContenedor = "CNT40.HC",
        };
        solicitud.Lineas.Add(linea);
        db.Rutas.Add(ruta);
        db.ConfiguracionesVehiculo.Add(vehiculo);
        db.Solicitudes.Add(solicitud);
        db.SaveChanges();
        _solicitudes.Add(solicitud.Id);
        return linea.Id;
    });

    [Fact]
    public async Task El_motor_propone_la_plaza_propia_vigente_y_no_una_vencida()
    {
        var (o, d, no, nd) = Ruta();
        Tarifa(o, d, null, 4_500_000m, HoyColombia.AddMonths(1));
        var vigente = LineaDeContenedor(o, d, no, nd);

        var (o2, d2, no2, nd2) = Ruta();
        Tarifa(o2, d2, null, 4_500_000m, HoyColombia.AddDays(-3));
        var vencida = LineaDeContenedor(o2, d2, no2, nd2);

        using var scope = fixture.Factory.Services.CreateScope();
        var propuestas = scope.ServiceProvider.GetRequiredService<IPropuestaDeLineaPort>();
        var conVigente = await propuestas.ProponerParaLineaAsync(vigente);
        var conVencida = await propuestas.ProponerParaLineaAsync(vencida);

        Assert.Equal(("plaza", 4_500_000m), (conVigente.Resultado.Fuente, conVigente.Resultado.Valor));
        Assert.False(conVencida.Autocosteable, "Una tarifa de plaza vencida no se autocostea como si estuviera vigente.");
        Assert.Contains("venc", conVencida.Resultado.Justificacion, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task El_dia_se_cuenta_en_hora_de_Colombia_y_no_en_UTC()
    {
        var (o, d, _, _) = Ruta();
        var vence = new DateOnly(2026, 11, 17);
        Tarifa(o, d, null, 4_500_000m, vence);

        // 01:00 UTC del 18 es todavía el 17 a las 8 p. m. en Colombia: la tarifa que vence el 17 aún vale.
        var anochecer = await BuscarConReloj(Consulta(o, d, peso: null), new DateTimeOffset(2026, 11, 18, 1, 0, 0, TimeSpan.Zero));
        // 05:00 UTC del 18 es la medianoche del 18 en Colombia: ya venció.
        var medianoche = await BuscarConReloj(Consulta(o, d, peso: null), new DateTimeOffset(2026, 11, 18, 5, 0, 0, TimeSpan.Zero));

        Assert.NotNull(anochecer.Vigente);
        Assert.Null(medianoche.Vigente);
        Assert.NotNull(medianoche.Vencida);
    }
}
