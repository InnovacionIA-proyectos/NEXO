using System.Net;
using System.Net.Http.Json;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Biblioteca.DTOs;
using Nexo.Application.CasosDeUso.BibliotecaSapHistorico.DTOs;
using Nexo.Infrastructure.BibliotecaSapHistorico.Adaptadores;
using Nexo.Infrastructure.External;

namespace Nexo.Api.Tests.Biblioteca;

/// <summary>
/// Filtros de origen y destino de la Biblioteca. La parte de la consulta se prueba sobre datos en memoria (la comparación es exacta, nunca «contiene»);
/// las de la API contra la base real se saltan, diciendo por qué, si el entorno no tiene el histórico SAP o la matriz SICE-TAC reales.
/// </summary>
[Collection("api")]
public class clsFiltroDeRutaSapTests(clsApiFixture fx)
{
    private static clsSapTarifaPlaza Tarifa(int id, string origen, string destino) =>
        new() { Id = id, Origen = origen, Destino = destino, Valor = "1", TipoVehiculo = "", TipoCarroseria = "" };

    private static readonly List<clsSapTarifaPlaza> Tarifas =
    [
        Tarifa(1, "ZC_MANIZALES", "ZC_BOGOTA"),
        Tarifa(2, "ZC_IZA", "ZC_BOGOTA"),
        Tarifa(3, "ZTC_BOGOTA", "ZC_MEDELLIN"),
        Tarifa(4, "ZC_BOGOTA", "ZTC_VABURRA"),
        Tarifa(5, "ZC_BOGOTA", "ZC_MEDELLIN"),
        Tarifa(6, "ZC_MEDELLIN", "ZC_BOGOTA"),
        Tarifa(7, "ZC_CALI", "ZC_BOGOTA"),
    ];

    private static int[] Ids(IReadOnlyList<string>? origenes, IReadOnlyList<string>? destinos) =>
        clsSapHistoricoAdapter.FiltrarPorRuta(Tarifas.AsQueryable(), origenes, destinos).Select(t => t.Id).Order().ToArray();

    [Fact]
    public void Bogota_a_Medellin_trae_las_directas_y_las_de_zona_y_nada_mas()
    {
        var ids = Ids(["ZC_BOGOTA", "ZTC_BOGOTA"], ["ZC_MEDELLIN", "ZTC_VABURRA"]);

        Assert.Equal(new[] { 3, 4, 5 }, ids);
    }

    [Fact]
    public void Con_solo_el_origen_salen_las_que_salen_de_esa_ciudad_y_no_las_que_llegan()
    {
        Assert.Equal(new[] { 3, 4, 5 }, Ids(["ZC_BOGOTA", "ZTC_BOGOTA"], null));
    }

    [Fact]
    public void Con_solo_el_destino_salen_las_que_llegan_a_esa_ciudad()
    {
        Assert.Equal(new[] { 1, 2, 6, 7 }, Ids(null, ["ZC_BOGOTA"]));
    }

    [Fact]
    public void Una_ciudad_no_trae_las_tarifas_de_otra_cuyo_nombre_la_contiene()
    {
        // «IZA» está dentro de «MANIZALES»: con comparación exacta no se mezclan.
        Assert.Equal(new[] { 2 }, Ids(["ZC_IZA"], null));
        Assert.Equal(new[] { 1 }, Ids(["ZC_MANIZALES"], null));
    }

    [Fact]
    public void Un_municipio_sin_codigos_SAP_no_trae_nada_y_sin_filtro_trae_todo()
    {
        Assert.Empty(Ids([], null));
        Assert.Equal(Tarifas.Count, Ids(null, null).Length);
    }

    // ---------------------------------------------------------------- contra las bases reales

