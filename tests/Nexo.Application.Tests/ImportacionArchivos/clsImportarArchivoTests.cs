using Moq;
using Nexo.Application.CasosDeUso.ImportacionArchivos;
using Nexo.Application.CasosDeUso.ImportacionArchivos.DTOs;
using Nexo.Application.CasosDeUso.LecturaExcel;
using Nexo.Application.CasosDeUso.LecturaExcel.DTOs;
using Nexo.Application.CasosDeUso.MapeoExcel;
using Nexo.Application.CasosDeUso.MapeoExcel.DTOs;
using Nexo.Application.CasosDeUso.MapeoExcel.Normalizacion;
using Nexo.Application.CasosDeUso.PlantillasMapeo;
using Nexo.Application.CasosDeUso.PlantillasMapeo.DTOs;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.DTOs;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;

namespace Nexo.Application.Tests.ImportacionArchivos;

/// <summary>
/// La importación en un solo paso: la escalera sin IA → con IA, el estado de cada fila (listo, revisar, error), la hoja y fila de origen, la tolerancia
/// a una IA caída o sin cupo, y guardar el formato. Todos los pasos son simulados: ninguna prueba llama a la IA.
/// </summary>
public class clsImportarArchivoTests
{
    private static readonly Guid Cliente = Guid.NewGuid();

    private readonly Mock<ICommandHandler<clsLeerEstructuraCommand, clsLecturaEstructuraDto>> _leer = new();
    private readonly Mock<IQueryHandler<clsSugerirMapeoExcelQuery, clsSugerenciaMapeoDto>> _sugerir = new();
    private readonly Mock<IQueryHandler<clsAplicarMapeoExcelQuery, clsResultadoAplicarMapeoDto>> _aplicar = new();
    private readonly Mock<IQueryHandler<clsNormalizarValoresQuery, clsResultadoNormalizacionDto>> _normalizar = new();
    private readonly Mock<ICommandHandler<clsGuardarRecetaLecturaCommand, clsRecetaGuardadaResultadoDto>> _guardarReceta = new();
    private readonly Mock<ICommandHandler<clsGuardarPlantillaMapeoCommand, clsPlantillaGuardadaDto>> _guardarPlantilla = new();
    private readonly Mock<IAsistenteIaPort> _ia = new();

    private clsImportarArchivoCommandHandler Handler() => new(
        _leer.Object, _sugerir.Object, _aplicar.Object, _normalizar.Object, _guardarReceta.Object, _guardarPlantilla.Object,
        new clsClienteDeImportacion(Mock.Of<IClientesPort>(), Mock.Of<IClientesDwPort>(), Mock.Of<IProspectosDwPort>()), _ia.Object);

    private static clsImportarArchivoCommand Comando(
        string? instrucciones = null, bool guardar = false, Guid? cliente = null, IReadOnlyList<clsColumnaAAplicar>? mapeo = null, string nombre = "tarifas.xlsx") =>
        new(new MemoryStream([1, 2, 3]), nombre, cliente ?? Cliente, null, instrucciones, null, mapeo, guardar);

    // ---------------------------------------------------------------- piezas de prueba

    private static clsHojaExcelDto Tabla(int filas = 3, IReadOnlyList<int>? origen = null) => new(
        "Hoja1", 1, ["Origen", "Destino", "Vehiculo"],
        Enumerable.Range(0, filas).Select(_ => (IReadOnlyList<string>)["Bello", "Neiva", "Turbo"]).ToList(), filas, origen);

    private static clsLecturaEstructuraDto Lectura(bool ia = false, string origen = "automatica", params clsHojaExcelDto[] tablas) => new(
        "tarifas.xlsx", origen, null, null, ia, ia ? null : clsMotivosSinIa.NoUsada, new clsRecetaLectura(clsRecetaLectura.VersionActual, []),
        null, [], [], tablas.Length == 0 ? [Tabla()] : tablas, [], null);

    private static clsSugerenciaMapeoDto Sugerencia(bool ia = false, Guid? plantilla = null) => new(
        ia, ia ? null : clsMotivosSinIa.NoUsada,
        [
            new(0, "Origen", "origen", "ninguna", 1, ia ? "ia" : "diccionario", null),
            new(1, "Destino", "destino", "ninguna", 1, ia ? "ia" : "diccionario", null),
            new(2, "Vehiculo", "tipoVehiculo", "ninguna", 1, ia ? "ia" : "diccionario", null),
        ], [], plantilla);

