using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Moq;
using Nexo.Application.CasosDeUso.Cotizaciones;
using Nexo.Application.CasosDeUso.Cotizaciones.Interfaces;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Cotizaciones.Entidades;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;

namespace Nexo.Application.Tests.Cotizaciones;

/// <summary>El retorno del contenedor tiene su propio piso SICE-TAC: no se guarda por debajo, y en una línea que retorna es obligatorio al agregar.</summary>
public class clsPisoDeRetornoTests
{
    private const decimal Piso = 900_000m;

    // ---------------------------------------------------------------- la regla

    [Theory]
    [InlineData(899_999, false)]
    [InlineData(1, false)]
    [InlineData(900_000, true)]
    [InlineData(1_200_000, true)]
    public void Con_piso_solo_se_guarda_un_retorno_igual_o_mayor(int valor, bool seGuarda)
    {
        void Validar() => clsPisoDeRetorno.Validar(true, Piso, valor, esEdicion: false, confirmarSinPiso: false);

        if (seGuarda) Validar();
        else Assert.Equal("RETORNO_BAJO_PISO_SICETAC", Assert.Throws<clsValidationFailedException>(Validar).Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void Al_agregar_una_linea_que_retorna_el_retorno_vacio_o_en_cero_se_rechaza(int? valor)
    {
        var ex = Assert.Throws<clsValidationFailedException>(() =>
            clsPisoDeRetorno.Validar(true, Piso, valor, esEdicion: false, confirmarSinPiso: false));

        Assert.Equal("RETORNO_BAJO_PISO_SICETAC", ex.Code);
        Assert.Contains("por debajo del piso SICE-TAC del viaje vacío", ex.Message);
    }

    [Fact]
    public void Al_agregar_una_linea_que_no_retorna_y_sin_valor_no_hay_nada_que_validar() =>
        clsPisoDeRetorno.Validar(false, Piso, null, esEdicion: false, confirmarSinPiso: false);

    [Fact]
    public void Al_editar_vacio_significa_no_tocar_el_valor_guardado() =>
        clsPisoDeRetorno.Validar(true, Piso, null, esEdicion: true, confirmarSinPiso: false);

    [Fact]
    public void Al_editar_un_cero_se_rechaza_porque_es_un_valor_bajo_el_piso()
    {
        var ex = Assert.Throws<clsValidationFailedException>(() =>
            clsPisoDeRetorno.Validar(true, Piso, 0m, esEdicion: true, confirmarSinPiso: false));

        Assert.Equal("RETORNO_BAJO_PISO_SICETAC", ex.Code);
    }

    [Fact]
    public void Sin_piso_de_retorno_al_editar_un_valor_se_pide_confirmacion_con_su_propio_codigo()
    {
        var ex = Assert.Throws<clsConflictException>(() =>
            clsPisoDeRetorno.Validar(true, null, 500_000m, esEdicion: true, confirmarSinPiso: false));

        Assert.Equal("PISO_RETORNO_NO_VERIFICABLE", ex.Code);
        clsPisoDeRetorno.Validar(true, null, 500_000m, esEdicion: true, confirmarSinPiso: true);
    }

    [Fact]
    public void Sin_piso_de_retorno_al_agregar_se_guarda_sin_pedir_confirmacion() =>
        clsPisoDeRetorno.Validar(true, null, 500_000m, esEdicion: false, confirmarSinPiso: false);

    [Fact]
    public void Una_linea_que_no_retorna_y_sin_piso_no_pide_nada() =>
        clsPisoDeRetorno.Validar(false, null, 500_000m, esEdicion: true, confirmarSinPiso: false);

    // ---------------------------------------------------------------- agregar y editar

    private readonly Mock<ICotizacionRepository> _cotizaciones = new();
    private readonly Mock<ILineasSolicitudPort> _lineas = new();
    private readonly Mock<IPropuestaTarifaPort> _propuestas = new();
    private readonly Mock<IClavesSoloSicetacPort> _reglas = new();
    private readonly Mock<IUnitOfWork> _uow = new();

    private (Guid Cotizacion, Guid Linea, clsCotizacionLinea? Fila) Preparar(bool retorna, decimal? pisoRetorno, bool conFilaGuardada)
    {
        var solicitudId = Guid.NewGuid();
        var lineaId = Guid.NewGuid();
        var c = new clsCotizacion { Id = Guid.NewGuid(), SolicitudId = solicitudId, Estado = EstadoCotizacion.Borrador };
        clsCotizacionLinea? fila = null;
        if (conFilaGuardada)
        {
            fila = new clsCotizacionLinea { Id = Guid.NewGuid(), CotizacionId = c.Id, LineaSolicitudId = lineaId, ValorFlete = 3_000_000m, ValorRetornoContenedor = 950_000m, Fuente = FuenteFlete.Manual };
            c.Lineas.Add(fila);
        }
        _cotizaciones.Setup(r => r.ObtenerConLineasYConexosAsync(c.Id, It.IsAny<CancellationToken>())).ReturnsAsync(c);
        var linea = new clsLineaSolicitud { Id = lineaId, SolicitudId = solicitudId, RetornaContenedor = retorna };
        _lineas.Setup(l => l.ObtenerDeSolicitudAsync(lineaId, solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(linea);
        _lineas.Setup(l => l.ObtenerConRutaYVehiculoAsync(lineaId, solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(linea);
        _reglas.Setup(r => r.ClavesRutaVehiculoAsync(It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlySet<string>)new HashSet<string>());
        _propuestas.Setup(p => p.ProponerAsync(solicitudId, It.IsAny<CancellationToken>())).ReturnsAsync(new clsPropuestaSolicitudDto(solicitudId,
            [new clsPropuestaLineaDto(lineaId, "A → B", "C2", 1000, new clsCandidatoTarifaDto("sicetac", 2_000_000m, "", "", 1), null, null, null, null, "",
                RetornoContenedor: pisoRetorno is null ? null : new clsCandidatoTarifaDto("sicetac", pisoRetorno.Value, "", "", 1))], []));
        return (c.Id, lineaId, fila);
    }

    private clsAgregarLineaCotizacionCommandHandler Agregar() => new(
        _cotizaciones.Object, _lineas.Object, Mock.Of<ITarifasHistoricasPort>(), _propuestas.Object, Mock.Of<IAuditoriaPort>(),
        Mock.Of<ICurrentUserPort>(), TimeProvider.System, Mock.Of<IEstadoDeSolicitudPort>(), _uow.Object);

    private clsEditarLineaCotizacionCommandHandler Editar() => new(
        _cotizaciones.Object, _lineas.Object, _reglas.Object, _propuestas.Object, Mock.Of<IAuditoriaPort>(), Mock.Of<ICurrentUserPort>(), Mock.Of<IEstadoDeSolicitudPort>(), _uow.Object,
        Mock.Of<ITarifasCosteoPort>(), TimeProvider.System);

    [Theory]
    [InlineData(800_000, false)]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(900_000, true)]
    [InlineData(1_000_000, true)]
    public async Task Agregar_valida_el_retorno_contra_su_piso_y_no_el_del_flete(int? retorno, bool seGuarda)
    {
        var (cot, lin, _) = Preparar(retorna: true, Piso, conFilaGuardada: false);
        var comando = new clsAgregarLineaCotizacionCommand(cot, lin, 2_000_000m, retorno, "Manual");

        if (seGuarda)
            Assert.Single((await Agregar().Handle(comando)).Lineas);
        else
        {
            var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => Agregar().Handle(comando));
            Assert.Equal("RETORNO_BAJO_PISO_SICETAC", ex.Code);
            _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Fact]
    public async Task Agregar_con_el_flete_bajo_su_piso_sigue_dando_el_error_del_flete()
    {
        var (cot, lin, _) = Preparar(retorna: true, Piso, conFilaGuardada: false);

        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Agregar().Handle(new clsAgregarLineaCotizacionCommand(cot, lin, 1_000_000m, 1_000_000m, "Manual")));

        Assert.Equal("FLETE_BAJO_PISO_SICETAC", ex.Code);
    }

    [Fact]
    public async Task Editar_con_un_retorno_bajo_el_piso_se_rechaza_y_no_cambia_nada()
    {
        var (cot, lin, fila) = Preparar(retorna: true, Piso, conFilaGuardada: true);

        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Editar().Handle(new clsEditarLineaCotizacionCommand(cot, lin, 3_000_000m, 100_000m)));

        Assert.Equal("RETORNO_BAJO_PISO_SICETAC", ex.Code);
        Assert.Equal(950_000m, fila!.ValorRetornoContenedor);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Editar_sin_valor_de_retorno_conserva_el_guardado()
    {
        var (cot, lin, fila) = Preparar(retorna: true, Piso, conFilaGuardada: true);

        await Editar().Handle(new clsEditarLineaCotizacionCommand(cot, lin, 3_100_000m, null));

        Assert.Equal(950_000m, fila!.ValorRetornoContenedor);
        Assert.Equal(3_100_000m, fila.ValorFlete);
    }

    [Fact]
    public async Task Editar_un_retorno_sin_piso_verificable_pide_confirmacion_y_con_ella_guarda()
    {
        var (cot, lin, fila) = Preparar(retorna: true, pisoRetorno: null, conFilaGuardada: true);

        var ex = await Assert.ThrowsAsync<clsConflictException>(() =>
            Editar().Handle(new clsEditarLineaCotizacionCommand(cot, lin, 3_000_000m, 500_000m)));
        Assert.Equal("PISO_RETORNO_NO_VERIFICABLE", ex.Code);

        await Editar().Handle(new clsEditarLineaCotizacionCommand(cot, lin, 3_000_000m, 500_000m, ConfirmarSinPiso: true));
        Assert.Equal(500_000m, fila!.ValorRetornoContenedor);
    }
}
