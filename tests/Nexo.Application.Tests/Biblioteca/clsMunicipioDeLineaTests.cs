using Nexo.Application.CasosDeUso.Biblioteca;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.Tests.Biblioteca;

/// <summary>
/// El municipio de cada extremo de una línea para buscar sus tarifas SAP: exacto, nunca «contiene». Los casos son los del catálogo de municipios con los códigos
/// SAP correctos (relación oficial de SAP): Iza no es de Manizales, San Calixto y California no son de Cali, Pueblo Bello no es de Bello.
/// </summary>
public class clsMunicipioDeLineaTests
{
    private static int _id;

    private static clsMunicipio M(string nombre, string? zc, string? ztc, string dane = "00000000", string pais = "CO", string departamento = "X") =>
        new() { Id = ++_id, CodigoDane = dane, Municipio = nombre, Departamento = departamento, Pais = pais, NombreTarifasPlaza = zc, ZonaTarificacion = ztc };

    private static readonly clsMunicipio Iza = M("IZA", null, null, "15407000", departamento: "BOYACA");
    private static readonly clsMunicipio Manizales = M("MANIZALES", "ZC_MANIZALES", "ZTC_MANIZALES", "17001000");
    private static readonly clsMunicipio Cali = M("CALI", "ZC_CALI", "ZTC_CALI", "76001000");
    private static readonly clsMunicipio SanCalixto = M("SAN CALIXTO", null, null, "54670000");
    private static readonly clsMunicipio California = M("CALIFORNIA", null, null, "68147000");
    private static readonly clsMunicipio Bello = M("BELLO", "ZC_BELLO", "ZTC_VABURRA", "05088000");
    private static readonly clsMunicipio PuebloBello = M("PUEBLO BELLO", null, null, "20570000");
    private static readonly clsMunicipio Cota = M("COTA", "ZC_COTA", "ZTC_BOGOTA", "25214000");
    private static readonly clsMunicipio ArmeniaQuindio = M("ARMENIA", "ZC_ARMENIA", "ZTC_ARMENIA", "63001000", departamento: "QUINDIO");
    private static readonly clsMunicipio ArmeniaAntioquia = M("ARMENIA", null, null, "05059000", departamento: "ANTIOQUIA");
    private static readonly clsMunicipio Cartagena = M("CARTAGENA DE INDIAS", "ZC_CARTAGENA", "ZTC_CARTAGENA", "13001000");
    private static readonly clsMunicipio Bogota = M("BOGOTA, D.C.", "ZC_BOGOTA", "ZTC_BOGOTA", "11001000");
    private static readonly clsMunicipio Medellin = M("MEDELLIN", "ZC_MEDELLIN", "ZTC_VABURRA", "05001000");
    private static readonly clsMunicipio CartagenaEcuador = M("CARTAGENA DE INDIAS", null, null, "99999999", pais: "EC");

    private static readonly IReadOnlyList<clsMunicipio> Catalogo =
        [Iza, Manizales, Cali, SanCalixto, California, Bello, PuebloBello, Cota, ArmeniaQuindio, ArmeniaAntioquia, Cartagena, Bogota, Medellin, CartagenaEcuador];

    private static IReadOnlyList<clsMunicipio> Ruta(string texto, int? id = null) => clsMunicipioDeLinea.Resolver(Catalogo, id, texto);

    // ---------------------------------------------------------------- el municipio de la línea

    [Fact]
    public void Con_el_id_de_la_linea_no_se_mira_el_texto()
    {
        var m = Ruta("un texto que no es ninguna ciudad", Manizales.Id);

        Assert.Same(Manizales, Assert.Single(m));
    }

    [Theory]
    [InlineData("Iza")]
    [InlineData("  IZA ")]
    [InlineData("iza")]
    public void Sin_id_se_busca_el_municipio_que_se_llama_exactamente_asi_sin_mayusculas_ni_espacios(string texto) =>
        Assert.Same(Iza, Assert.Single(Ruta(texto)));

    [Theory]
    [InlineData("Medellín")]
    [InlineData("MEDELLIN")]
    public void Sin_tildes_no_hay_diferencia(string texto) => Assert.Same(Medellin, Assert.Single(Ruta(texto)));

    [Fact]
    public void El_nombre_tiene_que_ser_el_del_catalogo_con_su_puntuacion_y_sin_tildes_ni_mayusculas()
    {
        Assert.Same(Bogota, Assert.Single(Ruta("Bogotá, D.C.")));
        Assert.Empty(Ruta("Bogota"));   // un nombre distinto no se adivina: la línea debe traer el municipio
    }

    [Theory]
    [InlineData("Cali", "CALI")]
    [InlineData("Iza", "IZA")]
    [InlineData("Bello", "BELLO")]
    public void Una_ciudad_nunca_trae_el_municipio_cuyo_nombre_la_contiene_ni_al_reves(string texto, string esperado) =>
        Assert.Equal(esperado, Assert.Single(Ruta(texto)).Municipio);

    [Theory]
    [InlineData("Manizal")]        // contenido en «MANIZALES»
    [InlineData("Calixto")]        // contenido en «SAN CALIXTO»
    [InlineData("Pueblo")]
    [InlineData("Bogota Cundinamarca")]
    [InlineData("")]
    [InlineData("   ")]
    public void Un_texto_que_no_es_el_nombre_completo_no_resuelve_ningun_municipio(string texto) => Assert.Empty(Ruta(texto));

    [Fact]
    public void Si_hay_de_Colombia_no_se_mezclan_los_de_Ecuador_o_Venezuela_con_el_mismo_nombre() =>
        Assert.Same(Cartagena, Assert.Single(Ruta("Cartagena de Indias")));

