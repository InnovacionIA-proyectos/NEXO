using Moq;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Enums;

namespace Nexo.Application.Tests.Solicitudes;

/// <summary>El nombre del comercial que se guarda con la solicitud y el texto de búsqueda de la Bandeja.</summary>
public class clsNombreComercialTests
{
    [Theory]
    [InlineData("María Pérez", "Usuario Portal", "María Pérez")]
    [InlineData("  María Pérez  ", "Usuario Portal", "María Pérez")]
    [InlineData(null, "Usuario Portal", "Usuario Portal")]
    [InlineData("", "Usuario Portal", "Usuario Portal")]
    [InlineData("   ", "  Usuario Portal ", "Usuario Portal")]
    [InlineData(null, null, null)]
    [InlineData("   ", "   ", null)]
    public void El_enviado_manda_y_si_no_viene_se_usa_el_del_usuario(string? enviado, string? usuario, string? esperado) =>
        Assert.Equal(esperado, clsNombreComercial.Resolver(enviado, usuario));

    [Fact]
    public void Doscientos_caracteres_se_aceptan_y_mas_de_doscientos_son_400()
    {
        Assert.Equal(200, clsNombreComercial.Limpiar(new string('A', 200))!.Length);

        var ex = Assert.Throws<clsValidationFailedException>(() => clsNombreComercial.Limpiar(new string('A', 201)));
        Assert.Equal("NOMBRE_COMERCIAL_DEMASIADO_LARGO", ex.Code);
    }

    [Fact]
    public void El_largo_se_mide_sin_los_espacios_sobrantes() =>
        Assert.Equal(200, clsNombreComercial.Limpiar("  " + new string('A', 200) + "  ")!.Length);

    [Fact]
    public void El_nombre_del_usuario_no_pasa_de_200_porque_la_columna_no_lo_admite() =>
        Assert.Equal(200, clsNombreComercial.Resolver(null, new string('B', 300))!.Length);

    [Fact]
    public async Task La_bandeja_manda_el_texto_a_la_consulta_y_devuelve_el_nombre_del_comercial()
    {
        var repo = new Mock<ISolicitudesRepository>();
        repo.Setup(r => r.ParametrosScoreAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new Nexo.Domain.Priorizacion.Entidades.clsParametrosScore());
        repo.Setup(r => r.BandejaFilasAsync(It.IsAny<string?>(), It.IsAny<EstadoSolicitud?>(), It.IsAny<DateTimeOffset?>(), It.IsAny<DateTimeOffset?>(),
                It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new clsBandejaFilaRaw(Guid.NewGuid(), "ACME", TipoSolicitud.Spot, EstadoSolicitud.Pendiente, null, null, null, DateTimeOffset.UtcNow, 1, null, 1, 0, 0,
                NombreComercial: "José Rodríguez")]);
        var usuario = new Mock<ICurrentUserPort>();
        var handler = new clsObtenerBandejaQueryHandler(repo.Object, TimeProvider.System, usuario.Object);

        var pagina = await handler.Handle(new clsObtenerBandejaQuery(new clsBandejaFiltro(null, null, null, null, Q: "  garcía  ")));

        Assert.Equal("José Rodríguez", Assert.Single(pagina.Items).NombreComercial);
        repo.Verify(r => r.BandejaFilasAsync("pendientes", null, null, null, null, null, "garcía", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Sin_texto_la_consulta_va_sin_filtro()
    {
        var repo = new Mock<ISolicitudesRepository>();
        repo.Setup(r => r.ParametrosScoreAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new Nexo.Domain.Priorizacion.Entidades.clsParametrosScore());
        repo.Setup(r => r.BandejaFilasAsync(It.IsAny<string?>(), It.IsAny<EstadoSolicitud?>(), It.IsAny<DateTimeOffset?>(), It.IsAny<DateTimeOffset?>(),
                It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var handler = new clsObtenerBandejaQueryHandler(repo.Object, TimeProvider.System, Mock.Of<ICurrentUserPort>());

        await handler.Handle(new clsObtenerBandejaQuery(new clsBandejaFiltro(null, null, null, null, Q: "   ")));

        repo.Verify(r => r.BandejaFilasAsync(It.IsAny<string?>(), null, null, null, null, null, null, It.IsAny<CancellationToken>()), Times.Once);
    }
}