    private static clsLineaImportadaDto Linea(int fila, string origen = "Bello", string destino = "Neiva", string? vehiculo = "Turbo", string? lineaNegocio = null, string? carroceria = null) =>
        new(fila, origen, destino, vehiculo, carroceria, null, lineaNegocio, null, null, null, null, null, null, null, null, null, null, 100m, null, null, null, null);

    private static clsResultadoAplicarMapeoDto Aplicado(int vacias = 0, IReadOnlyList<clsErrorDeFilaDto>? errores = null, params clsLineaImportadaDto[] lineas) =>
        new(lineas.Length + (errores?.Select(e => e.Fila).Distinct().Count() ?? 0) + vacias, vacias, errores?.Select(e => e.Fila).Distinct().Count() ?? 0,
            lineas, errores ?? [], errores?.Count ?? 0);

    private static clsValorNormalizadoDto Valor(
        string campo, string texto, string estado = "resuelto", string? codigo = "X", string origen = "catalogo", double confianza = 1, int? municipio = null,
        IReadOnlyList<clsCandidatoCiudadDto>? candidatos = null) =>
        new(campo, texto, estado, codigo, codigo, municipio, origen, confianza, null, candidatos);

    private static clsResultadoNormalizacionDto Normalizado(params clsValorNormalizadoDto[] valores) => new(false, clsMotivosSinIa.NoUsada, valores.Length, valores);

    /// <summary>Todo resuelto por reglas: ciudades con id y el vehículo con su código.</summary>
    private static clsValorNormalizadoDto[] TodoResuelto() =>
    [
        Valor("ciudad", "Bello", codigo: "05088000", municipio: 11), Valor("ciudad", "Neiva", codigo: "41001000", municipio: 22),
        Valor("tipoVehiculo", "Turbo", codigo: "2L2"),
    ];

