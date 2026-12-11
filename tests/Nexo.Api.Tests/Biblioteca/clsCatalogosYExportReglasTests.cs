using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Catalogos.Interfaces;

namespace Nexo.Api.Tests.Biblioteca;

/// <summary>
/// S5-HU-22.1/#288: tipos de vehículo sin los 5 casos especiales, ciudades visibles para todos los
/// roles válidos (no solo Comercial/Admin) y export de Reglas Solo-SICETAC que se edita y reimporta.
/// </summary>
[Collection("api")]
public class clsCatalogosYExportReglasTests
{
    private readonly clsApiFixture _fx;
    public clsCatalogosYExportReglasTests(clsApiFixture fx) => _fx = fx;

    private static readonly string[] CasosEspeciales =
        ["CNT20/Consolidado", "CNT20/Exclusivo", "CNT40/Consolidado", "CNT40/Exclusivo", "PBV 7500-8000"];

    private static readonly string[] RolesValidos =
        ["AdminBiblioteca", "AdminTarifas", "ServiciosLogisticos", "LiderProceso", "Comercial", "Admin"];

    // ------------------------------------------------------------------ tipos de vehículo

    [Fact]
    public async Task El_desplegable_de_tipos_de_vehiculo_ya_no_trae_los_5_casos_especiales()
    {
        var tipos = await _fx.Client("AdminTarifas").GetFromJsonAsync<JsonElement>("/api/catalogos/tipos-vehiculo");

        var codigos = tipos.EnumerateArray().Select(t => t.GetProperty("codigo").GetString()!).ToList();
        Assert.All(CasosEspeciales, c => Assert.DoesNotContain(c, codigos));
        Assert.All(tipos.EnumerateArray(), t => Assert.True(t.GetProperty("esCatalogoOficial").GetBoolean()));
    }

    // ------------------------------------------------------------------ ciudades por rol

    [Theory]
    [InlineData("/api/captura-solicitudes/ciudades?q=med")]
    [InlineData("/api/captura-solicitudes/departamentos")]
    [InlineData("/api/captura-solicitudes/municipios")]
    public async Task Las_ciudades_las_ve_cualquier_rol_valido_incluido_AdminBiblioteca(string url)
    {
        foreach (var rol in RolesValidos)
            Assert.Equal(HttpStatusCode.OK, (await _fx.Client(rol).GetAsync(url)).StatusCode);
    }

