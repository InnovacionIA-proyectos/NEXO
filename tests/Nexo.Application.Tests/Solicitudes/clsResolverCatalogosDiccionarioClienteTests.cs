using Moq;
using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.DiccionarioCliente.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Abstractions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.Tests.Solicitudes;

/// <summary>
/// Al resolver los textos de una línea para guardarlos, el vehículo se busca en este orden: diccionario del cliente, alias generales y
/// catálogo oficial; el mismo que muestra la vista previa de la importación.
/// </summary>
public class clsResolverCatalogosDiccionarioClienteTests
{
    private static readonly Guid Cliente = Guid.NewGuid();

    private readonly Mock<IRutasCatalogoPort> _rutas = new();
    private readonly Mock<IConfiguracionesVehiculoPort> _vehiculos = new();
    private readonly Mock<IAliasCatalogoPort> _alias = new();
    private readonly Mock<IVehiculosNexoPort> _vehiculosNexo = new();
    private readonly Mock<IMunicipiosRepository> _municipios = new();
    private readonly Mock<IDiccionarioClienteRepository> _diccionario = new();
    private readonly List<clsConfiguracionVehiculo> _agregados = [];

    public clsResolverCatalogosDiccionarioClienteTests()
    {
        _rutas.Setup(r => r.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _vehiculos.Setup(v => v.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _vehiculos.Setup(v => v.Agregar(It.IsAny<clsConfiguracionVehiculo>())).Callback<clsConfiguracionVehiculo>(_agregados.Add);
        _alias.Setup(a => a.MapaActivoAsync(clsAliasElemento.TipoVehiculo, It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<string, string>());
        _vehiculosNexo.Setup(v => v.ListarCodigosAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            [new clsCodigoVehiculoNexo("3S3", "Tractocamión 3S3"), new clsCodigoVehiculoNexo("C2", "Sencillo")]);
        _vehiculosNexo.Setup(v => v.ListarCarroceriasOficialesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(["FURGON"]);
        _vehiculosNexo.Setup(v => v.ListarCatalogoDeCarroceriasAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new clsCarroceriaDelCatalogo("FURGON", "Furgón")]);
        _diccionario.Setup(d => d.ListarAsync(It.IsAny<Guid?>(), true, clsTerminoCliente.TipoValor, null, true, It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    private clsResolverCatalogosDeLineasCommandHandler Handler() => new(
        _rutas.Object, _vehiculos.Object, _alias.Object, _vehiculosNexo.Object, _municipios.Object, Mock.Of<IUnitOfWork>(), _diccionario.Object);

    private void TerminoDelCliente(Guid cliente, string texto, string contexto, string concepto) =>
        _diccionario.Setup(d => d.ListarAsync(cliente, true, clsTerminoCliente.TipoValor, null, true, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new clsTerminoCliente
            {
                ClienteId = cliente, Termino = texto, TerminoNormalizado = clsResolucionDeCatalogos.Normalizar(texto),
                Tipo = clsTerminoCliente.TipoValor, Contexto = contexto, Concepto = concepto,
            },
        ]);

    private void Alias(string texto, string codigo) =>
        _alias.Setup(a => a.MapaActivoAsync(clsAliasElemento.TipoVehiculo, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<string, string> { [clsResolucionDeCatalogos.Normalizar(texto)] = codigo });

    private Task<IReadOnlyList<clsCatalogoLineaResueltoDto>> Resolver(string vehiculo, string? carroceria = null, Guid? cliente = null) =>
        Handler().Handle(new clsResolverCatalogosDeLineasCommand([new clsResolverCatalogoLineaInput("Bogotá", "Medellín", vehiculo, carroceria)], cliente));

    [Fact]
    public async Task Un_termino_que_solo_esta_en_el_diccionario_del_cliente_resuelve_oficial_y_sin_cuarentena()
    {
        TerminoDelCliente(Cliente, "Camion grande", "tipoVehiculo", "3S3");

        var r = await Resolver("camión grande", cliente: Cliente);

        var v = Assert.Single(_agregados);
        Assert.Equal("3S3", v.TipoVehiculo);
        Assert.True(v.EsCatalogoOficial);
        Assert.Equal(v.Id, Assert.Single(r).ConfigVehiculoId);
    }

    [Fact]
    public async Task Si_el_cliente_y_los_alias_generales_difieren_gana_el_cliente()
    {
        TerminoDelCliente(Cliente, "Camion grande", "tipoVehiculo", "3S3");
        Alias("Camion grande", "C2");

        await Resolver("Camion grande", cliente: Cliente);

        Assert.Equal("3S3", Assert.Single(_agregados).TipoVehiculo);
    }

    [Fact]
    public async Task Un_termino_solo_en_los_alias_sigue_resolviendo_igual_con_o_sin_cliente()
    {
        Alias("TB", "C2");

        await Resolver("tb", cliente: Cliente);
        await Resolver("tb");

        Assert.All(_agregados, v => Assert.Equal("C2", v.TipoVehiculo));
        Assert.Equal(2, _agregados.Count);
    }

    [Fact]
    public async Task El_termino_de_otro_cliente_no_se_le_aplica_y_el_texto_nace_en_cuarentena()
    {
        TerminoDelCliente(Guid.NewGuid(), "Camion grande", "tipoVehiculo", "3S3");

        await Resolver("Camion grande", cliente: Cliente);

        var v = Assert.Single(_agregados);
        Assert.Equal("Camion grande", v.TipoVehiculo);
        Assert.False(v.EsCatalogoOficial);
    }

    [Fact]
    public async Task Sin_cliente_el_texto_que_solo_esta_en_un_diccionario_de_cliente_nace_en_cuarentena()
    {
        TerminoDelCliente(Cliente, "Camion grande", "tipoVehiculo", "3S3");

        await Resolver("Camion grande");

        Assert.False(Assert.Single(_agregados).EsCatalogoOficial);
    }

    [Fact]
    public async Task Un_termino_del_cliente_que_apunta_a_un_vehiculo_que_no_esta_activo_se_ignora_y_sigue_el_alias()
    {
        TerminoDelCliente(Cliente, "Camion grande", "tipoVehiculo", "9Z9");
        Alias("Camion grande", "C2");

        await Resolver("Camion grande", cliente: Cliente);

        Assert.Equal("C2", Assert.Single(_agregados).TipoVehiculo);
    }

    [Fact]
    public async Task La_carroceria_se_traduce_con_el_diccionario_del_cliente_y_queda_con_el_codigo_del_catalogo()
    {
        TerminoDelCliente(Cliente, "Caja seca", "carroceria", "Furgón");

        var r = await Resolver("C2", "caja seca", Cliente);

        Assert.Equal("FURGON", Assert.Single(r).Carroceria);
        var v = Assert.Single(_agregados);
        Assert.Equal("Furgón", v.Carroceria);
        Assert.True(v.EsCatalogoOficial);   // con la carrocería traducida, «C2» + Furgón es una configuración oficial
    }
}
