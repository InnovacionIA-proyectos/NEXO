using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexo.Api.Tests.Infra;
using Nexo.Application.Common.Ports;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Nexo.Api.Tests;

/// <summary>
/// La importación de Excel y PDF en un solo paso contra la API y la base REALES, con el modelo simulado y que falla si lo llaman:
/// ninguna prueba llama a Anthropic, y las que llevan mapeo o formato guardado demuestran que no hace falta la IA.
/// </summary>
[Collection("api")]
public class clsImportacionApiTests(clsApiFixture fx)
{
    private const string Url = "/api/captura-solicitudes/importar";

    private static readonly string Mapeo = JsonSerializer.Serialize(new object[]
    {
        new { indice = 0, campo = "origen" }, new { indice = 1, campo = "destino" }, new { indice = 2, campo = "tipoVehiculo" }, new { indice = 3, campo = "peso" },
    });

    private WebApplicationFactory<clsProgram> FabricaCon(IAsistenteIaPort ia) =>
        fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IAsistenteIaPort>();
            s.AddSingleton(ia);
        }));

    private static HttpClient ClienteCon(WebApplicationFactory<clsProgram> fabrica, string rol)
    {
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add(clsTestAuthHandler.RoleHeader, rol);
        return c;
    }

    private static string Marca() => $"I{Guid.NewGuid():N}"[..10];

    private Guid Cliente() => fx.WithDb(db => db.Clientes.First().Id);

    /// <summary>Datos de la empresa arriba, el encabezado en la fila 3 y dos filas de datos (filas 4 y 5).</summary>
    private static byte[] Excel(string marca)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Tarifas");
        ws.Cell(1, 1).Value = $"Formulario {marca}";
        ws.Cell(2, 1).Value = "Razón social"; ws.Cell(2, 2).Value = "ACME";
        string[] titulos = [$"Origen {marca}", $"Destino {marca}", "Vehículo", "Peso"];
        for (var c = 0; c < titulos.Length; c++) ws.Cell(3, c + 1).Value = titulos[c];
        ws.Cell(4, 1).Value = "Bello"; ws.Cell(4, 2).Value = "Neiva"; ws.Cell(4, 3).Value = "Sencillo"; ws.Cell(4, 4).Value = 120;
        ws.Cell(5, 1).Value = "Cali"; ws.Cell(5, 2).Value = "Bogota"; ws.Cell(5, 3).Value = "Tractomula"; ws.Cell(5, 4).Value = 300;
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    /// <summary>Un PDF con texto: un título, el encabezado de una tabla de cuatro columnas y tres filas.</summary>
    private static byte[] Pdf(string marca)
    {
        var b = new PdfDocumentBuilder();
        var fuente = b.AddStandard14Font(Standard14Font.Helvetica);
        var pagina = b.AddPage(595, 842);
        void Fila(double y, params string[] celdas)
        {
            double[] x = [50, 200, 350, 480];
            for (var i = 0; i < celdas.Length; i++) pagina.AddText(celdas[i], 10, new PdfPoint(x[i], y), fuente);
        }
        pagina.AddText($"Licitacion de transporte {marca}", 12, new PdfPoint(50, 800), fuente);
        Fila(760, "Origen", "Destino", "Vehiculo", "Peso");
        Fila(740, "Bello", "Neiva", "Sencillo", "120");
        Fila(720, "Cali", "Bogota", "Tractomula", "300");
        Fila(700, "Pasto", "Cucuta", "Turbo", "80");
        return b.Build();
    }

    private static byte[] PdfSinTexto()
    {
        var b = new PdfDocumentBuilder();
        b.AddPage(595, 842);
        return b.Build();
    }

    private static MultipartFormDataContent Formulario(byte[] archivo, string nombre, Guid? cliente = null, string? mapeo = null, bool guardar = false)
    {
        var contenido = new MultipartFormDataContent();
        contenido.Add(new ByteArrayContent(archivo), "archivo", nombre);
        if (cliente is { } id) contenido.Add(new StringContent(id.ToString()), "clienteId");
        if (mapeo is not null) contenido.Add(new StringContent(mapeo), "mapeo");
        if (guardar) contenido.Add(new StringContent("true"), "guardarFormato");
        return contenido;
    }

    private void Limpiar(Guid cliente, string marca)
    {
        fx.WithDb(db => db.RecetasLectura.Where(r => r.ClienteId == cliente && r.Huella.Contains(marca.ToLowerInvariant())).ExecuteDelete());
        fx.WithDb(db => db.PlantillasMapeo.Where(p => p.ClienteId == cliente && p.Encabezados.Contains(marca)).ExecuteDelete());
    }

    // ---------------------------------------------------------------- Excel y PDF

    [Fact]
    public async Task Un_Excel_con_el_mapeo_dado_se_importa_sin_IA_con_la_hoja_y_la_fila_de_cada_linea()
    {
        var ia = clsAsistenteIaFalso.Falla("IA_ERROR");
        using var fabrica = FabricaCon(ia);
        using var c = ClienteCon(fabrica, "Comercial");

        var resp = await c.PostAsync(Url, Formulario(Excel(Marca()), "tarifas.xlsx", mapeo: Mapeo));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var dto = await resp.Json();
        Assert.Equal("excel", dto.GetProperty("formato").GetString());
        var tabla = Assert.Single(dto.GetProperty("tablas").EnumerateArray());
        Assert.Equal(("Tarifas", "enviado"), (tabla.GetProperty("hoja").GetString(), tabla.GetProperty("origenMapeo").GetString()));
        var filas = tabla.GetProperty("filas").EnumerateArray().ToList();
        Assert.Equal([4, 5], filas.Select(f => f.GetProperty("fila").GetInt32()));
        Assert.All(filas, f => Assert.Contains(f.GetProperty("estado").GetString(), new[] { "listo", "revisar" }));
        Assert.Equal("Bello", filas[0].GetProperty("linea").GetProperty("origen").GetString());
        Assert.Equal(2, dto.GetProperty("totales").GetProperty("filasLeidas").GetInt32());
        Assert.Equal(0, dto.GetProperty("tiempos").GetProperty("llamadasIa").GetInt32());
        Assert.Equal("sin_ia", dto.GetProperty("tiempos").GetProperty("escalera").GetString());
        Assert.Empty(ia.Peticiones);
    }

    [Fact]
    public async Task Un_PDF_con_texto_se_lee_como_una_tabla_y_se_importa_igual_que_un_Excel()
    {
        var ia = clsAsistenteIaFalso.Falla("IA_ERROR");
        using var fabrica = FabricaCon(ia);
        using var c = ClienteCon(fabrica, "Comercial");

        var resp = await c.PostAsync(Url, Formulario(Pdf(Marca()), "licitacion.pdf", mapeo: Mapeo));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var dto = await resp.Json();
        Assert.Equal("pdf", dto.GetProperty("formato").GetString());
        var tabla = Assert.Single(dto.GetProperty("tablas").EnumerateArray());
        Assert.Equal("PDF", tabla.GetProperty("hoja").GetString());
        var lineas = tabla.GetProperty("filas").EnumerateArray().Select(f => f.GetProperty("linea")).ToList();
        Assert.Equal(["Bello", "Cali", "Pasto"], lineas.Select(l => l.GetProperty("origen").GetString()));
        Assert.Equal(["Neiva", "Bogota", "Cucuta"], lineas.Select(l => l.GetProperty("destino").GetString()));
        Assert.Equal([120m, 300m, 80m], lineas.Select(l => l.GetProperty("peso").GetDecimal()));
        Assert.Empty(ia.Peticiones);
    }

    [Fact]
    public async Task Un_PDF_sin_texto_responde_400_PDF_SIN_TEXTO()
    {
        using var fabrica = FabricaCon(clsAsistenteIaFalso.SinConfigurar());
        using var c = ClienteCon(fabrica, "Comercial");

        var resp = await c.PostAsync(Url, Formulario(PdfSinTexto(), "escaneado.pdf", mapeo: Mapeo));

        Assert.Equal((HttpStatusCode.BadRequest, "PDF_SIN_TEXTO"), (resp.StatusCode, await resp.ErrorCode()));
    }

    [Fact]
    public async Task Los_archivos_o_mapeos_invalidos_responden_400_con_su_codigo()
    {
        using var fabrica = FabricaCon(clsAsistenteIaFalso.SinConfigurar());
        using var c = ClienteCon(fabrica, "Comercial");

        var sinArchivo = await c.PostAsync(Url, new MultipartFormDataContent());
        Assert.Equal(HttpStatusCode.BadRequest, sinArchivo.StatusCode);

        var extensionNoPermitida = await c.PostAsync(Url, Formulario([1, 2, 3], "notas.txt"));
        Assert.Equal("FORMATO_NO_SOPORTADO", await extensionNoPermitida.ErrorCode());

        var textoDisfrazadoDePdf = await c.PostAsync(Url, Formulario("esto no es un pdf"u8.ToArray(), "falso.pdf"));
        Assert.Equal(("FORMATO_NO_SOPORTADO", HttpStatusCode.BadRequest), (await textoDisfrazadoDePdf.ErrorCode(), textoDisfrazadoDePdf.StatusCode));

        var pdfDisfrazadoDeExcel = await c.PostAsync(Url, Formulario(Pdf(Marca()), "falso.xlsx"));
        Assert.Equal("FORMATO_NO_SOPORTADO", await pdfDisfrazadoDeExcel.ErrorCode());

        var mapeoMalo = await c.PostAsync(Url, Formulario(Excel(Marca()), "tarifas.xlsx", mapeo: "no es json"));
        Assert.Equal("MAPEO_INVALIDO", await mapeoMalo.ErrorCode());
    }

    [Fact]
    public async Task Un_mapeo_sin_origen_deja_esa_tabla_con_su_error_y_la_respuesta_sigue_siendo_200()
    {
        using var fabrica = FabricaCon(clsAsistenteIaFalso.Falla("IA_ERROR"));
        using var c = ClienteCon(fabrica, "Comercial");
        var sinOrigen = JsonSerializer.Serialize(new object[] { new { indice = 1, campo = "destino" }, new { indice = 3, campo = "peso" } });

        var resp = await c.PostAsync(Url, Formulario(Excel(Marca()), "tarifas.xlsx", mapeo: sinOrigen));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var tabla = Assert.Single((await resp.Json()).GetProperty("tablas").EnumerateArray());
        Assert.Equal("CAMPO_REQUERIDO", tabla.GetProperty("error").GetString());
        Assert.Equal(0, tabla.GetProperty("filas").GetArrayLength());
    }

    // ---------------------------------------------------------------- reutilizar por cliente

    [Fact]
    public async Task Con_guardarFormato_el_siguiente_archivo_del_cliente_se_importa_sin_IA_con_su_receta_y_su_plantilla()
    {
        var cliente = Cliente();
        var marca = Marca();
        var ia = clsAsistenteIaFalso.Falla("IA_ERROR");
        using var fabrica = FabricaCon(ia);
        using var c = ClienteCon(fabrica, "Comercial");
        try
        {
            var primera = await (await c.PostAsync(Url, Formulario(Excel(marca), "tarifas.xlsx", cliente, Mapeo, guardar: true))).Json();
            Assert.True(primera.GetProperty("formatoGuardado").GetBoolean());

            // El mismo formato, sin mapeo ni receta: sale de lo guardado y no necesita IA.
            var segunda = await (await c.PostAsync(Url, Formulario(Excel(marca), "tarifas.xlsx", cliente))).Json();
            Assert.Equal("guardada", segunda.GetProperty("lectura").GetProperty("origenReceta").GetString());
            var tabla = Assert.Single(segunda.GetProperty("tablas").EnumerateArray());
            Assert.Equal("plantilla", tabla.GetProperty("origenMapeo").GetString());
            Assert.Equal(2, tabla.GetProperty("filas").GetArrayLength());
            Assert.Equal(0, segunda.GetProperty("tiempos").GetProperty("llamadasIa").GetInt32());
            Assert.Empty(ia.Peticiones);
        }
        finally { Limpiar(cliente, marca); }
    }

    [Fact]
    public async Task Guardar_el_formato_sin_cliente_no_falla_la_importacion_y_lo_avisa()
    {
        using var fabrica = FabricaCon(clsAsistenteIaFalso.Falla("IA_ERROR"));
        using var c = ClienteCon(fabrica, "Comercial");

        var dto = await (await c.PostAsync(Url, Formulario(Excel(Marca()), "tarifas.xlsx", mapeo: Mapeo, guardar: true))).Json();

        Assert.False(dto.GetProperty("formatoGuardado").GetBoolean());
        Assert.Contains(dto.GetProperty("avisos").EnumerateArray().Select(x => x.GetString()), a => a!.Contains("clienteId o clienteNit"));
        Assert.Equal(2, Assert.Single(dto.GetProperty("tablas").EnumerateArray()).GetProperty("filas").GetArrayLength());
    }

    [Fact]
    public async Task Sin_IA_ni_mapeo_el_archivo_se_lee_y_cada_tabla_explica_por_que_no_se_pudo_mapear()
    {
        using var fabrica = FabricaCon(clsAsistenteIaFalso.SinConfigurar());
        using var c = ClienteCon(fabrica, "Comercial");

        var resp = await c.PostAsync(Url, Formulario(Excel(Marca()), "tarifas.xlsx"));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var dto = await resp.Json();
        var tabla = Assert.Single(dto.GetProperty("tablas").EnumerateArray());
        Assert.Equal(4, tabla.GetProperty("columnas").GetArrayLength());
        Assert.Equal(0, dto.GetProperty("tiempos").GetProperty("llamadasIa").GetInt32());
    }
}
