using Moq;
using Nexo.Application.CasosDeUso.ServiciosConexos;
using Nexo.Application.CasosDeUso.ServiciosConexos.DTOs;
using Nexo.Application.CasosDeUso.ServiciosConexos.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.Tests.ServiciosConexos;

/// <summary>El municipio de origen y de destino de los servicios conexos: qué lleva cada tipo, crear, editar y la carga por lote.</summary>
public class clsMunicipiosDelServicioTests
{
    private static readonly IReadOnlySet<int> Catalogo = new HashSet<int> { 10, 20, 30 };

    private readonly Mock<IServiciosConexosRepository> _repo = new();
    private readonly Mock<IMunicipiosRepository> _municipios = new();
    private readonly Mock<ICurrentUserPort> _usuario = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly List<clsServicioConexo> _agregados = [];

    public clsMunicipiosDelServicioTests()
    {
        _municipios.Setup(m => m.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            (IReadOnlyList<clsMunicipio>)Catalogo.Select(id => new clsMunicipio { Id = id, Municipio = $"M{id}" }).ToList());
        _repo.Setup(r => r.ClavesDimensionesAsync(It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<string>)[]);
        _repo.Setup(r => r.ExisteDimensionesAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _repo.Setup(r => r.Agregar(It.IsAny<clsServicioConexo>())).Callback<clsServicioConexo>(_agregados.Add);
    }

    private static clsServicioEnLoteDto Fila(
        string tipo, int? origen, int? destino, string codigo = "COD", string? ciudad = null, string? destinoTexto = null) =>
        new(codigo, tipo, ciudad, destinoTexto, null, null, null, 1000m, null, "Por unidad", new DateOnly(2026, 12, 31), null, true, origen, destino);

    private Task<clsLoteServiciosResultDto> Lote(params clsServicioEnLoteDto[] filas) =>
        new clsCrearServiciosConexosEnLoteCommandHandler(_repo.Object, _municipios.Object, _usuario.Object, _uow.Object)
            .Handle(new clsCrearServiciosConexosEnLoteCommand(filas));

    private Task<clsServicioConexoDto> Crear(string tipo, int? origen, int? destino) =>
        new clsCrearServicioConexoCommandHandler(_repo.Object, _municipios.Object, _usuario.Object, _uow.Object)
            .Handle(new clsCrearServicioConexoCommand("COD", tipo, "CALI", null, null, null, null, 1000m, "Por unidad",
                new DateOnly(2026, 12, 31), null, true, null, origen, destino));

    // ---- qué lleva cada tipo

    [Theory]
    [InlineData("Almacenamiento", true, false)]
    [InlineData("ITR", true, false)]
    [InlineData("Acompañante vehicular total en moto", true, true)]
    [InlineData("Acompañante vehicular parcial en moto armada", true, true)]
    [InlineData("Precinto (Sello) Barra Satelital", false, false)]
    [InlineData("Precinto", false, false)]
    [InlineData("Otro servicio", false, false)]
    public void Cada_tipo_lleva_solo_los_municipios_que_le_corresponden(string tipo, bool origen, bool destino)
    {
        var exige = clsMunicipiosDelServicio.DelTipo(tipo);

        Assert.Equal(origen, exige.Origen);
        Assert.Equal(destino, exige.Destino);
    }

    [Fact]
    public void Validar_guarda_solo_los_extremos_que_el_tipo_usa()
    {
        var (origen, destino) = clsMunicipiosDelServicio.Validar("Almacenamiento", 10, 20, Catalogo, e => e);
        Assert.Equal(10, origen);
        Assert.Null(destino);

        var (po, pd) = clsMunicipiosDelServicio.Validar("Precinto", 10, 20, Catalogo, e => e);
        Assert.Null(po);
        Assert.Null(pd);
    }

    [Theory]
    [InlineData(null, "origen")]
    [InlineData(999, "origen")]
    public void Validar_rechaza_un_origen_que_falta_o_que_no_existe(int? id, string extremo)
    {
        var ex = Assert.Throws<clsValidationFailedException>(() =>
            clsMunicipiosDelServicio.Validar("ITR", id, null, Catalogo, e => $"de {e}"));

        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex.Code);
        Assert.Equal($"de {extremo}", ex.Message);
    }

