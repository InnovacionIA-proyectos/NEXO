using Nexo.Application.CasosDeUso.Costeo.Interfaces;
using Nexo.Infrastructure.Biblioteca.Adaptadores;

namespace Nexo.Api.Tests.Biblioteca;

/// <summary>
/// La carrocería en el costeo de la plaza propia: es un filtro estricto (no se relaja ni en el nivel tolerante), una tarifa sin carrocería aplica a cualquiera y,
/// si aplican una con la carrocería de la línea y otra sin ella, gana la de la carrocería aunque valga menos.
/// </summary>
public class clsCarroceriaEnPlazaMatchingTests
{
    private static clsTarifaPlazaInternaAdapter.clsFila Fila(string? carroceria, decimal valor, string tipo = "3S3") =>
        new(null, valor, "detalle", "Nacional", "Cupo", null, null, tipo, null, carroceria);

    private static clsConsultaTarifaPlazaInterna Consulta(string? carroceria, string? tipo = "3S3") =>
        new("Medellín", "Bogotá", null, null, null, tipo, null, Carroceria: carroceria);

    private static List<string?> Carrocerias(IEnumerable<clsTarifaPlazaInternaAdapter.clsFila> filas) => filas.Select(f => f.Carroceria).ToList();

    [Fact]
    public void Una_linea_de_furgon_no_toma_la_tarifa_de_estacas_de_la_misma_ruta_y_vehiculo()
    {
        var filas = new[] { Fila("ESTACAS", 9_000_000m), Fila("FURGON", 2_000_000m) }.ToList();

        var (aplican, criterio, _) = clsTarifaPlazaInternaAdapter.NivelDeMatching(filas, Consulta("FURGON"), null);

        Assert.Equal(new[] { "FURGON" }, Carrocerias(aplican));
        Assert.StartsWith("nivel exacto", criterio);
    }

    [Fact]
    public void Ni_siquiera_en_el_nivel_tolerante_una_tarifa_de_estacas_sirve_a_una_linea_de_furgon()
    {
        // Solo hay una tarifa de estacas y de otro vehículo: el nivel exacto no encuentra nada y el tolerante relajaría el vehículo, pero nunca la carrocería.
        var filas = new[] { Fila("ESTACAS", 9_000_000m, tipo: "2S2") }.ToList();

        var (aplican, criterio, _) = clsTarifaPlazaInternaAdapter.NivelDeMatching(filas, Consulta("FURGON"), null);

        Assert.Empty(aplican);
        Assert.Contains("carrocería", criterio);
    }

    [Fact]
    public void Una_tarifa_sin_carroceria_sigue_aplicando_a_cualquier_carroceria()
    {
        var filas = new[] { Fila(null, 2_500_000m) }.ToList();

        Assert.Single(clsTarifaPlazaInternaAdapter.NivelDeMatching(filas, Consulta("FURGON"), null).Filas);
        Assert.Single(clsTarifaPlazaInternaAdapter.NivelDeMatching(filas, Consulta("ESTACAS"), null).Filas);
    }

    [Fact]
    public void Una_linea_sin_carroceria_solo_toma_tarifas_sin_carroceria()
    {
        var filas = new[] { Fila("FURGON", 9_000_000m), Fila(null, 2_000_000m) }.ToList();

        var (aplican, _, _) = clsTarifaPlazaInternaAdapter.NivelDeMatching(filas, Consulta(null), null);

        Assert.Equal(new string?[] { null }, Carrocerias(aplican));
    }

    [Fact]
    public void Una_linea_sin_carroceria_y_solo_tarifas_con_carroceria_no_encuentra_ninguna()
    {
        var filas = new[] { Fila("FURGON", 9_000_000m) }.ToList();

        Assert.Empty(clsTarifaPlazaInternaAdapter.NivelDeMatching(filas, Consulta(null), null).Filas);
    }

    [Theory]
    [InlineData("Furgón")]
    [InlineData("furgon")]
    public void La_carroceria_se_compara_sin_tildes_ni_mayusculas(string deLaLinea)
    {
        var filas = new[] { Fila("FURGON", 2_000_000m) }.ToList();

        Assert.Single(clsTarifaPlazaInternaAdapter.NivelDeMatching(filas, Consulta(deLaLinea), null).Filas);
    }

    [Fact]
    public void Si_aplican_una_de_furgon_y_otra_sin_carroceria_gana_la_de_furgon_aunque_valga_menos()
    {
        var filas = new[] { Fila(null, 5_000_000m), Fila("FURGON", 2_000_000m) }.ToList();
        var (aplican, _, _) = clsTarifaPlazaInternaAdapter.NivelDeMatching(filas, Consulta("FURGON"), null);

        var elegida = clsTarifaPlazaInternaAdapter.ElegirMejor(aplican);

        Assert.Equal(("FURGON", 2_000_000m), (elegida!.Carroceria, elegida.Valor));
    }

    [Fact]
    public void Entre_las_del_mismo_tipo_sigue_ganando_la_de_mayor_valor()
    {
        var filas = new[] { Fila(null, 2_000_000m), Fila(null, 3_000_000m) }.ToList();

        Assert.Equal(3_000_000m, clsTarifaPlazaInternaAdapter.ElegirMejor(filas)!.Valor);
        Assert.Null(clsTarifaPlazaInternaAdapter.ElegirMejor([]));
    }
}
