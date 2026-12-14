using Nexo.Application.CasosDeUso.Catalogos;
using Nexo.Application.CasosDeUso.Solicitudes;

namespace Nexo.Application.Tests.Solicitudes;

/// <summary>La pieza que traduce el vehículo y la carrocería con el diccionario del cliente: la usan la vista previa y todo lo que guarda.</summary>
public class clsTraduccionDelClienteTests
{
    private static clsOficialidadDeVehiculos Oficialidad(params string[] codigos) =>
        new(codigos.ToDictionary(clsResolucionDeCatalogos.Normalizar), new HashSet<string>());

    private static clsTraduccionDelCliente Traduccion(params (string Campo, string Texto, string Valor)[] terminos) =>
        new(terminos.ToDictionary(t => (t.Campo, clsResolucionDeCatalogos.Normalizar(t.Texto)), t => t.Valor));

    [Fact]
    public void El_vehiculo_se_traduce_al_codigo_de_la_tabla_sin_importar_mayusculas_del_concepto()
    {
        var t = Traduccion(("tipoVehiculo", "Camion grande", "3s3"));

        Assert.Equal("3S3", t.Vehiculo(clsResolucionDeCatalogos.Normalizar("CAMIÓN GRANDE"), Oficialidad("3S3")));
    }

    [Fact]
    public void Un_vehiculo_que_no_esta_en_la_tabla_o_un_texto_sin_termino_no_se_traduce()
    {
        var t = Traduccion(("tipoVehiculo", "Camion grande", "9Z9"));

        Assert.Null(t.Vehiculo("CAMION GRANDE", Oficialidad("3S3")));
        Assert.Null(t.Vehiculo("OTRO TEXTO", Oficialidad("3S3")));
    }

    [Fact]
    public void Los_alias_con_el_cliente_por_encima_dejan_ganar_al_cliente_y_conservan_el_resto()
    {
        var t = Traduccion(("tipoVehiculo", "Camion grande", "3S3"), ("tipoVehiculo", "Roto", "9Z9"), ("carroceria", "Caja seca", "FURGON"));
        var generales = new Dictionary<string, string> { ["CAMION GRANDE"] = "C2", ["ROTO"] = "C2", ["TB"] = "2L2" };

        var r = t.AliasDeVehiculo(generales, Oficialidad("3S3", "C2", "2L2"));

        Assert.Equal("3S3", r["CAMION GRANDE"]);   // el cliente manda
        Assert.Equal("C2", r["ROTO"]);             // su término apunta a un código inactivo: queda el alias general
        Assert.Equal("2L2", r["TB"]);
        Assert.Equal(3, r.Count);                  // la carrocería no entra en los alias de vehículo
    }

    [Fact]
    public void La_carroceria_del_diccionario_reemplaza_al_texto_y_sin_termino_se_deja_tal_cual()
    {
        var t = Traduccion(("carroceria", "Caja seca", "Furgón"));

        Assert.Equal("Furgón", t.CarroceriaDeLinea("  caja  SECA "));
        Assert.Equal("Estacas", t.CarroceriaDeLinea("Estacas"));
        Assert.Null(t.CarroceriaDeLinea(null));
    }

    [Fact]
    public void Sin_diccionario_no_traduce_nada()
    {
        Assert.Null(clsTraduccionDelCliente.Vacia.Vehiculo("CAMION GRANDE", Oficialidad("3S3")));
        Assert.Equal("Furgon", clsTraduccionDelCliente.Vacia.CarroceriaDeLinea("Furgon"));
    }
}
