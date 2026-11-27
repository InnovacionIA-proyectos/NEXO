using Moq;
using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.TarifasPlaza;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Enums;

namespace Nexo.Application.Tests.Solicitudes;

/// <summary>La carrocería de la línea (se guarda aunque no tenga vehículo, y en Contenedor es siempre Portacontenedores) y la de las tarifas de plaza.</summary>
public class clsCarroceriaDeLineaTests
{
    private static readonly IReadOnlyList<clsCarroceriaDelCatalogo> Catalogo =
        [new("FURGON", "Furgón"), new("ESTACAS", "Estacas"), new("PORTACONTENEDORES", "Portacontenedores"), new("FURGON_REFRIGERADO", "Furgón Refrigerado")];

    [Theory]
    [InlineData("Furgón", "FURGON")]
    [InlineData("furgon", "FURGON")]
    [InlineData("  FURGON ", "FURGON")]
    [InlineData("Furgón Refrigerado", "FURGON_REFRIGERADO")]
    [InlineData("FURGON_REFRIGERADO", "FURGON_REFRIGERADO")]
    [InlineData("estacas", "ESTACAS")]
    public void El_codigo_o_el_nombre_del_catalogo_se_guardan_con_el_codigo(string texto, string esperado) =>
        Assert.Equal(esperado, clsCarroceriaDeLinea.Resolver(texto, Catalogo));

    [Theory]
    [InlineData("Plataforma extra larga", "PLATAFORMA EXTRA LARGA")]
    [InlineData("Camabaja", "CAMABAJA")]
    public void Un_texto_que_no_esta_en_el_catalogo_se_conserva_en_mayusculas_y_sin_tildes(string texto, string esperado) =>
        Assert.Equal(esperado, clsCarroceriaDeLinea.Resolver(texto, Catalogo));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Sin_carroceria_no_se_inventa_ninguna(string? texto) => Assert.Null(clsCarroceriaDeLinea.Resolver(texto, Catalogo));

    [Fact]
    public void Sin_catalogo_se_normaliza_el_texto_y_el_largo_se_corta_a_100()
    {
        Assert.Equal("FURGON", clsCarroceriaDeLinea.Resolver("Furgón", null));
        Assert.Equal(100, clsCarroceriaDeLinea.Resolver(new string('a', 150), null)!.Length);
    }

    [Theory]
    [InlineData(ClaseViaje.Contenedor, null)]
    [InlineData(ClaseViaje.Contenedor, "Furgón")]
    [InlineData(ClaseViaje.Contenedor, "Estacas")]
    public void En_Contenedor_siempre_es_Portacontenedores_llegue_lo_que_llegue(ClaseViaje clase, string? recibida) =>
        Assert.Equal("PORTACONTENEDORES", clsCarroceriaDeLinea.ParaGuardar(clase, recibida, Catalogo));

    [Theory]
    [InlineData(ClaseViaje.Cupo, "Furgón", "FURGON")]
    [InlineData(ClaseViaje.CargaSuelta, "Estacas", "ESTACAS")]
    [InlineData(ClaseViaje.Extradimensionado, null, null)]
    [InlineData(null, "Furgón", "FURGON")]
    public void En_las_demas_clases_se_guarda_la_recibida_aunque_no_haya_vehiculo(ClaseViaje? clase, string? recibida, string? esperada) =>
        Assert.Equal(esperada, clsCarroceriaDeLinea.ParaGuardar(clase, recibida, Catalogo));

    [Theory]
    [InlineData("FURGON", "ESTACAS", "FURGON")]      // manda la de la línea
    [InlineData(null, "ESTACAS", "ESTACAS")]         // si está vacía, la de su configuración
    [InlineData("  ", "ESTACAS", "ESTACAS")]
    [InlineData(null, null, null)]
    public void La_carroceria_con_la_que_se_costea_es_la_de_la_linea_y_si_esta_vacia_la_de_su_vehiculo(string? linea, string? configuracion, string? esperada) =>
        Assert.Equal(esperada, clsCarroceriaDeLinea.Efectiva(linea, configuracion));

    // ---------------------------------------------------------------- tarifas de plaza

    [Theory]
    [InlineData("Furgón", "Cupo", "FURGON")]
    [InlineData("furgon", "Carga Suelta", "FURGON")]
    [InlineData("ESTACAS", "Cupo", "ESTACAS")]
    [InlineData("Portacontenedores", "Contenedor", "PORTACONTENEDORES")]
    [InlineData("PORTACONTENEDORES", "Cupo", "PORTACONTENEDORES")]
    public void La_carroceria_de_una_tarifa_se_guarda_con_el_codigo_del_catalogo_comparando_sin_tildes_ni_mayusculas(string texto, string claseViaje, string esperado) =>
        Assert.Equal(esperado, clsResolucionDeTarifaPlaza.ResolverCarroceria(texto, claseViaje, Catalogo));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Una_tarifa_sin_carroceria_aplica_a_cualquiera(string? texto) =>
        Assert.Null(clsResolucionDeTarifaPlaza.ResolverCarroceria(texto, "Cupo", Catalogo));

    [Fact]
    public void Una_carroceria_que_no_es_del_catalogo_se_rechaza()
    {
        var ex = Assert.Throws<clsValidationFailedException>(() => clsResolucionDeTarifaPlaza.ResolverCarroceria("Camabaja", "Cupo", Catalogo));

        Assert.Equal("CARROCERIA_INVALIDA", ex.Code);
        Assert.Contains("Camabaja", ex.Message);
    }

    [Fact]
    public void En_clase_Contenedor_solo_se_acepta_Portacontenedores_o_vacio()
    {
        Assert.Null(clsResolucionDeTarifaPlaza.ResolverCarroceria(null, "Contenedor", Catalogo));
        Assert.Equal("PORTACONTENEDORES", clsResolucionDeTarifaPlaza.ResolverCarroceria("portacontenedores", "contenedor", Catalogo));

        var ex = Assert.Throws<clsValidationFailedException>(() => clsResolucionDeTarifaPlaza.ResolverCarroceria("Furgón", "Contenedor", Catalogo));
        Assert.Equal("CARROCERIA_INVALIDA", ex.Code);
    }
}
