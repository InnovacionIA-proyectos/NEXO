using Microsoft.Extensions.DependencyInjection;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Biblioteca.Interfaces;
using Nexo.Infrastructure.External;

namespace Nexo.Api.Tests.Biblioteca;

/// <summary>
/// La biblioteca SICE-TAC contra DWSice REAL (solo lectura): la lista de periodos sale de un MAX por periodo y debe dar lo mismo que el DISTINCT que
/// reemplaza, y el total de una búsqueda se cuenta aparte solo cuando la página se llena.
/// </summary>
[Collection("api")]
public class clsBibliotecaSicetacConsultasTests
{
    private readonly clsApiFixture _fx;
    public clsBibliotecaSicetacConsultasTests(clsApiFixture fx) => _fx = fx;

    private static Task<Nexo.Application.CasosDeUso.Biblioteca.DTOs.clsMatrizSicetacResultDto> Buscar(
        IServiceScope scope, string? origen, string? destino, int top, int page = 1) =>
        scope.ServiceProvider.GetRequiredService<IBibliotecaSicetacPort>()
            .BuscarAsync(null, null, null, null, null, null, null, top, page, origen, destino);

    /// <summary>Una ruta cualquiera del periodo más reciente: sus códigos de origen y destino tal como los guarda la matriz.</summary>
    private static (string Origen, string Destino, int Filas) UnaRuta(clsDwSiceDbContext dw, int periodo)
    {
        var fila = dw.RutasSicetac.Where(r => r.Periodo == periodo && r.Origen != null && r.Destino != null).OrderBy(r => r.Id).First();
        var filas = dw.RutasSicetac.Count(r => r.Periodo == periodo && r.Origen == fila.Origen && r.Destino == fila.Destino);
        return (fila.Origen!, fila.Destino!, filas);
    }

    [Fact]
    public async Task Los_periodos_son_los_mismos_que_daba_el_DISTINCT_de_mayor_a_menor_y_como_maximo_12()
    {
        using var scope = _fx.Factory.Services.CreateScope();
        var dw = scope.ServiceProvider.GetRequiredService<clsDwSiceDbContext>();
        var esperados = dw.RutasSicetac.Where(r => r.Periodo > 0).Select(r => r.Periodo).Distinct().OrderByDescending(p => p).Take(12).ToList();

        var periodos = await scope.ServiceProvider.GetRequiredService<IBibliotecaSicetacPort>().PeriodosAsync();

        Assert.NotEmpty(periodos);
        Assert.Equal(esperados, periodos);
    }

    [Fact]
    public async Task Si_la_pagina_no_se_llena_el_total_es_la_cantidad_de_filas_de_la_ruta()
    {
        using var scope = _fx.Factory.Services.CreateScope();
        var dw = scope.ServiceProvider.GetRequiredService<clsDwSiceDbContext>();
        var periodo = dw.RutasSicetac.Where(r => r.Periodo > 0).Max(r => r.Periodo);
        var ruta = UnaRuta(dw, periodo);
        Assert.True(ruta.Filas < 200, "La ruta de prueba no cabe en una página de 200: elegir otra.");

        var resultado = await Buscar(scope, ruta.Origen, ruta.Destino, top: 200);

        Assert.Equal(ruta.Filas, resultado.Total);
        Assert.Equal(ruta.Filas, resultado.Items.Count);
        Assert.All(resultado.Items, i => Assert.Equal(ruta.Origen, i.Origen));
    }

    [Fact]
    public async Task Si_la_pagina_se_llena_el_total_sigue_siendo_el_de_toda_la_ruta()
    {
        using var scope = _fx.Factory.Services.CreateScope();
        var dw = scope.ServiceProvider.GetRequiredService<clsDwSiceDbContext>();
        var periodo = dw.RutasSicetac.Where(r => r.Periodo > 0).Max(r => r.Periodo);
        var ruta = UnaRuta(dw, periodo);
        Assert.True(ruta.Filas > 10, "La ruta de prueba tiene 10 filas o menos: elegir otra.");

        var primera = await Buscar(scope, ruta.Origen, ruta.Destino, top: 10);
        var segunda = await Buscar(scope, ruta.Origen, ruta.Destino, top: 10, page: 2);

        Assert.Equal(ruta.Filas, primera.Total);
        Assert.Equal(10, primera.Items.Count);
        Assert.Equal(ruta.Filas, segunda.Total);
        Assert.Empty(primera.Items.Select(i => i.Id).Intersect(segunda.Items.Select(i => i.Id)));
    }

    [Fact]
    public async Task Repetir_la_misma_busqueda_devuelve_el_mismo_resultado()
    {
        using var scope = _fx.Factory.Services.CreateScope();
        var dw = scope.ServiceProvider.GetRequiredService<clsDwSiceDbContext>();
        var periodo = dw.RutasSicetac.Where(r => r.Periodo > 0).Max(r => r.Periodo);
        var ruta = UnaRuta(dw, periodo);

        var a = await Buscar(scope, ruta.Origen, ruta.Destino, top: 50);
        var b = await Buscar(scope, ruta.Origen, ruta.Destino, top: 50);

        Assert.Equal(a.Total, b.Total);
        Assert.Equal(a.Items.Select(i => i.Id), b.Items.Select(i => i.Id));
    }
}