    [Fact]
    public void Validar_exige_el_destino_en_el_acompanamiento()
    {
        var ex = Assert.Throws<clsValidationFailedException>(() =>
            clsMunicipiosDelServicio.Validar("Acompañante vehicular total en auto", 10, null, Catalogo, e => e));

        Assert.Equal("destino", ex.Message);
    }

    // ---- crear

    [Fact]
    public async Task Crear_un_almacenamiento_guarda_el_municipio_y_lo_devuelve()
    {
        var dto = await Crear("Almacenamiento", 10, null);

        Assert.Equal(10, dto.OrigenMunicipioId);
        Assert.Null(dto.DestinoMunicipioId);
        Assert.Equal(10, Assert.Single(_agregados).OrigenMunicipioId);
    }

    [Fact]
    public async Task Crear_un_acompanamiento_guarda_origen_y_destino()
    {
        var dto = await Crear("Acompañante vehicular total en moto", 10, 20);

        Assert.Equal(10, dto.OrigenMunicipioId);
        Assert.Equal(20, dto.DestinoMunicipioId);
    }

    [Theory]
    [InlineData("Almacenamiento", null, null)]
    [InlineData("ITR", 999, null)]
    [InlineData("Acompañante vehicular total en moto", 10, null)]
    [InlineData("Acompañante vehicular total en moto", 10, 999)]
    public async Task Crear_sin_municipio_o_con_uno_que_no_existe_se_rechaza(string tipo, int? origen, int? destino)
    {
        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => Crear(tipo, origen, destino));

        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex.Code);
        Assert.Empty(_agregados);
    }

    [Fact]
    public async Task Crear_un_precinto_no_lleva_municipio_aunque_lo_manden()
    {
        var dto = await Crear("Precinto (Sello) Barra Satelital", 10, 20);

        Assert.Null(dto.OrigenMunicipioId);
        Assert.Null(dto.DestinoMunicipioId);
    }

    // ---- editar

    private Task<clsServicioConexoDto> Editar(clsServicioConexo s, int? origen, int? destino)
    {
        _repo.Setup(r => r.ObtenerAsync(s.Id, It.IsAny<CancellationToken>())).ReturnsAsync(s);
        return new clsEditarServicioConexoCommandHandler(_repo.Object, _municipios.Object, _usuario.Object, _uow.Object)
            .Handle(new clsEditarServicioConexoCommand(s.Id, null, null, null, null, null, null, null, 1500m, null, null, null, null, null, false, origen, destino));
    }

    private static clsServicioConexo Existente(int? origen = null, int? destino = null) => new()
    {
        Id = Guid.NewGuid(), CodigoServicio = "ALM", TipoServicio = "Almacenamiento", Origen = "CALI", CostoUnitario = 1000m,
        Unidad = "Por estiba", Vigencia = new DateOnly(2026, 1, 1), OrigenMunicipioId = origen, DestinoMunicipioId = destino,
    };

    [Fact]
    public async Task Editar_cambia_el_municipio_que_viene()
    {
        var s = Existente(origen: 10);

        var dto = await Editar(s, 20, null);

        Assert.Equal(20, dto.OrigenMunicipioId);
    }

    [Fact]
    public async Task Editar_sin_municipio_no_lo_toca_aunque_el_servicio_no_tenga()
    {
        var sinMunicipio = Existente();
        var conMunicipio = Existente(origen: 10, destino: 30);

        var a = await Editar(sinMunicipio, null, null);
        var b = await Editar(conMunicipio, null, null);

        Assert.Null(a.OrigenMunicipioId);
        Assert.Equal(10, b.OrigenMunicipioId);
        Assert.Equal(30, b.DestinoMunicipioId);
    }

    [Fact]
    public async Task Editar_con_un_municipio_que_no_existe_se_rechaza_y_no_cambia_nada()
    {
        var s = Existente(origen: 10);

        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => Editar(s, 999, null));

        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex.Code);
        Assert.Equal(10, s.OrigenMunicipioId);
        Assert.Equal(1000m, s.CostoUnitario);
    }

    // ---- lote

    [Fact]
    public async Task Lote_crea_las_validas_y_reporta_las_omitidas_con_su_fila_y_motivo()
    {
        var r = await Lote(
            Fila("Almacenamiento", 10, null, "A", ciudad: "CALI"),
            Fila("Almacenamiento", null, null, "B", ciudad: "BOGOTA"),
            Fila("ITR", 999, null, "C", ciudad: "CARTAGENA"),
            Fila("Acompañante vehicular total en moto", 10, null, "D", ciudad: "CALI", destinoTexto: "BOGOTA"),
            Fila("Precinto (Sello) Barra Satelital", null, null, "E"));

        Assert.Equal(2, r.Creadas);
        Assert.Equal(new[] { "Fila 2: el municipio de origen no está en el catálogo",
                      "Fila 3: el municipio de origen no está en el catálogo",
                      "Fila 4: el municipio de destino no está en el catálogo" }, r.Omitidas.Select(o => o.Motivo).ToArray());
        Assert.Equal(new[] { 2, 3, 4 }, r.Omitidas.Select(o => o.Fila).ToArray());
        Assert.Equal(new[] { "A", "E" }, _agregados.Select(s => s.CodigoServicio).ToArray());
        Assert.Equal(10, _agregados[0].OrigenMunicipioId);
        Assert.Null(_agregados[1].OrigenMunicipioId);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Lote_omite_los_que_ya_existen_y_los_repetidos_dentro_del_mismo_lote()
    {
        _repo.Setup(r => r.ClavesDimensionesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<string>)["EXISTE|CALI|NO APLICA|NO APLICA|NO APLICA|NO APLICA"]);

        var r = await Lote(
            Fila("Almacenamiento", 10, null, "EXISTE", ciudad: "CALI"),
            Fila("Almacenamiento", 10, null, "NUEVO", ciudad: "CALI"),
            Fila("Almacenamiento", 20, null, "nuevo", ciudad: "CALI"));

        Assert.Equal(1, r.Creadas);
        Assert.Equal(new[] { 1, 3 }, r.Omitidas.Select(o => o.Fila).ToArray());
        Assert.All(r.Omitidas, o => Assert.Contains("Ya existe", o.Motivo));
    }

    [Fact]
    public async Task Lote_con_datos_invalidos_omite_solo_esa_fila()
    {
        var sinUnidad = Fila("Almacenamiento", 10, null, "A", ciudad: "CALI") with { Unidad = " " };
        var sinCosto = Fila("Almacenamiento", 10, null, "B", ciudad: "CALI") with { CostoUnitario = null };
        var sinCodigo = Fila("Almacenamiento", 10, null, "", ciudad: "CALI");

        var r = await Lote(sinUnidad, sinCosto, sinCodigo, Fila("Almacenamiento", 10, null, "OK", ciudad: "CALI"));

        Assert.Equal(1, r.Creadas);
        Assert.Equal(new[] { 1, 2, 3 }, r.Omitidas.Select(o => o.Fila).ToArray());
        Assert.All(r.Omitidas, o => Assert.StartsWith("Fila ", o.Motivo));
    }

    [Fact]
    public async Task Lote_sin_servicios_o_con_demasiados_se_rechaza()
    {
        await Assert.ThrowsAsync<clsValidationFailedException>(() => Lote());

        var demasiados = Enumerable.Range(0, clsCrearServiciosConexosEnLoteCommandHandler.MaxServiciosPorLote + 1)
            .Select(i => Fila("Precinto", null, null, $"C{i}")).ToArray();
        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => Lote(demasiados));
        Assert.Equal("DEMASIADOS_SERVICIOS", ex.Code);
    }

    [Fact]
    public async Task Lote_sin_ninguna_valida_no_guarda()
    {
        var r = await Lote(Fila("Almacenamiento", null, null, "A", ciudad: "CALI"));

        Assert.Equal(0, r.Creadas);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