    private async Task<clsSapHistoricoResultDto> Sap(string ruta, string query)
    {
        var resp = await fx.Client("Comercial").GetAsync($"{ruta}?{query}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<clsSapHistoricoResultDto>())!;
    }

    private (int Bogota, int Medellin) Municipios() => fx.WithDb(db =>
    {
        int Id(string codigo) => db.Municipios.Where(m => m.CodigoDane == codigo && m.Pais == "CO").Select(m => m.Id).First();
        return (Id("11001000"), Id("05001000"));
    });

    [clsHechoConHistoricoSapReal(20)]
    public async Task El_historico_filtrado_de_Bogota_a_Medellin_solo_trae_codigos_de_esas_dos_ciudades()
    {
        var (bogota, medellin) = Municipios();
        var codigos = fx.WithDb(db => db.Municipios.Where(m => m.Id == bogota || m.Id == medellin).Select(m => new { m.Id, m.NombreTarifasPlaza, m.ZonaTarificacion }).ToList());
        var deBogota = codigos.Single(c => c.Id == bogota);
        var deMedellin = codigos.Single(c => c.Id == medellin);

        var resultado = await Sap("/api/biblioteca-sap-historico", $"origen={bogota}&destino={medellin}&top=200");

        Assert.All(resultado.Items, t =>
        {
            Assert.Contains(t.Origen, new[] { deBogota.NombreTarifasPlaza, deBogota.ZonaTarificacion });
            Assert.Contains(t.Destino, new[] { deMedellin.NombreTarifasPlaza, deMedellin.ZonaTarificacion });
            Assert.Equal(t.Origen.StartsWith("ZTC_") || t.Destino.StartsWith("ZTC_"), t.EsDeZona);
        });
    }

    [clsHechoConHistoricoSapReal(20)]
    public async Task La_plaza_filtrada_de_Bogota_a_Medellin_solo_trae_codigos_de_esas_dos_ciudades()
    {
        var (bogota, medellin) = Municipios();
        var codigos = fx.WithDb(db => db.Municipios.Where(m => m.Id == bogota || m.Id == medellin).Select(m => new { m.Id, m.NombreTarifasPlaza, m.ZonaTarificacion }).ToList());
        var deBogota = codigos.Single(c => c.Id == bogota);
        var deMedellin = codigos.Single(c => c.Id == medellin);

        var resultado = await Sap("/api/biblioteca-sap-plaza", $"origen={bogota}&destino={medellin}&top=200");

        Assert.All(resultado.Items, t =>
        {
            Assert.Contains(t.Origen, new[] { deBogota.NombreTarifasPlaza, deBogota.ZonaTarificacion });
            Assert.Contains(t.Destino, new[] { deMedellin.NombreTarifasPlaza, deMedellin.ZonaTarificacion });
        });
    }

    [Fact]
    public async Task Un_municipio_inexistente_en_origen_o_destino_responde_400()
    {
        // La validación va antes de consultar a SAP, así que no necesita la base real.
        var resp = await fx.Client("Comercial").GetAsync("/api/biblioteca-sap-plaza?origen=999999999");

        Assert.Equal((HttpStatusCode.BadRequest, "MUNICIPIO_NO_ENCONTRADO"), (resp.StatusCode, await resp.ErrorCode()));
    }

    [clsHechoConRutaSiceReal("5001000", "11001000", "3S3")]
    public async Task La_matriz_filtrada_de_Medellin_a_Bogota_solo_trae_esa_ruta_con_el_codigo_con_o_sin_cero_inicial()
    {
        foreach (var origen in new[] { "05001000", "5001000" })
        {
            var resp = await fx.Client("Comercial").GetAsync($"/api/biblioteca-sicetac?origen={origen}&destino=11001000&top=200");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var matriz = (await resp.Content.ReadFromJsonAsync<clsMatrizSicetacResultDto>())!;

            Assert.True(matriz.Total > 0);
            Assert.All(matriz.Items, i => Assert.Equal(("5001000", "11001000"), (i.Origen, i.Destino)));
        }
    }
}
