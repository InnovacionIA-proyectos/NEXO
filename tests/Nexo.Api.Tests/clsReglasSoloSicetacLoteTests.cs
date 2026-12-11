using System.Net;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Domain.Costeo.Entidades;

namespace Nexo.Api.Tests;

/// <summary>
/// Reglas Solo SICE-TAC: el lote que crea las ya verificadas por el front, la importación de Excel, que rechaza un origen o destino que no sea un código
/// DANE del catálogo de municipios (una regla con «Cartagena» escrito como texto se creaba y nunca aplicaba a ninguna línea), y la exportación con nombres.
/// El catálogo de vehículos de SAP es de mentira; las reglas que cada prueba necesita las siembra ella y las borra al terminar.
/// </summary>
[Collection("api")]
public class clsReglasSoloSicetacLoteTests(clsApiFixture fx)
{
    private const string Lote = "/api/reglas-solo-sicetac/lote";
    private const string Importar = "/api/reglas-solo-sicetac/importar-excel";
    private const string Vehiculo = "3S3";

    /// <summary>El catálogo de vehículos de NEXO (<c>tbl_mapeo_vehiculo_tarifario</c>): las reglas se validan contra él, no contra el de SAP.</summary>
    private sealed class NexoDeMentira : IVehiculosNexoPort
    {
        public Task<IReadOnlyList<clsCodigoVehiculoNexo>> ListarCodigosAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<clsCodigoVehiculoNexo>>([new(Vehiculo, Vehiculo), new("2L3", "2L3"), new("C2", "Sencillo"), new("3S2", "3S2")]);

        public Task<IReadOnlyList<string>> ListarCarroceriasOficialesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<clsCarroceriaDelCatalogo>> ListarCatalogoDeCarroceriasAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<clsCarroceriaDelCatalogo>>([]);
    }