    [Theory]
    [InlineData("/api/captura-solicitudes/ciudades?q=med")]
    [InlineData("/api/captura-solicitudes/departamentos")]
    [InlineData("/api/captura-solicitudes/municipios")]
    public async Task Las_ciudades_siguen_exigiendo_estar_autenticado(string url) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _fx.Anon().GetAsync(url)).StatusCode);

    [Fact]
    public async Task Capturar_y_AnalizarExcel_siguen_siendo_solo_de_Comercial_y_Admin()
    {
        foreach (var rol in new[] { "AdminBiblioteca", "AdminTarifas", "ServiciosLogisticos", "LiderProceso" })
        {
            var cli = _fx.Client(rol);
            var capturar = await cli.PostJson("/api/captura-solicitudes", new { });
            var analizar = await cli.PostAsync("/api/captura-solicitudes/analizar-excel", new MultipartFormDataContent());
            Assert.Equal(HttpStatusCode.Forbidden, capturar.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, analizar.StatusCode);
        }
        // Comercial y Admin pasan la autorización (un cuerpo vacío da 400 de validación, no 403).
        foreach (var rol in new[] { "Comercial", "Admin" })
        {
            var cli = _fx.Client(rol);
            Assert.NotEqual(HttpStatusCode.Forbidden, (await cli.PostJson("/api/captura-solicitudes", new { })).StatusCode);
            Assert.NotEqual(HttpStatusCode.Forbidden, (await cli.PostAsync("/api/captura-solicitudes/analizar-excel", new MultipartFormDataContent())).StatusCode);
        }
    }

    [Fact] // revisado caso por caso: aprovisionamiento se queda para Comercial/Admin; clientes lo abren también los roles del Diccionario del cliente.
    public async Task Aprovisionamiento_no_cambia_de_roles_y_Clientes_lo_abren_los_roles_del_diccionario()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await _fx.Client("AdminBiblioteca").GetAsync("/api/captura-solicitudes/aprovisionamiento?levante=a&origen=b")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _fx.Client("AdminBiblioteca").GetAsync("/api/captura-solicitudes/clientes?q=a")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _fx.Client("Comercial").GetAsync("/api/captura-solicitudes/clientes?q=a")).StatusCode);
    }

    // ------------------------------------------------------------------ export de reglas

    private sealed class NexoDeMentira(string codigo) : IVehiculosNexoPort
    {
        public Task<IReadOnlyList<clsCodigoVehiculoNexo>> ListarCodigosAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<clsCodigoVehiculoNexo>>([new(codigo, codigo)]);

        public Task<IReadOnlyList<string>> ListarCarroceriasOficialesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<clsCarroceriaDelCatalogo>> ListarCatalogoDeCarroceriasAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<clsCarroceriaDelCatalogo>>([]);
    }

    private static HttpContent Multipart(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        var contenido = new MultipartFormDataContent();
        var parte = new ByteArrayContent(ms.ToArray());
        parte.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        contenido.Add(parte, "archivo", "reglas.xlsx");
        return contenido;
    }

    [Fact]
    public async Task El_export_de_reglas_trae_las_mismas_columnas_que_acepta_el_import_con_los_valores_guardados()
    {
        var resp = await _fx.Client("AdminTarifas").GetAsync("/api/reglas-solo-sicetac/exportar-excel");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.StartsWith("reglas-solo-sicetac-", resp.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        using var wb = new XLWorkbook(new MemoryStream(await resp.Content.ReadAsByteArrayAsync()));
        var ws = wb.Worksheets.First();
        Assert.Equal(
            new[] { "Origen", "Departamento origen", "Código DANE origen", "Destino", "Departamento destino", "Código DANE destino", "Tipo de vehículo" },
            ws.Row(1).CellsUsed().Select(c => c.GetString()).ToList());
        Assert.True(ws.RowsUsed().Count() > 1, "hay reglas reales cargadas");

        // El código DANE conserva su cero inicial (se escribe como texto, no número) y trae el nombre y el departamento: "05001000" = Medellín, Antioquia.
        var medellin = ws.RowsUsed().Skip(1).First(r => r.Cell(3).GetString() == "05001000");
        Assert.Equal(("MEDELLIN", "ANTIOQUIA"), (medellin.Cell(1).GetString(), medellin.Cell(2).GetString()));
        Assert.All(ws.RowsUsed().Skip(1).Take(20), r => Assert.Equal(XLDataType.Text, r.Cell(3).DataType));
        Assert.All(ws.RowsUsed().Skip(1).Take(20), r => Assert.Equal(XLDataType.Text, r.Cell(6).DataType));
    }

    [Fact]
    public async Task El_export_se_edita_se_reimporta_y_solo_entra_lo_nuevo_sin_filas_invalidas()
    {
        var tipoNuevo = _fx.WithDb(db => db.ReglasSoloSicetac.Select(r => r.TipoVehiculo).First());
        // El catálogo de vehículos de NEXO es de mentira: solo importa que el tipo de la regla nueva esté en él.
        var admin = _fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IVehiculosNexoPort>();
            s.AddSingleton<IVehiculosNexoPort>(new NexoDeMentira(tipoNuevo));
        })).CreateClient();
        admin.DefaultRequestHeaders.Add(clsTestAuthHandler.RoleHeader, "AdminTarifas");
        // Una ruta entre dos municipios reales que todavía no tenga regla con ese vehículo.
        var (origenNuevo, destinoNuevo) = _fx.WithDb(db =>
        {
            var dane = db.Municipios.Where(m => m.Pais == "CO" && m.CodigoDane.EndsWith("000")).OrderBy(m => m.Id).Select(m => m.CodigoDane).Take(40).ToList();
            var existentes = db.ReglasSoloSicetac.Where(r => r.TipoVehiculo == tipoNuevo).Select(r => r.Origen + "|" + r.Destino).ToHashSet();
            return dane.SelectMany(o => dane.Select(d => (o, d))).First(p => p.o != p.d && !existentes.Contains(p.o + "|" + p.d));
        });
        try
        {
            var export = await admin.GetAsync("/api/reglas-solo-sicetac/exportar-excel");
            using var wb = new XLWorkbook(new MemoryStream(await export.Content.ReadAsByteArrayAsync()));
            var ws = wb.Worksheets.First();
            var existentes = ws.RowsUsed().Count() - 1;

            // "Se edita": se agrega una regla nueva al final del mismo archivo.
            var siguiente = ws.LastRowUsed()!.RowNumber() + 1;
            ws.Cell(siguiente, 3).Value = origenNuevo;
            ws.Cell(siguiente, 6).Value = destinoNuevo;
            ws.Cell(siguiente, 7).Value = tipoNuevo;

            var resp = await admin.PostAsync("/api/reglas-solo-sicetac/importar-excel", Multipart(wb));

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var r = await resp.Json();
            Assert.Equal(1, r.GetProperty("creadas").GetInt32());
            Assert.Equal(existentes, r.GetProperty("duplicadas").GetInt32());   // las ya guardadas no se pisan
            Assert.Equal(0, r.GetProperty("invalidas").GetInt32());             // ni una inválida, tampoco las de 2L3/3S2
        }
        finally
        {
            _fx.WithDb(db => db.ReglasSoloSicetac.Where(x => x.Origen == origenNuevo && x.Destino == destinoNuevo && x.TipoVehiculo == tipoNuevo).ExecuteDelete());
        }
    }

    [Theory]
    [InlineData("Comercial")]
    [InlineData("ServiciosLogisticos")]
    [InlineData("LiderProceso")]
    public async Task El_export_de_reglas_con_un_rol_no_autorizado_devuelve_403(string rol) =>
        Assert.Equal(HttpStatusCode.Forbidden, (await _fx.Client(rol).GetAsync("/api/reglas-solo-sicetac/exportar-excel")).StatusCode);

    // S6-HU-25.1/#307: las reglas Solo-SICETAC son de la Biblioteca — AdminBiblioteca entra.
    [Fact]
    public async Task El_export_de_reglas_lo_puede_hacer_AdminBiblioteca() =>
        Assert.Equal(HttpStatusCode.OK, (await _fx.Client("AdminBiblioteca").GetAsync("/api/reglas-solo-sicetac/exportar-excel")).StatusCode);
}