    private void Escenario(clsLecturaEstructuraDto lectura, clsResultadoAplicarMapeoDto aplicado, params clsValorNormalizadoDto[] normalizados)
    {
        _leer.Setup(h => h.Handle(It.IsAny<clsLeerEstructuraCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(lectura);
        _sugerir.Setup(h => h.Handle(It.IsAny<clsSugerirMapeoExcelQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(Sugerencia());
        _aplicar.Setup(h => h.Handle(It.IsAny<clsAplicarMapeoExcelQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(aplicado);
        _normalizar.Setup(h => h.Handle(It.IsAny<clsNormalizarValoresQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(Normalizado(normalizados));
        _ia.Setup(i => i.Habilitada(It.IsAny<clsFuncionIa>())).Returns(true);
    }

    // ---------------------------------------------------------------- la escalera

    [Fact]
    public async Task Si_la_primera_pasada_sin_IA_alcanza_la_IA_no_se_llama_nunca()
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1), Linea(2), Linea(3)]), TodoResuelto());

        var r = await Handler().Handle(Comando(), default);

        _leer.Verify(h => h.Handle(It.Is<clsLeerEstructuraCommand>(c => c.UsarIa), It.IsAny<CancellationToken>()), Times.Never);
        _sugerir.Verify(h => h.Handle(It.Is<clsSugerirMapeoExcelQuery>(c => c.UsarIa), It.IsAny<CancellationToken>()), Times.Never);
        _normalizar.Verify(h => h.Handle(It.IsAny<clsNormalizarValoresQuery>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(clsEscaleraDeImportacion.SinIa, r.Tiempos.Escalera);
        Assert.Equal(0, r.Tiempos.LlamadasIa);
        Assert.Equal(3, r.Totales.Listas);
    }

    private static clsResultadoAplicarMapeoDto Insuficiente() =>
        Aplicado(errores: [new(1, "origen", "X", "mal"), new(2, "origen", "X", "mal")], lineas: [Linea(3)]);

    [Fact]
    public async Task Si_sin_IA_no_alcanza_primero_se_le_pide_a_la_IA_solo_el_mapeo_y_se_reutiliza_la_lectura()
    {
        _ia.Setup(i => i.Habilitada(It.IsAny<clsFuncionIa>())).Returns(true);
        _leer.Setup(h => h.Handle(It.IsAny<clsLeerEstructuraCommand>(), It.IsAny<CancellationToken>())).ReturnsAsync(Lectura());
        _sugerir.Setup(h => h.Handle(It.IsAny<clsSugerirMapeoExcelQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((clsSugerirMapeoExcelQuery q, CancellationToken _) => Sugerencia(q.UsarIa));
        _aplicar.SetupSequence(h => h.Handle(It.IsAny<clsAplicarMapeoExcelQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Insuficiente()).ReturnsAsync(Aplicado(lineas: [Linea(1), Linea(2), Linea(3)]));
        _normalizar.Setup(h => h.Handle(It.IsAny<clsNormalizarValoresQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(Normalizado(TodoResuelto()));

        var r = await Handler().Handle(Comando(), default);

        Assert.Equal(clsEscaleraDeImportacion.IaEnMapeo, r.Tiempos.Escalera);
        Assert.Equal(3, r.Totales.Listas);
        Assert.Contains(r.Avisos, a => a.Contains("se usó la IA"));
        // La receta no se vuelve a pedir: la lectura de la primera pasada se reutilizó; la única llamada a la IA fue la del mapeo.
        _leer.Verify(h => h.Handle(It.IsAny<clsLeerEstructuraCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        _leer.Verify(h => h.Handle(It.Is<clsLeerEstructuraCommand>(c => c.UsarIa), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(1, r.Tiempos.LlamadasIa);
    }

    [Fact]
    public async Task Si_tampoco_alcanza_con_la_IA_en_el_mapeo_se_le_pide_tambien_la_receta_y_gana_la_que_da_mas_filas()
    {
        _ia.Setup(i => i.Habilitada(It.IsAny<clsFuncionIa>())).Returns(true);
        _leer.Setup(h => h.Handle(It.Is<clsLeerEstructuraCommand>(c => !c.UsarIa), It.IsAny<CancellationToken>())).ReturnsAsync(Lectura());
        _leer.Setup(h => h.Handle(It.Is<clsLeerEstructuraCommand>(c => c.UsarIa), It.IsAny<CancellationToken>())).ReturnsAsync(Lectura(ia: true, origen: "ia"));
        _sugerir.Setup(h => h.Handle(It.IsAny<clsSugerirMapeoExcelQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((clsSugerirMapeoExcelQuery q, CancellationToken _) => Sugerencia(q.UsarIa));
        _aplicar.SetupSequence(h => h.Handle(It.IsAny<clsAplicarMapeoExcelQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Insuficiente()).ReturnsAsync(Insuficiente()).ReturnsAsync(Aplicado(lineas: [Linea(1), Linea(2), Linea(3)]));
        _normalizar.Setup(h => h.Handle(It.IsAny<clsNormalizarValoresQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(Normalizado(TodoResuelto()));

        var r = await Handler().Handle(Comando(), default);

        Assert.Equal(clsEscaleraDeImportacion.IaEnRecetaYMapeo, r.Tiempos.Escalera);
        Assert.Equal("ia", r.Lectura.OrigenReceta);
        Assert.Equal(3, r.Totales.Listas);
        Assert.Equal(3, r.Tiempos.LlamadasIa); // el mapeo de la segunda pasada, la receta y el mapeo de la tercera
    }

    [Fact]
    public async Task Si_la_IA_no_mejora_el_resultado_se_queda_con_la_primera_pasada()
    {
        Escenario(Lectura(), Insuficiente(), TodoResuelto());

        var r = await Handler().Handle(Comando(), default);

        Assert.Equal(clsEscaleraDeImportacion.SinIa, r.Tiempos.Escalera);
        Assert.Equal("automatica", r.Lectura.OrigenReceta);
        Assert.Equal(1, r.Totales.Listas);
        Assert.Equal(2, r.Totales.ConError);
    }

    [Fact]
    public async Task Sin_IA_habilitada_no_hay_segunda_pasada()
    {
        Escenario(Lectura(), Aplicado(errores: [new(1, "origen", "X", "mal")], lineas: []));
        _ia.Setup(i => i.Habilitada(It.IsAny<clsFuncionIa>())).Returns(false);

        var r = await Handler().Handle(Comando(), default);

        _leer.Verify(h => h.Handle(It.IsAny<clsLeerEstructuraCommand>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(clsEscaleraDeImportacion.SinIa, r.Tiempos.Escalera);
    }

    [Fact]
    public async Task Con_instrucciones_va_directo_a_la_IA_sin_una_pasada_previa_sin_ella()
    {
        Escenario(Lectura(ia: true, origen: "ia"), Aplicado(lineas: [Linea(1)]), TodoResuelto());

        var r = await Handler().Handle(Comando(instrucciones: "la tabla empieza en la fila 5"), default);

        _leer.Verify(h => h.Handle(It.Is<clsLeerEstructuraCommand>(c => !c.UsarIa), It.IsAny<CancellationToken>()), Times.Never);
        _leer.Verify(h => h.Handle(It.Is<clsLeerEstructuraCommand>(c => c.UsarIa && c.Instrucciones == "la tabla empieza en la fila 5"), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(clsEscaleraDeImportacion.IaDirecta, r.Tiempos.Escalera);
    }

    [Fact]
    public async Task Si_la_IA_llega_al_tope_diario_el_archivo_se_lee_sin_ella_y_se_avisa()
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1)]), TodoResuelto());
        _leer.Setup(h => h.Handle(It.Is<clsLeerEstructuraCommand>(c => c.UsarIa), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new clsLimiteExcedidoException("IA_TOPE_DIARIO", "tope"));

        var r = await Handler().Handle(Comando(instrucciones: "ajusta"), default);

        Assert.Equal(1, r.Totales.Listas);
        Assert.Contains(r.Avisos, a => a.Contains("tope diario"));
    }

    [Fact]
    public async Task Si_la_IA_llega_al_tope_en_la_normalizacion_se_repite_solo_con_reglas_y_se_avisa()
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1)]));
        _normalizar.Setup(h => h.Handle(It.Is<clsNormalizarValoresQuery>(q => q.UsarIa), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new clsLimiteExcedidoException("IA_TOPE_DIARIO", "tope"));
        _normalizar.Setup(h => h.Handle(It.Is<clsNormalizarValoresQuery>(q => !q.UsarIa), It.IsAny<CancellationToken>())).ReturnsAsync(Normalizado(TodoResuelto()));

        var r = await Handler().Handle(Comando(), default);

        Assert.Equal(1, r.Totales.Listas);
        Assert.Contains(r.Avisos, a => a.Contains("tope diario"));
    }

    // ---------------------------------------------------------------- el estado de cada fila

    [Fact]
    public async Task Cada_fila_dice_su_hoja_y_la_fila_de_origen_y_las_filas_de_error_tambien()
    {
        var tabla = Tabla(3, origen: [7, 9, 12]);
        Escenario(Lectura(tablas: tabla), Aplicado(errores: [new(2, "peso", "NUMERO_INVALIDO", "«abc» no es un número")], lineas: [Linea(1), Linea(3)]), TodoResuelto());

        var r = await Handler().Handle(Comando(), default);

        var filas = Assert.Single(r.Tablas).Filas;
        Assert.Equal([7, 9, 12], filas.Select(f => f.Fila));
        Assert.All(filas, f => Assert.Equal("Hoja1", f.Hoja));
        var error = filas[1];
        Assert.Equal(clsEstadosDeImportacion.Error, error.Estado);
        Assert.Null(error.Linea);
        Assert.Equal("NUMERO_INVALIDO", Assert.Single(error.Motivos).Codigo);
        Assert.Equal(1, r.Totales.ConError);
        Assert.Equal(2, r.Totales.Listas);
    }

    [Fact]
    public async Task Una_fila_con_todo_resuelto_queda_lista_con_los_ids_de_municipio_y_el_codigo_del_vehiculo()
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1)]), TodoResuelto());

        var fila = Assert.Single(Assert.Single((await Handler().Handle(Comando(), default)).Tablas).Filas);

        Assert.Equal(clsEstadosDeImportacion.Listo, fila.Estado);
        Assert.Empty(fila.Motivos);
        Assert.Equal((11, 22, "2L2"), (fila.Linea!.OrigenMunicipioId, fila.Linea.DestinoMunicipioId, fila.Linea.TipoVehiculo));
    }

    [Fact]
    public async Task Lo_que_no_se_resolvio_deja_la_fila_en_revisar_con_el_motivo_y_sin_inventar_nada()
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1, origen: "Santa Rosa", vehiculo: "Tractomula", lineaNegocio: "Inbound", carroceria: "Raro")]),
            Valor("ciudad", "Santa Rosa", "ambiguo", null, "ninguno", 0, candidatos: [new(1, "19000001", "SANTA ROSA", "CAUCA"), new(2, "05000001", "SANTA ROSA", "ANTIOQUIA")]),
            Valor("ciudad", "Neiva", codigo: "41001000", municipio: 22),
            Valor("tipoVehiculo", "Tractomula", "sin_resolver", null, "ninguno", 0),
            Valor("carroceria", "Raro", "sin_resolver", null, "ninguno", 0),
            Valor("lineaNegocio", "Inbound", "sin_resolver", null, "ninguno", 0));

        var fila = Assert.Single(Assert.Single((await Handler().Handle(Comando(), default)).Tablas).Filas);

        Assert.Equal(clsEstadosDeImportacion.Revisar, fila.Estado);
        Assert.Equal(new[] { "CIUDAD_AMBIGUA", "VEHICULO_SIN_RESOLVER", "CARROCERIA_SIN_RESOLVER", "LINEA_NEGOCIO_SIN_RESOLVER" }.Order(), fila.Motivos.Select(m => m.Codigo).Order());
        Assert.Equal(2, fila.Motivos.Single(m => m.Codigo == "CIUDAD_AMBIGUA").Candidatos!.Count);
        // La línea de negocio que no es una de las seis haría fallar la captura entera: se deja vacía. El resto se envía como llegó.
        Assert.Null(fila.Linea!.LineaNegocio);
        Assert.Equal(("Santa Rosa", "Tractomula", "Raro", (int?)null), (fila.Linea.Origen, fila.Linea.TipoVehiculo, fila.Linea.Carroceria, fila.Linea.OrigenMunicipioId));
    }

    [Theory]
    [InlineData(0.95, clsEstadosDeImportacion.Listo, "info")]
    [InlineData(0.75, clsEstadosDeImportacion.Revisar, "revisar")]
    public async Task Lo_que_propuso_la_IA_se_revisa_solo_si_su_confianza_es_baja(double confianza, string estado, string gravedad)
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1, vehiculo: "Tractomula")]),
            Valor("ciudad", "Bello", codigo: "05088000", municipio: 11), Valor("ciudad", "Neiva", codigo: "41001000", municipio: 22),
            Valor("tipoVehiculo", "Tractomula", codigo: "3S3", origen: "ia", confianza: confianza));

        var fila = Assert.Single(Assert.Single((await Handler().Handle(Comando(), default)).Tablas).Filas);

        Assert.Equal(estado, fila.Estado);
        var motivo = Assert.Single(fila.Motivos);
        Assert.Equal(("RESUELTO_POR_IA", gravedad), (motivo.Codigo, motivo.Gravedad));
        Assert.Equal("3S3", fila.Linea!.TipoVehiculo);
    }