    private HttpClient Cliente(string rol)
    {
        var fabrica = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IVehiculosNexoPort>();
            s.AddSingleton<IVehiculosNexoPort>(new NexoDeMentira());
        }));
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add(clsTestAuthHandler.RoleHeader, rol);
        return c;
    }

    /// <summary>Tres municipios de Colombia con código DANE de nivel municipio; ninguna regla entre ellos con el vehículo de prueba.</summary>
    private (string A, string B, string C) Municipios() => fx.WithDb(db =>
    {
        var dane = db.Municipios.Where(m => m.Pais == "CO" && m.CodigoDane.EndsWith("000") && m.CodigoDane.StartsWith("0"))
            .OrderBy(m => m.Id).Select(m => m.CodigoDane).Skip(10).Take(3).ToList();
        db.ReglasSoloSicetac.Where(r => dane.Contains(r.Origen) && r.TipoVehiculo == Vehiculo).ExecuteDelete();
        return (dane[0], dane[1], dane[2]);
    });

    private void Sembrar(string origen, string destino, string vehiculo = Vehiculo) => fx.WithDb(db =>
    {
        db.ReglasSoloSicetac.Add(new clsReglaSoloSicetac { Origen = origen, Destino = destino, TipoVehiculo = vehiculo });
        return db.SaveChanges();
    });

    private int Cuantas(string origen, string destino) =>
        fx.WithDb(db => db.ReglasSoloSicetac.Count(r => r.Origen == origen && r.Destino == destino));

    private void Limpiar(params string[] origenes) =>
        fx.WithDb(db => db.ReglasSoloSicetac.Where(r => origenes.Contains(r.Origen)).ExecuteDelete());

    private static HttpContent Excel(string[] encabezados, params string[][] filas)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Reglas");
        for (var c = 0; c < encabezados.Length; c++) ws.Cell(1, c + 1).Value = encabezados[c];
        for (var f = 0; f < filas.Length; f++)
            for (var c = 0; c < filas[f].Length; c++) ws.Cell(f + 2, c + 1).Value = filas[f][c];
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        var contenido = new MultipartFormDataContent();
        var parte = new ByteArrayContent(ms.ToArray());
        parte.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        contenido.Add(parte, "archivo", "reglas.xlsx");
        return contenido;
    }

    // ---------------------------------------------------------------- lote

    [Fact]
    public async Task El_lote_crea_las_validas_y_reporta_las_omitidas_con_su_posicion_y_motivo()
    {
        var (a, b, c) = Municipios();
        Sembrar(b, c);
        try
        {
            var resp = await Cliente("AdminTarifas").PostJson(Lote, new object[]
            {
                new { origenDane = a, destinoDane = b, tipoVehiculo = Vehiculo },            // 1: válida
                new { origenDane = b, destinoDane = c, tipoVehiculo = Vehiculo },            // 2: ya existe
                new { origenDane = "99999999", destinoDane = b, tipoVehiculo = Vehiculo },   // 3: origen que no existe
                new { origenDane = a, destinoDane = "Cartagena", tipoVehiculo = Vehiculo },  // 4: destino con texto
                new { origenDane = a, destinoDane = c, tipoVehiculo = "NOEXISTE" },          // 5: vehículo no válido
                new { origenDane = a, destinoDane = b, tipoVehiculo = Vehiculo },            // 6: repetida en el mismo envío
                new { origenDane = a, destinoDane = "", tipoVehiculo = Vehiculo },           // 7: incompleta
            });

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var dto = await resp.Json();
            Assert.Equal(1, dto.GetProperty("creadas").GetInt32());
            var omitidas = dto.GetProperty("omitidas").EnumerateArray().ToDictionary(o => o.GetProperty("fila").GetInt32(), o => o.GetProperty("motivo").GetString()!);
            Assert.Equal(new[] { 2, 3, 4, 5, 6, 7 }, omitidas.Keys.Order().ToArray());
            Assert.Contains("Ya existe", omitidas[2]);
            Assert.Contains("El origen '99999999' no es un código DANE", omitidas[3]);
            Assert.Contains("El destino 'Cartagena' no es un código DANE", omitidas[4]);
            Assert.Contains("no es un tipo de vehículo", omitidas[5]);
            Assert.Contains("Ya existe", omitidas[6]);
            Assert.Contains("obligatorios", omitidas[7]);
            Assert.Equal(1, Cuantas(a, b));
        }
        finally { Limpiar(a, b); }
    }

    [Fact]
    public async Task El_lote_completa_con_ceros_un_codigo_que_Excel_dejo_sin_el_cero_inicial()
    {
        var (a, b, _) = Municipios();
        try
        {
            var resp = await Cliente("AdminTarifas").PostJson(Lote, new object[]
            {
                new { origenDane = a.TrimStart('0'), destinoDane = b.TrimStart('0'), tipoVehiculo = Vehiculo.ToLowerInvariant() },
            });

            Assert.Equal(1, (await resp.Json()).GetProperty("creadas").GetInt32());
            Assert.Equal(1, Cuantas(a, b));
        }
        finally { Limpiar(a, b); }
    }

    [Fact]
    public async Task Un_lote_vacio_o_demasiado_grande_es_400()
    {
        var c = Cliente("AdminTarifas");

        var vacio = await c.PostJson(Lote, Array.Empty<object>());
        Assert.Equal(("REGLAS_REQUERIDAS", HttpStatusCode.BadRequest), (await vacio.ErrorCode(), vacio.StatusCode));

        var grande = await c.PostJson(Lote, Enumerable.Range(0, 1001).Select(_ => new { origenDane = "05001000", destinoDane = "11001000", tipoVehiculo = Vehiculo }).ToArray());
        Assert.Equal(("DEMASIADAS_REGLAS", HttpStatusCode.BadRequest), (await grande.ErrorCode(), grande.StatusCode));
    }

    [Theory]
    [InlineData("Comercial")]
    [InlineData("LiderProceso")]
    public async Task El_lote_con_un_rol_no_autorizado_es_403(string rol)
    {
        var resp = await Cliente(rol).PostJson(Lote, new object[] { new { origenDane = "05001000", destinoDane = "11001000", tipoVehiculo = Vehiculo } });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    // ---------------------------------------------------------------- importar-excel

    [Fact]
    public async Task Importar_una_regla_con_Cartagena_escrito_como_texto_se_rechaza_con_la_fila_y_el_valor()
    {
        var (a, b, _) = Municipios();
        try
        {
            var resp = await Cliente("AdminTarifas").PostAsync(Importar, Excel(
                ["ORIGEN", "DESTINO", "TIPO VEHICULO"],
                ["Cartagena", b, Vehiculo],
                [a, "Medellín", Vehiculo],
                [a, b, Vehiculo]));

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var dto = await resp.Json();
            Assert.Equal((3, 1, 0, 2), (dto.GetProperty("filas").GetInt32(), dto.GetProperty("creadas").GetInt32(), dto.GetProperty("duplicadas").GetInt32(), dto.GetProperty("invalidas").GetInt32()));
            var errores = dto.GetProperty("errores").EnumerateArray().Select(e => e.GetString()!).ToList();
            Assert.Contains("Fila 2: el origen 'Cartagena' no es un código DANE del catálogo de municipios.", errores);
            Assert.Contains("Fila 3: el destino 'Medellín' no es un código DANE del catálogo de municipios.", errores);
            Assert.Equal(1, Cuantas(a, b));
        }
        finally { Limpiar(a, b); }
    }

    [Fact]
    public async Task Importar_con_las_columnas_de_la_exportacion_lee_los_codigos_y_no_los_nombres()
    {
        var (a, b, _) = Municipios();
        try
        {
            var resp = await Cliente("AdminTarifas").PostAsync(Importar, Excel(
                ["Origen", "Departamento origen", "Código DANE origen", "Destino", "Departamento destino", "Código DANE destino", "Tipo de vehículo"],
                ["Un nombre cualquiera", "Un departamento", a, "Otro nombre", "Otro departamento", b, Vehiculo]));

            var dto = await resp.Json();
            Assert.Equal(1, dto.GetProperty("creadas").GetInt32());
            Assert.Equal(0, dto.GetProperty("invalidas").GetInt32());
            Assert.Equal(1, Cuantas(a, b));
        }
        finally { Limpiar(a, b); }
    }

    // ---------------------------------------------------------------- exportar y plantilla

    [Fact]
    public async Task La_exportacion_trae_el_municipio_el_departamento_y_el_codigo_y_se_reimporta_sin_crear_nada_nuevo()
    {
        var (a, b, _) = Municipios();
        Sembrar(a, b);
        try
        {
            var admin = Cliente("AdminTarifas");
            var export = await admin.GetAsync("/api/reglas-solo-sicetac/exportar-excel");
            var bytes = await export.Content.ReadAsByteArrayAsync();

            using var wb = new XLWorkbook(new MemoryStream(bytes));
            var ws = wb.Worksheets.First();
            Assert.Equal(
                new[] { "Origen", "Departamento origen", "Código DANE origen", "Destino", "Departamento destino", "Código DANE destino", "Tipo de vehículo" },
                ws.Row(1).CellsUsed().Select(c => c.GetString()).ToArray());
            var fila = ws.RowsUsed().Skip(1).First(r => r.Cell(3).GetString() == a && r.Cell(6).GetString() == b);
            var (nombreA, departamentoA) = fx.WithDb(db => db.Municipios.Where(m => m.CodigoDane == a && m.Pais == "CO").Select(m => new ValueTuple<string, string>(m.Municipio, m.Departamento)).First());
            Assert.Equal((nombreA, departamentoA), (fila.Cell(1).GetString(), fila.Cell(2).GetString()));
            Assert.Equal(Vehiculo, fila.Cell(7).GetString());
            Assert.Equal(XLDataType.Text, fila.Cell(3).DataType);   // el cero inicial no se pierde

            var multipart = new MultipartFormDataContent();
            multipart.Add(new ByteArrayContent(bytes), "archivo", "reglas.xlsx");
            var reimportada = await (await admin.PostAsync(Importar, multipart)).Json();
            Assert.Equal(0, reimportada.GetProperty("creadas").GetInt32());
            Assert.Equal(0, reimportada.GetProperty("invalidas").GetInt32());
            Assert.Equal(1, Cuantas(a, b));
        }
        finally { Limpiar(a, b); }
    }

    [Fact]
    public async Task La_plantilla_descargada_trae_las_siete_columnas_y_una_fila_de_ejemplo_con_codigos_DANE()
    {
        var resp = await Cliente("AdminTarifas").GetAsync("/api/reglas-solo-sicetac/plantilla-excel");

        using var wb = new XLWorkbook(new MemoryStream(await resp.Content.ReadAsByteArrayAsync()));
        var ws = wb.Worksheets.First();
        Assert.Equal(7, ws.Row(1).CellsUsed().Count());
        Assert.Equal("Código DANE origen", ws.Cell(1, 3).GetString());
        Assert.Equal("05001000", ws.Cell(2, 3).GetString());
        Assert.Equal("11001000", ws.Cell(2, 6).GetString());
    }
}
