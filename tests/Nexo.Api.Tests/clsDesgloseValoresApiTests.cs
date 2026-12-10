using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexo.Api.Tests.Infra;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;

namespace Nexo.Api.Tests;

/// <summary>
/// El desglose de columnas mezcladas contra la API y la base REALES, con el modelo simulado: desglosar con IA, guardar lo que la persona confirma por cliente y campo
/// (tablas <c>tbl_desgloses_cliente</c> y <c>tbl_instrucciones_desglose_cliente</c>), leerlo, y que lo guardado salga sin llamar a la IA. Ninguna prueba llama a Anthropic.
/// </summary>
[Collection("api")]
public class clsDesgloseValoresApiTests(clsApiFixture fx)
{
    private const string Base = "/api/captura-solicitudes";

    private static readonly string Respuesta = JsonSerializer.Serialize(new
    {
        valores = new[]
        {
            new
            {
                i = 0, lineaNegocio = (string?)null, claseViaje = (string?)null, claseContenedor = (string?)null, tipoVehiculo = (string?)"2L2", carroceria = (string?)null,
                pesoKg = (decimal?)4500m, ciudadDevolucion = (string?)null, retornaContenedor = (bool?)null, levanteContenedorDiferente = (bool?)null,
                exclusivo = (bool?)null, consolidado = (bool?)null, confianza = 0.9, nota = (string?)null,
            },
        },
        resumen = "Vehículo y peso.",
        dudas = new[] { "¿El peso es el tope del rango?" },
    });

    private static readonly object Opciones = new { vehiculos = new[] { new { codigo = "2L2", descripcion = "Turbo" } } };

    private WebApplicationFactory<clsProgram> FabricaConIa(IAsistenteIaPort ia) =>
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

    private Guid NuevoCliente() => fx.WithDb(db =>
    {
        var cliente = new Nexo.Domain.Catalogos.Entidades.clsCliente { Nombre = "Cliente desglose " + Guid.NewGuid().ToString("N")[..6], Nit = "T535" + Guid.NewGuid().ToString("N")[..8] };
        db.Clientes.Add(cliente);
        db.SaveChanges();
        return cliente.Id;
    });

    private void Limpiar(Guid cliente) => fx.WithDb(db =>
    {
        db.DesglosesCliente.Where(d => d.ClienteId == cliente).ExecuteDelete();
        db.InstruccionesDesgloseCliente.Where(d => d.ClienteId == cliente).ExecuteDelete();
        db.Clientes.Where(c => c.Id == cliente).ExecuteDelete();
        return 0;
    });

    // ---------------------------------------------------------------- roles

