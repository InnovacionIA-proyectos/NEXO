using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexo.Api.Tests.Infra;
using Nexo.Application.Common.Ports;
using Nexo.Infrastructure.External;

namespace Nexo.Api.Tests.Biblioteca;

/// <summary>
/// El piso SICE-TAC trae las filas de la ruta UNA vez (todas las configuraciones) y filtra el vehículo en memoria: antes se consultaba primero
/// la ruta con la configuración pedida y, si no había, otra vez la ruta completa. Con 161 rutas a ~90 ms por consulta eso era la mitad del tiempo
/// de abrir una solicitud grande.
/// </summary>
[Collection("api")]
public class clsSicetacUnaConsultaPorRutaTests(clsApiFixture fx) : IDisposable
{
    private const string Ruta = "MEDELLIN - BOGOTA";

    private readonly clsBaseDeSicetacDePrueba _dw = new(
    [
        ("CA_", 500_000m, Ruta, "CARGADO"), ("2S3", 3_000_000m, Ruta, "CARGADO"), ("3S3", 5_000_000m, Ruta, "CARGADO"),
        // SQL Server compara sin mayúsculas: el filtro en memoria debe encontrarla igual que lo hacía el WHERE.
        ("2s2", 4_000_000m, Ruta, "CARGADO"),
    ]);

    private WebApplicationFactory<clsProgram>? _fabrica;

    public void Dispose()
    {
        _fabrica?.Dispose();
        _dw.Dispose();
    }

    private IPropuestaTarifaPort Puerto(out IServiceScope scope)
    {
        _fabrica = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddDbContext<clsDwSiceDbContext>(o => o.UseSqlServer(_dw.Cadena))));
        scope = _fabrica.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IPropuestaTarifaPort>();
    }

    [clsHechoConBaseDePruebaPropia]
    public async Task Tras_el_primer_vehiculo_los_demas_de_la_misma_ruta_salen_de_la_cache_sin_volver_a_DWSice()
    {
        var puerto = Puerto(out var scope);
        using var _ = scope;

        var primero = await puerto.PisoSicetacVigenteAsync("Medellín", "Bogotá", "3S3", tipologia: null, carroceria: null);
        _dw.BorrarFilas();
        var otro = await puerto.PisoSicetacVigenteAsync("Medellín", "Bogotá", "2S3", tipologia: null, carroceria: null);

        Assert.Equal(5_000_000m, primero!.ValorPiso);
        Assert.NotNull(otro);
        Assert.Equal("2S3", otro!.Configuracion);
        Assert.Equal(3_000_000m, otro.ValorPiso);
    }

    [clsHechoConBaseDePruebaPropia]
    public async Task La_configuracion_se_compara_sin_mayusculas_como_en_SQL_Server()
    {
        var puerto = Puerto(out var scope);
        using var _ = scope;

        var piso = await puerto.PisoSicetacVigenteAsync("Medellín", "Bogotá", "2S2", tipologia: null, carroceria: null);

        Assert.NotNull(piso);
        Assert.Equal(4_000_000m, piso!.ValorPiso);
    }
}
