using Moq;
using Nexo.Application.CasosDeUso.Biblioteca;
using Nexo.Application.CasosDeUso.Biblioteca.DTOs;
using Nexo.Application.CasosDeUso.Biblioteca.Interfaces;
using Nexo.Application.CasosDeUso.BibliotecaSapHistorico;
using Nexo.Application.CasosDeUso.BibliotecaSapHistorico.DTOs;
using Nexo.Application.CasosDeUso.BibliotecaSapHistorico.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.Tests.Biblioteca;

/// <summary>
/// Los filtros de origen y destino de la Biblioteca: la matriz SICE-TAC por código DANE sin el cero inicial y las tarifas de SAP por los códigos
/// <c>ZC_</c> y <c>ZTC_</c> exactos del municipio escogido.
/// </summary>
public class clsFiltroDeRutaTests
{
    private static clsMunicipio Municipio(int id, string nombre, string? zc, string? ztc) =>
        new() { Id = id, CodigoDane = $"{id:00000}000", Municipio = nombre, Departamento = "X", Pais = "CO", NombreTarifasPlaza = zc, ZonaTarificacion = ztc };

    private static readonly clsMunicipio Bogota = Municipio(11001, "BOGOTA", "ZC_BOGOTA", "ZTC_BOGOTA");
    private static readonly clsMunicipio Medellin = Municipio(5001, "MEDELLIN", "ZC_MEDELLIN", "ZTC_VABURRA");
    private static readonly clsMunicipio Iza = Municipio(15407, "IZA", null, null);
    private static readonly clsMunicipio SoloCiudad = Municipio(1, "SIN ZONA", "ZC_SINZONA", null);

    private static readonly IReadOnlyDictionary<int, clsMunicipio> Catalogo =
        new[] { Bogota, Medellin, Iza, SoloCiudad }.ToDictionary(m => m.Id);

    // ---------------------------------------------------------------- matriz SICE-TAC

    [Theory]
    [InlineData("05045000", "5045000")]   // Apartadó: el catálogo trae el cero y la matriz no
    [InlineData("5045000", "5045000")]
    [InlineData("11001000", "11001000")]
    [InlineData("  05001000 ", "5001000")]
    [InlineData("0", "0")]
    [InlineData("000", "0")]
    public void El_codigo_DANE_se_busca_en_la_matriz_sin_los_ceros_iniciales(string entrada, string esperado) =>
        Assert.Equal(esperado, clsFiltroDeRuta.CodigoDeMatriz(entrada));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Sin_codigo_no_hay_filtro(string? entrada) => Assert.Null(clsFiltroDeRuta.CodigoDeMatriz(entrada));