    [Fact]
    public async Task Los_tres_endpoints_son_de_Comercial_y_Admin()
    {
        foreach (var rol in new[] { "AdminTarifas", "ServiciosLogisticos", "LiderProceso", "AdminBiblioteca" })
        {
            using var c = fx.Client(rol);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { valores = new[] { "x" } })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync($"{Base}/desgloses-cliente?campo=tipoVehiculo&clienteId={Guid.NewGuid()}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await c.PutAsJsonAsync($"{Base}/desgloses-cliente", new { campo = "tipoVehiculo" })).StatusCode);
        }
        using var anonimo = fx.Anon();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync($"{Base}/desgloses-cliente")).StatusCode);
    }

    // ---------------------------------------------------------------- desglosar

    [Fact]
    public async Task Desglosar_con_la_IA_devuelve_el_desglose_el_resumen_y_las_dudas_en_la_forma_del_contrato()
    {
        var ia = clsAsistenteIaFalso.Responde(Respuesta, clsFuncionIa.ImportacionExcel);
        using var fabrica = FabricaConIa(ia);
        using var c = ClienteCon(fabrica, "Comercial");

        var resp = await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { columna = "Servicio", valores = new[] { "Turbo Hasta 4.5 ton" }, opciones = Opciones });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var dto = await resp.Json();
        Assert.True(dto.GetProperty("iaUsada").GetBoolean());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("motivoSinIa").ValueKind);
        Assert.Equal("Vehículo y peso.", dto.GetProperty("resumen").GetString());
        Assert.Equal("¿El peso es el tope del rango?", dto.GetProperty("dudas")[0].GetString());
        var v = dto.GetProperty("valores")[0];
        Assert.Equal(("Turbo Hasta 4.5 ton", "2L2", 4500m, "ia"), (v.GetProperty("texto").GetString(), v.GetProperty("tipoVehiculo").GetString(), v.GetProperty("pesoKg").GetDecimal(), v.GetProperty("origen").GetString()));
        Assert.Equal(JsonValueKind.Null, v.GetProperty("valorMercancia").ValueKind);
        Assert.Equal(0, dto.GetProperty("avisos").GetArrayLength());
        Assert.Single(ia.Peticiones);
    }

    [Fact]
    public async Task Los_limites_del_request_responden_VALIDATION_ERROR_con_los_atributos_y_los_codigos_con_el_handler()
    {
        using var fabrica = FabricaConIa(clsAsistenteIaFalso.Responde(Respuesta, clsFuncionIa.ImportacionExcel));
        using var c = ClienteCon(fabrica, "Comercial");

        var sinValores = await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { columna = "x" });
        Assert.Equal("VALIDATION_ERROR", (await sinValores.Json()).GetProperty("code").GetString());

        var vacios = await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { valores = new[] { " ", "" } });
        Assert.Equal("VALORES_REQUERIDOS", (await vacios.Json()).GetProperty("code").GetString());

        var tantos = await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { valores = Enumerable.Range(0, 301).Select(i => $"t{i}") });
        Assert.Equal("VALIDATION_ERROR", (await tantos.Json()).GetProperty("code").GetString());

        var sinCodigo = await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { valores = new[] { "x" }, opciones = new { vehiculos = new[] { new { codigo = " ", descripcion = "Turbo" } } } });
        Assert.Equal("VALIDATION_ERROR", (await sinCodigo.Json()).GetProperty("code").GetString());

        var campoSinCliente = await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { valores = new[] { "x" }, campo = "tipoVehiculo" });
        Assert.Equal("CLIENTE_REQUERIDO", (await campoSinCliente.Json()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Sin_IA_y_con_el_tope_alcanzado_responde_como_el_contrato()
    {
        using (var fabrica = FabricaConIa(clsAsistenteIaFalso.SinConfigurar()))
        using (var c = ClienteCon(fabrica, "Comercial"))
        {
            var dto = await (await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { valores = new[] { "Turbo" } })).Json();
            Assert.False(dto.GetProperty("iaUsada").GetBoolean());
            Assert.Equal("IA_DESACTIVADA", dto.GetProperty("motivoSinIa").GetString());
            Assert.Equal("sin-ia", dto.GetProperty("valores")[0].GetProperty("origen").GetString());
        }

        using var conTope = FabricaConIa(clsAsistenteIaFalso.Lanza(new clsLimiteExcedidoException("IA_TOPE_DIARIO", "Tope."), clsFuncionIa.ImportacionExcel));
        using var c2 = ClienteCon(conTope, "Comercial");
        var tope = await c2.PostAsJsonAsync($"{Base}/desglosar-valores", new { valores = new[] { "Turbo" } });
        Assert.Equal(HttpStatusCode.TooManyRequests, tope.StatusCode);
    }

    // ---------------------------------------------------------------- guardar, leer y reutilizar

    [Fact]
    public async Task Lo_que_la_persona_confirma_se_guarda_se_lee_y_la_proxima_vez_sale_sin_llamar_a_la_IA()
    {
        var cliente = NuevoCliente();
        try
        {
            var ia = clsAsistenteIaFalso.Responde(Respuesta, clsFuncionIa.ImportacionExcel);
            using var fabrica = FabricaConIa(ia);
            using var c = ClienteCon(fabrica, "Comercial");

            var guardar = await c.PutAsJsonAsync($"{Base}/desgloses-cliente", new
            {
                clienteId = cliente, campo = "TIPOVEHICULO", instrucciones = "toma el tope del rango",
                desgloses = new object?[]
                {
                    new { texto = "Turbo Hasta 4.5 ton", valores = new Dictionary<string, object> { ["tipoVehiculo"] = "2L2", ["peso"] = "4500,50", ["exclusivo"] = true } },
                    null,
                },
            });
            Assert.Equal(HttpStatusCode.BadRequest, guardar.StatusCode);
            Assert.Equal("TEXTO_REQUERIDO", (await guardar.Json()).GetProperty("code").GetString());
            Assert.Equal(0, fx.WithDb(db => db.DesglosesCliente.Count(d => d.ClienteId == cliente)));

            var ok = await c.PutAsJsonAsync($"{Base}/desgloses-cliente", new
            {
                clienteId = cliente, campo = "TIPOVEHICULO", instrucciones = "toma el tope del rango",
                desgloses = new[] { new { texto = "Turbo Hasta 4.5 ton", valores = new Dictionary<string, object> { ["tipoVehiculo"] = "2L2", ["peso"] = "4500,50", ["exclusivo"] = true } } },
            });
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            var a = await ok.Json();
            Assert.Equal((1, 0, 0, "toma el tope del rango"), (a.GetProperty("creados").GetInt32(), a.GetProperty("actualizados").GetInt32(), a.GetProperty("borrados").GetInt32(), a.GetProperty("instrucciones").GetString()));

            var guardado = fx.WithDb(db => db.DesglosesCliente.AsNoTracking().Single(d => d.ClienteId == cliente));
            Assert.Equal(("tipoVehiculo", "TURBO HASTA 4.5 TON", """{"exclusivo":"Sí","peso":"4500.5","tipoVehiculo":"2L2"}"""), (guardado.Campo, guardado.TextoNormalizado, guardado.Valores));

            var otraVez = await (await c.PutAsJsonAsync($"{Base}/desgloses-cliente", new
            {
                clienteId = cliente, campo = "tipoVehiculo",
                desgloses = new[] { new { texto = "Turbo Hasta 4.5 ton", valores = new Dictionary<string, object> { ["tipoVehiculo"] = "2L2", ["peso"] = 4500.5, ["exclusivo"] = "sí" } } },
            })).Json();
            Assert.Equal(0, otraVez.GetProperty("actualizados").GetInt32());
            Assert.Equal("toma el tope del rango", otraVez.GetProperty("instrucciones").GetString());

            var leido = await (await c.GetAsync($"{Base}/desgloses-cliente?clienteId={cliente}&campo=tipoVehiculo")).Json();
            Assert.Equal("toma el tope del rango", leido.GetProperty("instrucciones").GetString());
            var d = leido.GetProperty("desgloses")[0];
            Assert.Equal(("Turbo Hasta 4.5 ton", "2L2", "4500.5", "Sí"), (d.GetProperty("texto").GetString(), d.GetProperty("valores").GetProperty("tipoVehiculo").GetString(),
                d.GetProperty("valores").GetProperty("peso").GetString(), d.GetProperty("valores").GetProperty("exclusivo").GetString()));

            // La próxima vez sale sin IA, con origen guardado.
            var desglose = await (await c.PostAsJsonAsync($"{Base}/desglosar-valores", new { valores = new[] { "TURBO hasta 4.5 TON" }, clienteId = cliente, campo = "tipoVehiculo" })).Json();
            Assert.Equal(("IA_NO_USADA", false), (desglose.GetProperty("motivoSinIa").GetString(), desglose.GetProperty("iaUsada").GetBoolean()));
            var v = desglose.GetProperty("valores")[0];
            Assert.Equal(("guardado", "2L2", 4500.5m, true), (v.GetProperty("origen").GetString(), v.GetProperty("tipoVehiculo").GetString(), v.GetProperty("pesoKg").GetDecimal(), v.GetProperty("exclusivo").GetBoolean()));
            Assert.Empty(ia.Peticiones);

            // Un texto sin valores se borra y la explicación vacía también.
            var borrado = await (await c.PutAsJsonAsync($"{Base}/desgloses-cliente", new { clienteId = cliente, campo = "tipoVehiculo", instrucciones = "", desgloses = new[] { new { texto = "Turbo Hasta 4.5 ton", valores = new Dictionary<string, object>() } } })).Json();
            Assert.Equal((1, (string?)null), (borrado.GetProperty("borrados").GetInt32(), borrado.GetProperty("instrucciones").ValueKind == JsonValueKind.Null ? null : "x"));
            Assert.Equal(0, fx.WithDb(db => db.DesglosesCliente.Count(x => x.ClienteId == cliente) + db.InstruccionesDesgloseCliente.Count(x => x.ClienteId == cliente)));
        }
        finally { Limpiar(cliente); }
    }

    [Fact]
    public async Task Leer_un_cliente_que_no_existe_o_sin_campo_responde_como_el_contrato()
    {
        using var c = fx.Client("Comercial");

        var vacio = await (await c.GetAsync($"{Base}/desgloses-cliente?clienteId={Guid.NewGuid()}&campo=tipoVehiculo")).Json();
        Assert.Equal(0, vacio.GetProperty("desgloses").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, vacio.GetProperty("instrucciones").ValueKind);

        var sinNada = await c.GetAsync($"{Base}/desgloses-cliente");
        Assert.Equal("CAMPO_REQUERIDO", (await sinNada.Json()).GetProperty("code").GetString());

        var mal = await c.GetAsync($"{Base}/desgloses-cliente?clienteId=no-es-un-guid&campo=tipoVehiculo");
        Assert.Equal("VALIDATION_ERROR", (await mal.Json()).GetProperty("code").GetString());
    }
}