    [Fact]
    public async Task Los_textos_se_normalizan_una_sola_vez_por_valor_distinto_aunque_se_repitan_en_muchas_filas()
    {
        Escenario(Lectura(), Aplicado(lineas: Enumerable.Range(1, 50).Select(i => Linea(i)).ToArray()), TodoResuelto());

        await Handler().Handle(Comando(), default);

        _normalizar.Verify(h => h.Handle(It.Is<clsNormalizarValoresQuery>(q => q.Valores!.Count == 3), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------------------------------------------------------------- tablas y mapeo

    [Fact]
    public async Task Una_tabla_con_mapeo_invalido_se_reporta_y_las_demas_siguen()
    {
        var buena = Tabla(2) with { Nombre = "Buena" };
        var mala = Tabla(2) with { Nombre = "Mala" };
        Escenario(Lectura(tablas: [buena, mala]), Aplicado(lineas: [Linea(1), Linea(2)]), TodoResuelto());
        _aplicar.SetupSequence(h => h.Handle(It.IsAny<clsAplicarMapeoExcelQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Aplicado(lineas: [Linea(1), Linea(2)]))
            .ThrowsAsync(new clsValidationFailedException("CAMPO_REQUERIDO", "Falta la columna de «origen»."));
        _ia.Setup(i => i.Habilitada(It.IsAny<clsFuncionIa>())).Returns(false);

        var r = await Handler().Handle(Comando(), default);

        Assert.Equal(new string?[] { null, "CAMPO_REQUERIDO" }, r.Tablas.Select(t => t.Error));
        Assert.Equal(2, r.Tablas[0].Filas.Count);
        Assert.Empty(r.Tablas[1].Filas);
    }

    [Fact]
    public async Task Un_mapeo_enviado_se_usa_sin_pedir_sugerencia_y_se_aplica_a_las_tablas()
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1)]), TodoResuelto());
        IReadOnlyList<clsColumnaAAplicar> mapeo = [new(0, "origen", null), new(1, "destino", null)];