    [Fact]
    public async Task La_consulta_de_la_matriz_manda_al_puerto_los_codigos_sin_ceros_y_deja_q_como_estaba()
    {
        var puerto = new Mock<IBibliotecaSicetacPort>();
        puerto.Setup(p => p.BuscarAsync(It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<string?>(),
                It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new clsMatrizSicetacResultDto(202611, 0, []));

        await new clsBuscarMatrizSicetacQueryHandler(puerto.Object).Handle(
            new clsBuscarMatrizSicetacQuery("bogota", null, null, "CONTENEDOR CARGADO", null, null, null, 50, 2, "11001000", "05001000"));

        puerto.Verify(p => p.BuscarAsync("bogota", null, null, "CONTENEDOR CARGADO", null, null, null, 50, 2, "11001000", "5001000", It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------------------------------------------------------------- SAP: códigos del municipio

    [Fact]
    public void Los_codigos_SAP_de_un_municipio_son_su_ciudad_y_su_zona()
    {
        Assert.Equal(["ZC_BOGOTA", "ZTC_BOGOTA"], clsFiltroDeRuta.CodigosSap(Bogota));
        Assert.Equal(["ZC_SINZONA"], clsFiltroDeRuta.CodigosSap(SoloCiudad));
        Assert.Empty(clsFiltroDeRuta.CodigosSap(Iza));
    }

    [Fact]
    public void Sin_municipio_no_hay_filtro_y_con_uno_que_no_existe_es_400()
    {
        Assert.Null(clsFiltroDeRuta.ResolverSap(null, Catalogo, "origen"));

        var ex = Assert.Throws<clsValidationFailedException>(() => clsFiltroDeRuta.ResolverSap(999999, Catalogo, "destino"));
        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex.Code);
        Assert.Contains("destino", ex.Message);
    }

    [Fact]
    public void Un_municipio_sin_codigos_SAP_da_una_lista_vacia_que_no_trae_nada_y_no_deja_ver_otras_ciudades() =>
        Assert.Empty(clsFiltroDeRuta.ResolverSap(Iza.Id, Catalogo, "origen")!);

    [Theory]
    [InlineData("ZTC_BOGOTA", "ZC_MEDELLIN", true)]
    [InlineData("ZC_BOGOTA", "ZTC_VABURRA", true)]
    [InlineData("ztc_bogota", "ZC_MEDELLIN", true)]
    [InlineData("ZC_BOGOTA", "ZC_MEDELLIN", false)]
    [InlineData("11001000", "05001000", false)]
    public void Una_tarifa_es_de_zona_cuando_origen_o_destino_es_una_ZTC(string origen, string destino, bool esDeZona) =>
        Assert.Equal(esDeZona, clsFiltroDeRuta.EsDeZona(origen, destino));

    [Fact]
    public async Task La_plaza_y_el_historico_piden_al_puerto_los_codigos_exactos_del_origen_y_del_destino()
    {
        var municipios = new Mock<IMunicipiosRepository>();
        municipios.Setup(m => m.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Catalogo.Values.ToList());
        var sap = new Mock<ISapHistoricoPort>();
        sap.Setup(s => s.BuscarPlazaAsync(It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int>(), It.IsAny<int>(),
                It.IsAny<IReadOnlyList<string>?>(), It.IsAny<IReadOnlyList<string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new clsSapHistoricoResultDto(0, []));
        sap.Setup(s => s.BuscarAsync(It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int>(), It.IsAny<int>(),
                It.IsAny<IReadOnlyList<string>?>(), It.IsAny<IReadOnlyList<string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new clsSapHistoricoResultDto(0, []));

        await new clsBuscarSapPlazaQueryHandler(sap.Object, municipios.Object).Handle(
            new clsBuscarSapPlazaQuery(null, null, null, null, null, 50, 1, Bogota.Id, Medellin.Id));
        await new clsBuscarSapHistoricoQueryHandler(sap.Object, municipios.Object).Handle(
            new clsBuscarSapHistoricoQuery(null, null, null, null, null, 50, 1, Bogota.Id, null));

        sap.Verify(s => s.BuscarPlazaAsync(null, null, null, null, null, 50, 1,
            It.Is<IReadOnlyList<string>?>(o => o!.SequenceEqual(new[] { "ZC_BOGOTA", "ZTC_BOGOTA" })),
            It.Is<IReadOnlyList<string>?>(d => d!.SequenceEqual(new[] { "ZC_MEDELLIN", "ZTC_VABURRA" })), It.IsAny<CancellationToken>()), Times.Once);
        // Con solo el origen, el destino queda sin filtro (null), no vacío.
        sap.Verify(s => s.BuscarAsync(null, null, null, null, null, 50, 1,
            It.Is<IReadOnlyList<string>?>(o => o!.SequenceEqual(new[] { "ZC_BOGOTA", "ZTC_BOGOTA" })), null, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Sin_origen_ni_destino_no_se_consulta_el_catalogo_de_municipios()
    {
        var municipios = new Mock<IMunicipiosRepository>();
        var sap = new Mock<ISapHistoricoPort>();
        sap.Setup(s => s.BuscarPlazaAsync(It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int>(), It.IsAny<int>(),
                It.IsAny<IReadOnlyList<string>?>(), It.IsAny<IReadOnlyList<string>?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new clsSapHistoricoResultDto(0, []));

        await new clsBuscarSapPlazaQueryHandler(sap.Object, municipios.Object).Handle(new clsBuscarSapPlazaQuery("ZC_BOGOTA", null, null, null, null, 50));

        municipios.Verify(m => m.ListarAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Un_municipio_que_no_esta_en_el_catalogo_responde_400_antes_de_consultar_a_SAP()
    {
        var municipios = new Mock<IMunicipiosRepository>();
        municipios.Setup(m => m.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Catalogo.Values.ToList());
        var sap = new Mock<ISapHistoricoPort>();

        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            new clsBuscarSapPlazaQueryHandler(sap.Object, municipios.Object).Handle(new clsBuscarSapPlazaQuery(null, null, null, null, null, 50, 1, 999999, null)));

        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex.Code);
        sap.VerifyNoOtherCalls();
    }
}
