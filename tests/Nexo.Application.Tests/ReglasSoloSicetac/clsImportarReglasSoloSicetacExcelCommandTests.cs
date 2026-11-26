using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.DTOs;
using Nexo.Application.CasosDeUso.ReglasSoloSicetac.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Costeo.Entidades;
using Moq;

namespace Nexo.Application.Tests.ReglasSoloSicetac;

public class clsImportarReglasSoloSicetacExcelCommandTests
{
    private const string Medellin = "05001000";
    private const string Bogota = "11001000";

    private readonly Mock<IExcelReglasSoloSicetacPort> _excel = new();
    private readonly Mock<IReglasSoloSicetacRepository> _reglas = new();
    private readonly Mock<ITiposVehiculoPort> _tiposVehiculo = new();
    private readonly Mock<IMunicipiosRepository> _municipios = new();
    private readonly Mock<IUnitOfWork> _uow = new();

    public clsImportarReglasSoloSicetacExcelCommandTests() =>
        _municipios.Setup(m => m.ListarAsync(default)).ReturnsAsync(
        [
            new clsMunicipio { Id = 1, CodigoDane = Medellin, Municipio = "MEDELLIN", Departamento = "ANTIOQUIA", Pais = "CO" },
            new clsMunicipio { Id = 2, CodigoDane = Bogota, Municipio = "BOGOTA, D.C.", Departamento = "BOGOTA, D.C.", Pais = "CO" },
            new clsMunicipio { Id = 3, CodigoDane = "76001000", Municipio = "CALI", Departamento = "VALLE DEL CAUCA", Pais = "CO" },
        ]);

    private clsImportarReglasSoloSicetacExcelCommandHandler Handler() =>
        new(_excel.Object, _reglas.Object, _tiposVehiculo.Object, _municipios.Object, _uow.Object);

    private clsCrearReglasSoloSicetacEnLoteCommandHandler HandlerLote() =>
        new(_reglas.Object, _tiposVehiculo.Object, _municipios.Object, _uow.Object);

    private void SinReglasExistentes() =>
        _reglas.Setup(r => r.ClavesOrigenDestinoTipoVehiculoAsync(default))
            .ReturnsAsync((IReadOnlySet<string>)new HashSet<string>());

    private void ConCatalogo(params string[] codigos) =>
        _tiposVehiculo.Setup(t => t.ListarAsync(default))
            .ReturnsAsync(codigos.Select(c => new clsTipoVehiculoDto(c, c, true)).ToList());

