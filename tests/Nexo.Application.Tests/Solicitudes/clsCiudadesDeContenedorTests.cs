using Moq;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.Tests.Solicitudes;

/// <summary>
/// La ciudad de levante y la de devolución del contenedor se guardan como el origen y el destino: con id, el nombre oficial del municipio y su id;
/// sin id, el texto de siempre. Una devolución marca «retorna contenedor» y un levante en el origen no cuenta como levante.
/// </summary>
public class clsCiudadesDeContenedorTests
{
    private static readonly clsMunicipio Medellin = new() { Id = 5, CodigoDane = "05001000", Municipio = "MEDELLIN", Departamento = "ANTIOQUIA", Pais = "CO" };
    private static readonly clsMunicipio RionegroAntioquia = new() { Id = 85, CodigoDane = "05615000", Municipio = "RIONEGRO", Departamento = "ANTIOQUIA", Pais = "CO" };
    private static readonly clsMunicipio RionegroSantander = new() { Id = 911, CodigoDane = "68615000", Municipio = "RIONEGRO", Departamento = "SANTANDER", Pais = "CO" };
    private static readonly clsMunicipio Cartagena = new() { Id = 10, CodigoDane = "13001000", Municipio = "CARTAGENA DE INDIAS", Departamento = "BOLIVAR", Pais = "CO" };

    private static readonly IReadOnlyDictionary<int, clsMunicipio> Catalogo =
        new[] { Medellin, RionegroAntioquia, RionegroSantander, Cartagena }.ToDictionary(m => m.Id);

    private static clsCiudadesDeContenedorResueltas Resolver(
        string? origen = "Cartagena", int? origenId = null, string? levante = null, int? levanteId = null,
        string? devolucion = null, int? devolucionId = null, bool? retorna = null, bool? levanteDiferente = null) =>
        clsCiudadesDeContenedor.Resolver(1, origen, origenId, levante, levanteId, devolucion, devolucionId, retorna, levanteDiferente, Catalogo);

    [Fact]
    public void La_devolucion_con_id_guarda_el_nombre_oficial_y_el_id_y_marca_el_retorno()
    {
        var r = Resolver(devolucionId: RionegroSantander.Id);

        Assert.Equal(("RIONEGRO", RionegroSantander.Id, true), (r.CiudadDevolucion, r.CiudadDevolucionMunicipioId, r.RetornaContenedor));
    }

    [Fact]
    public void Con_id_el_nombre_oficial_gana_sobre_el_texto_que_vino()
    {
        var r = Resolver(devolucion: "rionegro santander", devolucionId: RionegroSantander.Id);

        Assert.Equal("RIONEGRO", r.CiudadDevolucion);
    }

    [Fact]
    public void Sin_id_se_guarda_solo_el_texto_como_siempre()
    {
        var r = Resolver(levante: "  Medellín ", devolucion: " Buenaventura ");

        Assert.Equal(("Medellín", (int?)null, true), (r.CiudadLevante, r.CiudadLevanteMunicipioId, r.LevanteDiferente));
        Assert.Equal(("Buenaventura", (int?)null, true), (r.CiudadDevolucion, r.CiudadDevolucionMunicipioId, r.RetornaContenedor));
    }

    [Fact]
    public void Sin_ciudades_la_linea_no_retorna_ni_tiene_levante()
    {
        var r = Resolver();

        Assert.Equal((null, null, false, null, null, false),
            (r.CiudadLevante, r.CiudadLevanteMunicipioId, r.LevanteDiferente, r.CiudadDevolucion, r.CiudadDevolucionMunicipioId, r.RetornaContenedor));
    }

    [Fact]
    public void Los_flags_que_manda_el_cliente_se_mantienen_sin_ciudad()
    {
        var r = Resolver(retorna: true, levanteDiferente: true);

        Assert.True(r.RetornaContenedor);
        Assert.True(r.LevanteDiferente);
        Assert.Null(r.CiudadLevante);
    }

    [Fact]
    public void Un_levante_con_el_mismo_id_del_origen_no_se_guarda_como_levante()
    {
        var r = Resolver(origen: "Rionegro", origenId: RionegroSantander.Id, levanteId: RionegroSantander.Id);

        Assert.Null(r.CiudadLevante);
        Assert.Null(r.CiudadLevanteMunicipioId);
        Assert.False(r.LevanteDiferente);
    }

