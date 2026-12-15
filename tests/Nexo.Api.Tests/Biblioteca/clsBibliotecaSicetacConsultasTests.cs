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

    private const int MinimoDeFilas = 11, MaximoDeFilas = 199;
    private static (string Origen, string Destino, int Filas)? _ruta;

    /// <summary>
    /// Una ruta del periodo más reciente que ocupa más de una página de 10 y cabe en una de 200, con sus códigos de origen y destino tal como los guarda la
    /// matriz. Se elige por tamaño y no por Id: las rutas crecen con cada carga y la primera por Id podía dejar de caber en la página.
    /// </summary>
    private static (string Origen, string Destino, int Filas) UnaRuta(clsDwSiceDbContext dw)
    {
        if (_ruta is { } elegida) return elegida;
        var periodo = dw.RutasSicetac.Where(r => r.Periodo > 0).Max(r => r.Periodo);
        var candidata = dw.RutasSicetac
            .Where(r => r.Periodo == periodo && r.Origen != null && r.Destino != null)
            .GroupBy(r => new { r.Origen, r.Destino })
            .Select(g => new { g.Key.Origen, g.Key.Destino, Filas = g.Count() })
            .Where(g => g.Filas >= MinimoDeFilas && g.Filas <= MaximoDeFilas)
            .OrderBy(g => g.Origen).ThenBy(g => g.Destino)
            .First();
        _ruta = (candidata.Origen!, candidata.Destino!, candidata.Filas);
        return _ruta.Value;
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
        var ruta = UnaRuta(dw);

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
        var ruta = UnaRuta(dw);

        var primera = await Buscar(scope, ruta.Origen, ruta.Destino, top: 10);
        var segunda = await Buscar(scope, ruta.Origen, ruta.Destino, top: 10, page: 2);
        var completa = await Buscar(scope, ruta.Origen, ruta.Destino, top: 200);

        Assert.Equal(ruta.Filas, primera.Total);
        Assert.Equal(10, primera.Items.Count);
        Assert.Equal(ruta.Filas, segunda.Total);
        // Cada página es una consulta aparte: juntas deben dar exactamente las primeras 20 filas de la lista completa, sin repetir ni saltar ninguna.
        Assert.Equal(
            completa.Items.Take(20).Select(i => i.Id),
            primera.Items.Concat(segunda.Items).Select(i => i.Id));
    }

    [Fact]
    public async Task Repetir_la_misma_busqueda_devuelve_el_mismo_resultado()
    {
        using var scope = _fx.Factory.Services.CreateScope();
        var dw = scope.ServiceProvider.GetRequiredService<clsDwSiceDbContext>();
        var ruta = UnaRuta(dw);

        var a = await Buscar(scope, ruta.Origen, ruta.Destino, top: 50);
        var b = await Buscar(scope, ruta.Origen, ruta.Destino, top: 50);

        Assert.Equal(a.Total, b.Total);
        Assert.Equal(a.Items.Select(i => i.Id), b.Items.Select(i => i.Id));
    }
}
