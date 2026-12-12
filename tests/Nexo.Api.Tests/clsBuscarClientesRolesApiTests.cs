using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;

namespace Nexo.Api.Tests;

/// <summary>
/// La búsqueda de clientes (<c>GET /api/captura-solicitudes/clientes</c>) la abren los mismos roles que escriben en el Diccionario del cliente,
/// y el resto de la captura sigue siendo de Comercial y Admin.
/// </summary>
[Collection("api")]
public class clsBuscarClientesRolesApiTests(clsApiFixture fx)
{
    private const string Ruta = "/api/captura-solicitudes/clientes";

    private sealed class ClientesDwFalso(params clsClienteDwDto[] filas) : IClientesDwPort
    {
        public bool Configurado => true;
        public Task<IReadOnlyList<clsClienteDwDto>> ListarAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<clsClienteDwDto>>(filas);
    }

    private sealed class ProspectosDwFalso(params clsProspectoDwDto[] filas) : IProspectosDwPort
    {
        public bool Configurado => true;
        public Task<IReadOnlyList<clsProspectoDwDto>> ListarAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<clsProspectoDwDto>>(filas);
    }

    private HttpClient Cliente(string rol)
    {
        var fabrica = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IClientesDwPort>();
            s.AddSingleton<IClientesDwPort>(new ClientesDwFalso(
                new clsClienteDwDto("BP-9001", "900100200", "Aceros Nexo Prueba SAS"),
                new clsClienteDwDto("BP-9002", "900300400", "Bebidas Nexo Prueba SAS")));
            s.RemoveAll<IProspectosDwPort>();
            s.AddSingleton<IProspectosDwPort>(new ProspectosDwFalso(new clsProspectoDwDto("900500600", "Prospecto Nexo Prueba SAS")));
        }));
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add(clsTestAuthHandler.RoleHeader, rol);
        return c;
    }

    [Theory]
    [InlineData("Comercial")]
    [InlineData("AdminBiblioteca")]
    [InlineData("AdminTarifas")]
    [InlineData("Admin")]
    public async Task Los_roles_que_escriben_en_el_diccionario_pueden_buscar_el_cliente(string rol)
    {
        var resp = await Cliente(rol).GetAsync($"{Ruta}?q=aceros");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var filas = (await resp.Json()).EnumerateArray().ToList();
        var fila = Assert.Single(filas);
        Assert.Equal("Aceros Nexo Prueba SAS", fila.GetProperty("nombre").GetString());
    }

    [Theory]
    [InlineData("LiderProceso")]
    [InlineData("ServiciosLogisticos")]
    public async Task Los_roles_que_no_escriben_en_el_diccionario_siguen_sin_poder_buscar(string rol)
    {
        var resp = await Cliente(rol).GetAsync($"{Ruta}?q=aceros");

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Theory]
    [InlineData("nexo prueba", 2)]   // por nombre: los dos clientes del DW
    [InlineData("900300400", 1)]     // por NIT
    [InlineData("BP-9001", 1)]       // por BP
    public async Task La_busqueda_de_AdminTarifas_funciona_por_nombre_NIT_y_BP(string q, int esperadas)
    {
        var resp = await Cliente("AdminTarifas").GetAsync($"{Ruta}?q={Uri.EscapeDataString(q)}");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var filas = (await resp.Json()).EnumerateArray().ToList();
        Assert.Equal(esperadas, filas.Count);
        Assert.All(filas, f => Assert.Equal("cliente", f.GetProperty("origen").GetString()));
        Assert.Equal(new[] { "bp", "clienteId", "nit", "nitCliente", "nombre", "origen" },
            filas[0].EnumerateObject().Select(p => p.Name).Order().ToArray());
    }

    [Fact]
    public async Task Sin_clientes_en_el_DW_AdminBiblioteca_ve_los_prospectos_igual_que_el_Comercial()
    {
        foreach (var rol in new[] { "Comercial", "AdminBiblioteca" })
        {
            var resp = await Cliente(rol).GetAsync($"{Ruta}?q=prospecto");

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var fila = Assert.Single((await resp.Json()).EnumerateArray().ToList());
            Assert.Equal("prospecto", fila.GetProperty("origen").GetString());
        }
    }

    [Theory]
    [InlineData("AdminBiblioteca")]
    [InlineData("AdminTarifas")]
    [InlineData("LiderProceso")]
    public async Task El_resto_de_la_captura_sigue_siendo_de_Comercial_y_Admin(string rol)
    {
        var cli = Cliente(rol);

        Assert.Equal(HttpStatusCode.Forbidden, (await cli.PostJson("/api/captura-solicitudes", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.PostAsync("/api/captura-solicitudes/analizar-excel", new MultipartFormDataContent())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cli.GetAsync("/api/captura-solicitudes/aprovisionamiento?levante=a&origen=b")).StatusCode);
    }
}
