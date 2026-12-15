using System.Data.Common;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Nexo.Api.Tests.Infra;
using Nexo.Application.Common.Ports;
using Nexo.Infrastructure.External;

namespace Nexo.Api.Tests.Biblioteca;

/// <summary>
/// El piso SICE-TAC trae las filas de la ruta UNA vez (todas las configuraciones) y filtra el vehículo en memoria. Medido en QA con una solicitud de
/// 461 líneas y 161 rutas: la consulta por configuración y luego por ruta completa duplicaba idas a DWSice, y varias claves de la misma ruta en
/// paralelo consultaban todas porque la caché no frenaba a las que llegaban mientras la primera seguía en curso.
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
        // Una ruta que solo se encuentra por DANE: su nombre no se parece al texto con que se pide.
        new clsFilaSicetacDePrueba("3S3", 7_000_000m, "RIONEGRO ANTIOQUIA - BOGOTA", "CARGADO", Origen: "5615000", Destino: "11001000"),
    ]);

    private readonly clsContadorDeConsultasSice _contador = new();
    private WebApplicationFactory<clsProgram>? _fabrica;

    public void Dispose()
    {
        _fabrica?.Dispose();
        _dw.Dispose();
    }

    private IPropuestaTarifaPort Puerto(out IServiceScope scope)
    {
        _fabrica = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddDbContext<clsDwSiceDbContext>(o => o.UseSqlServer(_dw.Cadena).AddInterceptors(_contador))));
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
    public async Task Varios_vehiculos_de_la_misma_ruta_pedidos_a_la_vez_consultan_DWSice_una_sola_vez()
    {
        var puerto = Puerto(out var scope);
        using var _ = scope;
        _contador.Retardo = TimeSpan.FromMilliseconds(300);   // la primera consulta sigue en curso cuando llegan las demás

        var pisos = await Task.WhenAll(new[] { "3S3", "2S3", "CA_", "2S2", "3S3", "2S3" }
            .Select(v => puerto.PisoSicetacVigenteAsync("Medellín", "Bogotá", v, tipologia: null, carroceria: null)));

        Assert.All(pisos, Assert.NotNull);
        Assert.Equal(1, _contador.ConsultasDeFilas);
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

    [clsHechoConBaseDePruebaPropia]
    public async Task Con_el_DANE_de_la_linea_la_ruta_se_encuentra_aunque_el_texto_no_resuelva_a_un_municipio()
    {
        var puerto = Puerto(out var scope);
        using var _ = scope;

        var sinDane = await puerto.PisoSicetacVigenteAsync("Rionegro (Ant)", "Bogotá D.C.", "3S3", tipologia: null, carroceria: null);
        var conDane = await puerto.PisoSicetacVigenteAsync("Rionegro (Ant)", "Bogotá D.C.", "3S3", tipologia: null, carroceria: null,
            origenDane: "05615000", destinoDane: "11001000");

        Assert.Null(sinDane);
        Assert.NotNull(conDane);
        Assert.Equal(7_000_000m, conDane!.ValorPiso);
    }

    /// <summary>Cuenta las consultas de filas de una ruta (las que llevan CONDICIONCARGA; la del período no) y puede demorarlas.</summary>
    private sealed class clsContadorDeConsultasSice : DbCommandInterceptor
    {
        private int _consultas;
        public int ConsultasDeFilas => _consultas;
        public TimeSpan Retardo { get; set; } = TimeSpan.Zero;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("tblRutasSicetac") && command.CommandText.Contains("CONDICIONCARGA"))
            {
                Interlocked.Increment(ref _consultas);
                if (Retardo > TimeSpan.Zero) await Task.Delay(Retardo, cancellationToken);
            }
            return result;
        }
    }
}