    [Fact]
    public async Task Fila_valida_con_tipo_de_vehiculo_del_catalogo_se_crea()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>()))
            .Returns([new clsFilaReglaSoloSicetacDto(Medellin, Bogota, "3S3")]);
        List<clsReglaSoloSicetac>? agregadas = null;
        _reglas.Setup(r => r.AgregarRango(It.IsAny<IEnumerable<clsReglaSoloSicetac>>()))
            .Callback<IEnumerable<clsReglaSoloSicetac>>(rs => agregadas = rs.ToList());

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal(1, result.Creadas);
        Assert.Equal(0, result.Invalidas);
        Assert.Empty(result.Errores);
        Assert.NotNull(agregadas);
        var regla = Assert.Single(agregadas!);
        Assert.Equal((Medellin, Bogota, "3S3"), (regla.Origen, regla.Destino, regla.TipoVehiculo));
        _uow.Verify(u => u.SaveChangesAsync(default), Times.Once);
    }

    [Fact]
    public async Task Tipo_de_vehiculo_fuera_del_catalogo_se_rechaza_con_motivo_por_fila()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>()))
            .Returns([new clsFilaReglaSoloSicetacDto(Medellin, Bogota, "NO-EXISTE")]);

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal(1, result.Invalidas);
        Assert.Equal(0, result.Creadas);
        Assert.Contains(result.Errores, e => e.Contains("Fila 2") && e.Contains("NO-EXISTE"));
        _reglas.Verify(r => r.AgregarRango(It.IsAny<IEnumerable<clsReglaSoloSicetac>>()), Times.Never);
    }

    // S5-HU-22.1/#288: reimportar un export con reglas cuyo código SAP no trae (3S2, 2L3) las
    // contaba como "inválidas"; ya existen, así que son duplicadas. El catálogo solo se exige
    // para las reglas que de verdad se van a crear.
    [Fact]
    public async Task Regla_ya_existente_con_codigo_fuera_del_catalogo_es_duplicada_no_invalida()
    {
        _reglas.Setup(r => r.ClavesOrigenDestinoTipoVehiculoAsync(default))
            .ReturnsAsync((IReadOnlySet<string>)new HashSet<string> { $"{Medellin}|{Bogota}|2L3" });
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>()))
            .Returns([new clsFilaReglaSoloSicetacDto(Medellin, Bogota, "2L3"), new clsFilaReglaSoloSicetacDto("76001000", Bogota, "2L3")]);

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal(1, result.Duplicadas);   // la que ya está
        Assert.Equal(1, result.Invalidas);    // la nueva con un código que el catálogo no tiene
        Assert.Equal(0, result.Creadas);
    }

    [Fact]
    public async Task Fila_con_campo_vacio_se_rechaza_con_motivo_por_fila()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>()))
            .Returns([new clsFilaReglaSoloSicetacDto(Medellin, "", "3S3")]);

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal(1, result.Invalidas);
        Assert.Contains(result.Errores, e => e.Contains("Fila 2") && e.Contains("obligatorios"));
    }

    [Fact]
    public async Task Fila_duplicada_contra_una_regla_ya_existente_se_cuenta_y_reporta_sin_crear()
    {
        _reglas.Setup(r => r.ClavesOrigenDestinoTipoVehiculoAsync(default))
            .ReturnsAsync((IReadOnlySet<string>)new HashSet<string> { $"{Medellin}|{Bogota}|3S3" });
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>()))
            .Returns([new clsFilaReglaSoloSicetacDto(Medellin, Bogota, "3S3")]);

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal(1, result.Duplicadas);
        Assert.Equal(0, result.Creadas);
        Assert.Contains(result.Errores, e => e.Contains("Fila 2") && e.Contains("ya existe"));
    }

    [Fact]
    public async Task Fila_completamente_vacia_se_ignora_sin_contar_como_leida()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>()))
            .Returns([new clsFilaReglaSoloSicetacDto("", "", "")]);

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal(0, result.Filas);
        Assert.Empty(result.Errores);
    }

    // ---------------------------------------------------------------- origen y destino: código DANE del catálogo

    [Fact]
    public async Task Un_origen_o_destino_en_texto_se_rechaza_con_el_mensaje_de_la_fila_y_no_se_crea()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>())).Returns(
        [
            new clsFilaReglaSoloSicetacDto("Cartagena", Bogota, "3S3"),
            new clsFilaReglaSoloSicetacDto(Medellin, "Cali", "3S3"),
            new clsFilaReglaSoloSicetacDto("99999999", Bogota, "3S3"),
        ]);

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal((3, 0, 3), (result.Filas, result.Creadas, result.Invalidas));
        Assert.Equal("Fila 2: el origen 'Cartagena' no es un código DANE del catálogo de municipios.", result.Errores[0]);
        Assert.Equal("Fila 3: el destino 'Cali' no es un código DANE del catálogo de municipios.", result.Errores[1]);
        Assert.Equal("Fila 4: el origen '99999999' no es un código DANE del catálogo de municipios.", result.Errores[2]);
        _reglas.Verify(r => r.AgregarRango(It.IsAny<IEnumerable<clsReglaSoloSicetac>>()), Times.Never);
    }

    [Fact]
    public async Task Un_codigo_que_Excel_dejo_sin_el_cero_inicial_se_completa_y_se_guarda_con_los_8_digitos()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>())).Returns([new clsFilaReglaSoloSicetacDto("5001000", "11001000", "3s3")]);
        List<clsReglaSoloSicetac>? agregadas = null;
        _reglas.Setup(r => r.AgregarRango(It.IsAny<IEnumerable<clsReglaSoloSicetac>>())).Callback<IEnumerable<clsReglaSoloSicetac>>(rs => agregadas = rs.ToList());

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal(1, result.Creadas);
        Assert.Equal((Medellin, "3S3"), (agregadas![0].Origen, agregadas[0].TipoVehiculo));
    }

    [Fact]
    public async Task Dos_filas_iguales_en_el_archivo_son_una_creada_y_una_duplicada()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");
        _excel.Setup(e => e.Leer(It.IsAny<Stream>())).Returns(
            [new clsFilaReglaSoloSicetacDto(Medellin, Bogota, "3S3"), new clsFilaReglaSoloSicetacDto(Medellin, Bogota, "3S3")]);

        var result = await Handler().Handle(new clsImportarReglasSoloSicetacExcelCommand(Stream.Null));

        Assert.Equal((1, 1), (result.Creadas, result.Duplicadas));
    }

    // ---------------------------------------------------------------- lote

    [Fact]
    public async Task El_lote_crea_las_validas_y_reporta_cada_omitida_con_su_posicion()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");
        List<clsReglaSoloSicetac>? agregadas = null;
        _reglas.Setup(r => r.AgregarRango(It.IsAny<IEnumerable<clsReglaSoloSicetac>>())).Callback<IEnumerable<clsReglaSoloSicetac>>(rs => agregadas = rs.ToList());

        var resultado = await HandlerLote().Handle(new clsCrearReglasSoloSicetacEnLoteCommand(
        [
            new(Medellin, Bogota, "3S3"),
            new(Medellin, "Cartagena", "3S3"),
            new(Medellin, "76001000", "NO-EXISTE"),
            new(Medellin, Bogota, "3S3"),
            new(null, Bogota, "3S3"),
        ]));

        Assert.Equal(1, resultado.Creadas);
        Assert.Single(agregadas!);
        Assert.Equal(new[] { 2, 3, 4, 5 }, resultado.Omitidas.Select(o => o.Fila).ToArray());
        Assert.Contains("destino 'Cartagena' no es un código DANE", resultado.Omitidas[0].Motivo);
        Assert.Contains("no es un tipo de vehículo", resultado.Omitidas[1].Motivo);
        Assert.Contains("Ya existe", resultado.Omitidas[2].Motivo);
        Assert.Contains("obligatorios", resultado.Omitidas[3].Motivo);
        _uow.Verify(u => u.SaveChangesAsync(default), Times.Once);
    }

    [Fact]
    public async Task El_lote_sin_validas_no_guarda_nada()
    {
        SinReglasExistentes();
        ConCatalogo("3S3");

        var resultado = await HandlerLote().Handle(new clsCrearReglasSoloSicetacEnLoteCommand([new("Cartagena", Bogota, "3S3")]));

        Assert.Equal(0, resultado.Creadas);
        _uow.Verify(u => u.SaveChangesAsync(default), Times.Never);
    }

    [Fact]
    public async Task Un_lote_vacio_o_de_mas_de_mil_reglas_es_400()
    {
        var vacio = await Assert.ThrowsAsync<clsValidationFailedException>(() => HandlerLote().Handle(new clsCrearReglasSoloSicetacEnLoteCommand([])));
        Assert.Equal("REGLAS_REQUERIDAS", vacio.Code);

        var grande = Enumerable.Range(0, clsCrearReglasSoloSicetacEnLoteCommandHandler.MaxReglasPorLote + 1).Select(_ => new clsReglaEnLoteDto(Medellin, Bogota, "3S3")).ToList();
        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => HandlerLote().Handle(new clsCrearReglasSoloSicetacEnLoteCommand(grande)));
        Assert.Equal("DEMASIADAS_REGLAS", ex.Code);
    }
}