    [Fact]
    public void Un_levante_con_el_mismo_nombre_pero_otro_id_si_es_levante_cuando_los_dos_traen_id()
    {
        var r = Resolver(origen: "Rionegro", origenId: RionegroAntioquia.Id, levanteId: RionegroSantander.Id);

        Assert.Equal(("RIONEGRO", RionegroSantander.Id, true), (r.CiudadLevante, r.CiudadLevanteMunicipioId, r.LevanteDiferente));
    }

    [Fact]
    public void Si_el_origen_no_trae_id_el_levante_se_compara_por_nombre()
    {
        var igual = Resolver(origen: "Cartagena de Indias", levanteId: Cartagena.Id);
        var otro = Resolver(origen: "Barranquilla", levanteId: Cartagena.Id);

        Assert.Null(igual.CiudadLevante);
        Assert.Equal(("CARTAGENA DE INDIAS", Cartagena.Id), (otro.CiudadLevante, otro.CiudadLevanteMunicipioId));
    }

    [Fact]
    public void Un_id_que_no_existe_es_400_con_la_linea_y_la_ciudad()
    {
        var ex = Assert.Throws<clsValidationFailedException>(() => Resolver(levanteId: 999999));
        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex.Code);
        Assert.Equal("Línea 1: el municipio de levante 999999 no existe en el catálogo.", ex.Message);

        var ex2 = Assert.Throws<clsValidationFailedException>(() => Resolver(devolucionId: 888888));
        Assert.Equal("Línea 1: el municipio de devolución 888888 no existe en el catálogo.", ex2.Message);
    }

    // ---------------------------------------------------------------- cargar los municipios y líneas de crear/bulk

    private static clsCrearLineaInput Linea(Guid? rutaId = null, int? levanteId = null, int? devolucionId = null) =>
        new(rutaId, null, null, 1000m, null, CiudadLevanteMunicipioId: levanteId, CiudadDevolucionMunicipioId: devolucionId);

    [Fact]
    public async Task Las_lineas_sin_ids_no_consultan_ningun_catalogo()
    {
        var municipios = new Mock<IMunicipiosRepository>();
        var rutas = new Mock<IRutasCatalogoPort>();

        var r = await clsCiudadesDeContenedor.ResolverLineasAsync([Linea(), Linea()], municipios.Object, rutas.Object, default);

        Assert.All(r, c => Assert.False(c.RetornaContenedor));
        municipios.Verify(m => m.ListarAsync(It.IsAny<CancellationToken>()), Times.Never);
        rutas.Verify(x => x.ListarAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Las_lineas_de_crear_y_bulk_comparan_el_levante_con_el_origen_de_su_ruta()
    {
        var ruta = new clsRuta { Origen = "RIONEGRO", Destino = "CARTAGENA", OrigenMunicipioId = RionegroSantander.Id };
        var municipios = new Mock<IMunicipiosRepository>();
        municipios.Setup(m => m.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([.. Catalogo.Values]);
        var rutas = new Mock<IRutasCatalogoPort>();
        rutas.Setup(x => x.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([ruta]);

        var r = await clsCiudadesDeContenedor.ResolverLineasAsync(
            [Linea(ruta.Id, levanteId: RionegroSantander.Id, devolucionId: Cartagena.Id), Linea(ruta.Id, levanteId: RionegroAntioquia.Id)],
            municipios.Object, rutas.Object, default);

        Assert.Null(r[0].CiudadLevante);
        Assert.Equal(("CARTAGENA DE INDIAS", Cartagena.Id, true), (r[0].CiudadDevolucion, r[0].CiudadDevolucionMunicipioId, r[0].RetornaContenedor));
        Assert.Equal(("RIONEGRO", RionegroAntioquia.Id, true), (r[1].CiudadLevante, r[1].CiudadLevanteMunicipioId, r[1].LevanteDiferente));
    }

    [Fact]
    public async Task Un_id_inexistente_en_la_segunda_linea_del_lote_dice_Linea_2()
    {
        var municipios = new Mock<IMunicipiosRepository>();
        municipios.Setup(m => m.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([.. Catalogo.Values]);

        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => clsCiudadesDeContenedor.ResolverLineasAsync(
            [Linea(devolucionId: Cartagena.Id), Linea(levanteId: 999999)], municipios.Object, Mock.Of<IRutasCatalogoPort>(), default));

        Assert.Equal("Línea 2: el municipio de levante 999999 no existe en el catálogo.", ex.Message);
    }
}