    [Fact]
    public void Un_nombre_repetido_entre_departamentos_devuelve_todos_y_no_hay_un_DANE_unico()
    {
        var armenias = Ruta("Armenia");

        Assert.Equal(2, armenias.Count);
        Assert.Null(clsMunicipioDeLinea.DaneUnico(armenias));
        Assert.Equal("63001000", clsMunicipioDeLinea.DaneUnico(Ruta("Armenia", ArmeniaQuindio.Id)));
        Assert.Null(clsMunicipioDeLinea.DaneUnico([]));
    }

    // ---------------------------------------------------------------- las etapas de búsqueda en SAP

    private static string[] Codigos(IReadOnlyList<string> c) => c.Order().ToArray();

    [Fact]
    public void Primero_la_tarifa_directa_y_despues_la_de_zona()
    {
        var etapas = clsMunicipioDeLinea.EtapasSap([Bogota], [Medellin]);

        Assert.Equal(2, etapas.Count);
        Assert.Equal(new[] { "ZC_BOGOTA" }, Codigos(etapas[0].Origenes));
        Assert.Equal(new[] { "ZC_MEDELLIN" }, Codigos(etapas[0].Destinos));
        Assert.Equal(new[] { "ZC_BOGOTA", "ZTC_BOGOTA" }, Codigos(etapas[1].Origenes));
        Assert.Equal(new[] { "ZC_MEDELLIN", "ZTC_VABURRA" }, Codigos(etapas[1].Destinos));
        Assert.StartsWith("directa", etapas[0].Criterio);
        Assert.StartsWith("zonas", etapas[1].Criterio);
    }

    [Theory]
    [InlineData("Iza")]
    [InlineData("San Calixto")]
    [InlineData("California")]
    [InlineData("Pueblo Bello")]
    public void Un_municipio_sin_codigos_SAP_no_busca_nada_y_no_trae_las_tarifas_de_otro(string origen) =>
        Assert.Empty(clsMunicipioDeLinea.EtapasSap(Ruta(origen), [Bogota]));

    [Theory]
    [InlineData("Manizales", "ZC_MANIZALES", "ZTC_MANIZALES")]
    [InlineData("Bello", "ZC_BELLO", "ZTC_VABURRA")]
    [InlineData("Cota", "ZC_COTA", "ZTC_BOGOTA")]
    [InlineData("Cartagena de Indias", "ZC_CARTAGENA", "ZTC_CARTAGENA")]
    public void Manizales_Bello_Cota_y_Cartagena_buscan_con_sus_propios_codigos(string texto, string ciudad, string zona)
    {
        var etapas = clsMunicipioDeLinea.EtapasSap(Ruta(texto), [Bogota]);

        Assert.Equal(new[] { ciudad }, Codigos(etapas[0].Origenes));
        Assert.Contains(zona, etapas[1].Origenes);
    }

    [Fact]
    public void Armenia_del_Quindio_usa_su_codigo_y_no_el_de_la_de_Antioquia()
    {
        var etapas = clsMunicipioDeLinea.EtapasSap(Ruta("Armenia", ArmeniaQuindio.Id), [Bogota]);

        Assert.Equal(new[] { "ZC_ARMENIA" }, Codigos(etapas[0].Origenes));
        Assert.DoesNotContain(etapas, e => e.Origenes.Contains("ZC_ARMENIA (ANT)"));
    }

    [Fact]
    public void Un_municipio_con_solo_la_ciudad_no_tiene_etapa_de_zona()
    {
        var soloCiudad = M("SOLO CIUDAD", "ZC_SOLOCIUDAD", null);
        var otraSoloCiudad = M("OTRA SOLO CIUDAD", "ZC_OTRA", null);

        var etapas = clsMunicipioDeLinea.EtapasSap([soloCiudad], [otraSoloCiudad]);

        Assert.StartsWith("directa", Assert.Single(etapas).Criterio);
    }

    [Fact]
    public void Un_municipio_solo_con_zona_busca_solo_por_zona()
    {
        var soloZona = M("SOLO ZONA", null, "ZTC_SOLOZONA");

        var etapas = clsMunicipioDeLinea.EtapasSap([soloZona], [Bogota]);

        var etapa = Assert.Single(etapas);
        Assert.StartsWith("zonas", etapa.Criterio);
        Assert.Equal(new[] { "ZTC_SOLOZONA" }, Codigos(etapa.Origenes));
    }

    [Fact]
    public void Si_el_origen_o_el_destino_no_resuelven_no_hay_etapas()
    {
        Assert.Empty(clsMunicipioDeLinea.EtapasSap([], [Bogota]));
        Assert.Empty(clsMunicipioDeLinea.EtapasSap([Bogota], []));
    }

    // ---------------------------------------------------------------- nombre repetido entre municipios

    [Fact]
    public void Un_nombre_de_varios_municipios_con_codigos_distintos_es_ambiguo()
    {
        Assert.True(clsMunicipioDeLinea.EsAmbiguo(Ruta("Armenia")));   // Quindío y Antioquia
    }

    [Fact]
    public void Un_municipio_solo_o_ninguno_no_es_ambiguo()
    {
        Assert.False(clsMunicipioDeLinea.EsAmbiguo(Ruta("Medellín")));
        Assert.False(clsMunicipioDeLinea.EsAmbiguo(Ruta("Un lugar que no existe")));
    }

    [Fact]
    public void Dos_filas_con_el_mismo_codigo_no_son_ambiguas_y_el_id_de_la_linea_quita_la_ambiguedad()
    {
        var repetido = M("CALI", null, null, "76001000");
        Assert.False(clsMunicipioDeLinea.EsAmbiguo([Cali, repetido]));
        Assert.False(clsMunicipioDeLinea.EsAmbiguo(Ruta("Armenia", ArmeniaQuindio.Id)));
    }
}
