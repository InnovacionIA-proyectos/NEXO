using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Biblioteca;
using Nexo.Application.Common.Ports;
using Nexo.Infrastructure.External;
using Nexo.Infrastructure.Persistence;

namespace Nexo.Api.Tests.Biblioteca;

/// <summary>
/// El piso SICE-TAC no se busca por «contiene» cuando el nombre de un extremo lo tienen varios municipios: el texto «%X%-%BOGOTA%» encaja con rutas de otros
/// municipios y se devolvía el piso de una de ellas. El nombre repetido se toma del catálogo de municipios de la base de pruebas.
/// </summary>
[Collection("api")]
public class clsSicetacNombreAmbiguoTests : IDisposable
{
    private const string DaneBogota = "11001000";
    private const string NombreFueraDelCatalogo = "ZZ PUERTO FICTICIO";

    private readonly string _nombreRepetido;
    private readonly string _daneDeUnoDeEllos;
    private readonly clsBaseDeSicetacDePrueba _dw;
    private readonly clsApiFixture _fx;
    private WebApplicationFactory<clsProgram>? _fabrica;

    public clsSicetacNombreAmbiguoTests(clsApiFixture fx)
    {
        _fx = fx;
        using (var scope = fx.Factory.Services.CreateScope())
        {
            var catalogo = scope.ServiceProvider.GetRequiredService<clsNexoDbContext>().Municipios.AsNoTracking().ToList();
            var repetido = catalogo.Where(m => m.Pais == "CO").GroupBy(m => m.Municipio.Trim().ToUpperInvariant())
                .FirstOrDefault(g => clsMunicipioDeLinea.EsAmbiguo(clsMunicipioDeLinea.PorNombreExacto(catalogo, g.Key)));
            Assert.True(repetido is not null, "El catálogo de municipios de la base de pruebas no trae ningún nombre repetido entre departamentos.");
            _nombreRepetido = repetido!.Key;
            _daneDeUnoDeEllos = repetido.First().CodigoDane.Trim();
        }

        _dw = new clsBaseDeSicetacDePrueba(
        [
            // La ruta que solo el «contiene» encontraría para el nombre repetido (sin código en el DW) y la ruta exacta de uno de los municipios.
            ("3S3", 7_000_000m, $"{_nombreRepetido} - BOGOTA", "CARGADO"),
            new clsFilaSicetacDePrueba("3S3", 9_000_000m, "OTRA RUTA - BOGOTA", "CARGADO", Origen: _daneDeUnoDeEllos.TrimStart('0'), Destino: DaneBogota),
            // Un nombre que el catálogo no conoce sigue buscándose por texto.
            ("3S3", 5_000_000m, $"{NombreFueraDelCatalogo} - BOGOTA", "CARGADO"),
        ]);
    }

    public void Dispose()
    {
        _fabrica?.Dispose();
        _dw.Dispose();
    }

    private IPropuestaTarifaPort Puerto(out IServiceScope scope)
    {
        _fabrica = _fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddDbContext<clsDwSiceDbContext>(o => o.UseSqlServer(_dw.Cadena))));
        scope = _fabrica.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IPropuestaTarifaPort>();
    }

    [clsHechoConBaseDePruebaPropia]
    public async Task Un_nombre_de_varios_municipios_sin_codigos_no_devuelve_el_piso_de_otra_ruta()
    {
        var puerto = Puerto(out var scope);
        using var _ = scope;

        var piso = await puerto.PisoSicetacVigenteAsync(_nombreRepetido, "Bogotá", "3S3", tipologia: null, carroceria: null);

        Assert.Null(piso);
    }

    [clsHechoConBaseDePruebaPropia]
    public async Task Con_el_codigo_DANE_de_uno_de_los_municipios_se_encuentra_la_ruta_exacta()
    {
        var puerto = Puerto(out var scope);
        using var _ = scope;

        var piso = await puerto.PisoSicetacVigenteAsync(
            _nombreRepetido, "Bogotá", "3S3", tipologia: null, carroceria: null, origenDane: _daneDeUnoDeEllos, destinoDane: DaneBogota);

        Assert.NotNull(piso);
        Assert.Equal(9_000_000m, piso!.ValorPiso);
    }

    [clsHechoConBaseDePruebaPropia]
    public async Task Un_nombre_que_no_esta_en_el_catalogo_se_sigue_buscando_por_texto()
    {
        var puerto = Puerto(out var scope);
        using var _ = scope;

        var piso = await puerto.PisoSicetacVigenteAsync(NombreFueraDelCatalogo, "Bogotá", "3S3", tipologia: null, carroceria: null);

        Assert.NotNull(piso);
        Assert.Equal(5_000_000m, piso!.ValorPiso);
    }
}