        var r = await Handler().Handle(Comando(mapeo: mapeo), default);

        _sugerir.Verify(h => h.Handle(It.IsAny<clsSugerirMapeoExcelQuery>(), It.IsAny<CancellationToken>()), Times.Never);
        _aplicar.Verify(h => h.Handle(It.Is<clsAplicarMapeoExcelQuery>(q => q.Columnas!.Count == 2 && q.PrimeraFila == 1), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal("enviado", Assert.Single(r.Tablas).OrigenMapeo);
    }

    [Fact]
    public async Task Una_tabla_sin_filas_se_salta_con_un_aviso()
    {
        Escenario(Lectura(tablas: Tabla(0)), Aplicado(), TodoResuelto());

        var r = await Handler().Handle(Comando(), default);

        Assert.Empty(r.Tablas);
        Assert.Contains(r.Avisos, a => a.Contains("no dio ninguna tabla"));
    }

    [Theory]
    [InlineData("licitacion.pdf", "pdf")]
    [InlineData("Licitacion.PDF", "pdf")]
    [InlineData("tarifas.xlsx", "excel")]
    public async Task El_formato_sale_de_la_extension(string nombre, string formato)
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1)]), TodoResuelto());

        Assert.Equal(formato, (await Handler().Handle(Comando(nombre: nombre), default)).Formato);
    }

    // ---------------------------------------------------------------- guardar el formato

    [Fact]
    public async Task Guardar_el_formato_guarda_la_receta_y_la_plantilla_de_cada_tabla_con_filas()
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1)]), TodoResuelto());

        var r = await Handler().Handle(Comando(guardar: true), default);

        Assert.True(r.FormatoGuardado);
        _guardarReceta.Verify(h => h.Handle(It.Is<clsGuardarRecetaLecturaCommand>(c => c.ClienteId == Cliente), It.IsAny<CancellationToken>()), Times.Once);
        _guardarPlantilla.Verify(h => h.Handle(It.Is<clsGuardarPlantillaMapeoCommand>(c => c.ClienteId == Cliente && c.Columnas!.Count == 3), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Lo_que_ya_estaba_guardado_no_se_vuelve_a_guardar()
    {
        Escenario(Lectura(origen: "guardada"), Aplicado(lineas: [Linea(1)]), TodoResuelto());
        _sugerir.Setup(h => h.Handle(It.IsAny<clsSugerirMapeoExcelQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync(Sugerencia(plantilla: Guid.NewGuid()));

        var r = await Handler().Handle(Comando(guardar: true), default);

        Assert.True(r.FormatoGuardado);
        _guardarReceta.Verify(h => h.Handle(It.IsAny<clsGuardarRecetaLecturaCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        _guardarPlantilla.Verify(h => h.Handle(It.IsAny<clsGuardarPlantillaMapeoCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Sin_filas_validas_no_se_guarda_nada()
    {
        Escenario(Lectura(), Aplicado(errores: [new(1, "origen", "X", "mal")], lineas: []));
        _ia.Setup(i => i.Habilitada(It.IsAny<clsFuncionIa>())).Returns(false);

        var r = await Handler().Handle(Comando(guardar: true), default);

        Assert.False(r.FormatoGuardado);
        _guardarReceta.Verify(h => h.Handle(It.IsAny<clsGuardarRecetaLecturaCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Contains(r.Avisos, a => a.Contains("no se guardó"));
    }

    [Fact]
    public async Task Si_guardar_falla_la_importacion_igual_responde_y_lo_avisa()
    {
        Escenario(Lectura(), Aplicado(lineas: [Linea(1)]), TodoResuelto());
        _guardarReceta.Setup(h => h.Handle(It.IsAny<clsGuardarRecetaLecturaCommand>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new clsValidationFailedException("CLIENTE_NO_ENCONTRADO", "El cliente no existe."));

        var r = await Handler().Handle(Comando(guardar: true), default);

        Assert.False(r.FormatoGuardado);
        Assert.Equal(1, r.Totales.Listas);
        Assert.Contains(r.Avisos, a => a.Contains("El cliente no existe."));
    }
}
