using System.Text.Json;
using Moq;
using Nexo.Application.CasosDeUso.MapeoExcel.Desglose;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.Tests.MapeoExcel;

/// <summary>
/// Guardar y leer lo que una persona confirmó al desglosar los textos de una columna de un cliente: qué claves y valores se aceptan y cómo quedan guardados, el upsert con sus contadores,
/// la explicación, el cliente (id o NIT), todo o nada con un solo guardado y el reintento por choque de índice único.
/// </summary>
public class clsDesglosesClienteTests
{
    private static readonly Guid Cliente = Guid.NewGuid();
    private static readonly Exception ChoqueUnico = new InvalidOperationException("índice único");

    private readonly Mock<IDesglosesClienteRepository> _repo = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<ICurrentUserPort> _usuario = new();
    private readonly Mock<IClientesPort> _clientes = new();
    private readonly Mock<IClientesDwPort> _dw = new();
    private readonly Mock<IProspectosDwPort> _prospectos = new();
    private readonly List<clsCliente> _clientesAgregados = [];
    private readonly List<clsDesgloseCliente> _agregados = [];
    private readonly List<clsDesgloseCliente> _eliminados = [];
    private List<clsDesgloseCliente> _existentes = [];
    private clsInstruccionesDesgloseCliente? _instrucciones;
    private clsInstruccionesDesgloseCliente? _instruccionesAgregadas;
    private bool _instruccionesEliminadas;

    public clsDesglosesClienteTests()
    {
        _usuario.SetupGet(u => u.Id).Returns(Guid.NewGuid());
        _repo.Setup(r => r.ClienteExisteAsync(Cliente, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repo.Setup(r => r.ListarParaEditarAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _existentes);
        _repo.Setup(r => r.ListarAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _existentes);
        _repo.Setup(r => r.ObtenerInstruccionesParaEditarAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _instrucciones);
        _repo.Setup(r => r.ObtenerInstruccionesAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _instrucciones);
        _repo.Setup(r => r.Agregar(It.IsAny<clsDesgloseCliente>())).Callback<clsDesgloseCliente>(_agregados.Add);
        _repo.Setup(r => r.Eliminar(It.IsAny<clsDesgloseCliente>())).Callback<clsDesgloseCliente>(_eliminados.Add);
        _repo.Setup(r => r.AgregarInstrucciones(It.IsAny<clsInstruccionesDesgloseCliente>())).Callback<clsInstruccionesDesgloseCliente>(i => _instruccionesAgregadas = i);
        _repo.Setup(r => r.EliminarInstrucciones(It.IsAny<clsInstruccionesDesgloseCliente>())).Callback<clsInstruccionesDesgloseCliente>(_ => _instruccionesEliminadas = true);
        _repo.Setup(r => r.EsChoqueUnico(It.IsAny<Exception>())).Returns<Exception>(e => ReferenceEquals(e, ChoqueUnico));
        _clientes.Setup(c => c.Agregar(It.IsAny<clsCliente>())).Callback<clsCliente>(_clientesAgregados.Add);
        _dw.SetupGet(d => d.Configurado).Returns(true);
        _dw.Setup(d => d.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _prospectos.SetupGet(p => p.Configurado).Returns(true);
        _prospectos.Setup(p => p.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    private clsClienteDeImportacion Importacion() => new(_clientes.Object, _dw.Object, _prospectos.Object);

    private clsGuardarDesglosesClienteCommandHandler Guardador() => new(_repo.Object, _usuario.Object, _uow.Object, Importacion(), TimeProvider.System);

    private clsObtenerDesglosesClienteQueryHandler Lector() => new(_repo.Object, Importacion());

    private static JsonElement J(object valor) => JsonSerializer.SerializeToElement(valor);

    private static clsDesgloseInput D(string? texto, params (string Clave, object? Valor)[] valores) =>
        new(texto, valores.ToDictionary(v => v.Clave, v => J(v.Valor!), StringComparer.Ordinal));

    private Task<clsGuardarDesglosesResultDto> Guardar(string? campo = "tipoVehiculo", string? instrucciones = null, Guid? cliente = null, string? nit = null, params clsDesgloseInput?[] desgloses) =>
        Guardador().Handle(new clsGuardarDesglosesClienteCommand(cliente ?? (nit is null ? Cliente : null), nit, campo, instrucciones, desgloses));

    private async Task<string> Rechaza(Task<clsGuardarDesglosesResultDto> tarea)
    {
        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => tarea);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_agregados);
        return ex.Code;
    }

    private static clsDesgloseCliente Guardado(string texto, string json, string campo = "tipoVehiculo") => new()
    {
        ClienteId = Cliente, Campo = campo, Texto = texto, TextoNormalizado = clsResolucionDeCatalogos.Normalizar(texto), Valores = json,
    };

    // ---------------------------------------------------------------- guardar: crear y actualizar

    [Fact]
    public async Task Un_texto_nuevo_se_crea_con_el_campo_canonico_el_texto_normalizado_y_los_valores_como_texto_en_orden_alfabetico()
    {
        var r = await Guardar(campo: "TIPOVEHICULO", desgloses: D("  Turbo  Hasta 4.5 ton ", ("tipoVehiculo", "2L2"), ("peso", 4500), ("exclusivo", true), ("claseViaje", " Cupo ")));

        Assert.Equal((1, 0, 0), (r.Creados, r.Actualizados, r.Borrados));
        var d = Assert.Single(_agregados);
        Assert.Equal((Cliente, "tipoVehiculo", "Turbo Hasta 4.5 ton", "TURBO HASTA 4.5 TON"), (d.ClienteId, d.Campo, d.Texto, d.TextoNormalizado));
        Assert.Equal("""{"claseViaje":"Cupo","exclusivo":"Sí","peso":"4500","tipoVehiculo":"2L2"}""", d.Valores);
        Assert.NotNull(d.CreadoPor);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Volver_a_guardar_lo_mismo_no_cuenta_como_actualizado_aunque_el_peso_llegue_distinto_4500coma50_y_4500punto5()
    {
        _existentes = [Guardado("Turbo 4.5", """{"peso":"4500.5","tipoVehiculo":"2L2"}""")];

        var igual = await Guardar(desgloses: D("Turbo 4.5", ("peso", "4500,50"), ("tipoVehiculo", "2L2")));
        var otro = await Guardar(desgloses: D("Turbo 4.5", ("peso", 4500.5), ("tipoVehiculo", "2L2")));

        Assert.Equal((0, 0, 0), (igual.Creados, igual.Actualizados, igual.Borrados));
        Assert.Equal((0, 0, 0), (otro.Creados, otro.Actualizados, otro.Borrados));
        Assert.Equal("""{"peso":"4500.5","tipoVehiculo":"2L2"}""", _existentes[0].Valores);
    }

    [Fact]
    public async Task Un_valor_distinto_actualiza_y_se_guarda_con_la_escritura_de_esta_vez_y_si_solo_cambia_la_escritura_tambien_cuenta()
    {
        _existentes = [Guardado("Turbo 4.5", """{"tipoVehiculo":"C2"}"""), Guardado("TRACTOMULA", """{"tipoVehiculo":"3S3"}""")];

        var r = await Guardar(desgloses: [D("turbo  4.5", ("tipoVehiculo", "2L2")), D("Tractomula", ("tipoVehiculo", "3S3"))]);

        Assert.Equal((0, 2, 0), (r.Creados, r.Actualizados, r.Borrados));
        Assert.Equal(("turbo 4.5", """{"tipoVehiculo":"2L2"}"""), (_existentes[0].Texto, _existentes[0].Valores));
        Assert.Equal("Tractomula", _existentes[1].Texto);
        Assert.All(_existentes, e => Assert.NotNull(e.UpdatedAt));
    }

    [Fact]
    public async Task Los_textos_que_no_se_envian_quedan_como_estaban()
    {
        _existentes = [Guardado("Otro", """{"tipoVehiculo":"C2"}""")];

        var r = await Guardar(desgloses: D("Nuevo", ("tipoVehiculo", "2L2")));

        Assert.Equal((1, 0, 0), (r.Creados, r.Actualizados, r.Borrados));
        Assert.Empty(_eliminados);
        Assert.Equal("""{"tipoVehiculo":"C2"}""", _existentes[0].Valores);
    }

    [Fact]
    public async Task Un_texto_sin_valores_null_vacios_o_todos_nulos_se_borra_y_si_no_estaba_no_hace_nada()
    {
        _existentes = [Guardado("A", """{"tipoVehiculo":"C2"}"""), Guardado("B", """{"tipoVehiculo":"C2"}"""), Guardado("C", """{"tipoVehiculo":"C2"}""")];

        var r = await Guardar(desgloses: [
            new clsDesgloseInput("A", null),
            new clsDesgloseInput("B", new Dictionary<string, JsonElement>()),
            D("C", ("tipoVehiculo", ""), ("peso", (object?)null!)),
            new clsDesgloseInput("No estaba", null),
        ]);

        Assert.Equal((0, 0, 3), (r.Creados, r.Actualizados, r.Borrados));
        Assert.Equal(["A", "B", "C"], _eliminados.Select(e => e.Texto));
    }

    [Fact]
    public async Task Un_texto_repetido_vale_el_ultimo_y_todos_se_validan()
    {
        var r = await Guardar(desgloses: [D("Turbo", ("tipoVehiculo", "C2")), D("TURBO", ("tipoVehiculo", "2L2"))]);

        Assert.Equal(1, r.Creados);
        Assert.Equal("""{"tipoVehiculo":"2L2"}""", Assert.Single(_agregados).Valores);

        _agregados.Clear();
        _uow.Invocations.Clear();
        Assert.Equal("VALOR_DESGLOSE_INVALIDO", await Rechaza(Guardar(desgloses: [D("Turbo", ("peso", "x")), D("TURBO", ("peso", 100))])));
    }

    [Fact]
    public async Task La_coma_del_texto_si_cuenta_asi_4coma5_y_4punto5_son_textos_distintos()
    {
        var r = await Guardar(desgloses: [D("Turbo 4,5 ton", ("tipoVehiculo", "2L2")), D("Turbo 4.5 ton", ("tipoVehiculo", "2L2"))]);

        Assert.Equal(2, r.Creados);
    }

    [Fact]
    public async Task Sin_desgloses_o_con_la_lista_vacia_se_puede_guardar_solo_la_explicacion()
    {
        var r = await Guardador().Handle(new clsGuardarDesglosesClienteCommand(Cliente, null, "tipoVehiculo", "toma el tope", null));

        Assert.Equal((0, 0, 0, "toma el tope"), (r.Creados, r.Actualizados, r.Borrados, r.Instrucciones));
        Assert.Equal("toma el tope", _instruccionesAgregadas!.Instrucciones);
    }

    // ---------------------------------------------------------------- guardar: las claves y los valores

    [Theory]
    [InlineData("lineaNegocio", "Nacional", "Nacional")]
    [InlineData("claseContenedor", "40 OT", "40 OT")]
    [InlineData("ciudadDevolucion", "05001000", "05001000")]
    [InlineData("exclusivo", "si", "Sí")]
    [InlineData("exclusivo", "S", "Sí")]
    [InlineData("consolidado", "No", "No")]
    [InlineData("consolidado", "n", "No")]
    [InlineData("retornaContenedorSiNo", "true", "Sí")]
    [InlineData("levanteContenedorDiferente", "FALSE", "No")]
    [InlineData("peso", "4500,50", "4500.5")]
    [InlineData("peso", "1.500", "1.5")]
    [InlineData("peso", "1,500", "1.5")]
    [InlineData("peso", "0.004", null)]
    [InlineData("valorMercancia", "0", "0")]
    [InlineData("valorMercancia", "1250000.456", "1250000.46")]
    [InlineData("PESO", "17000", "17000")]
    public async Task Cada_clave_acepta_su_forma_y_se_guarda_siempre_como_texto(string clave, string entra, string? guarda)
    {
        if (guarda is null)
        {
            Assert.Equal("VALOR_DESGLOSE_INVALIDO", await Rechaza(Guardar(desgloses: D("t", (clave, entra)))));
            return;
        }

        await Guardar(desgloses: D("t", (clave, entra)));

        Assert.Equal(guarda, JsonDocument.Parse(Assert.Single(_agregados).Valores).RootElement.EnumerateObject().Single().Value.GetString());
    }

    [Theory]
    [InlineData("tipoVehiculo", true, "Sí")]
    [InlineData("tipoVehiculo", false, "No")]
    [InlineData("exclusivo", true, "Sí")]
    public async Task Un_true_o_false_se_convierte_a_Si_No_antes_de_validar_en_cualquier_clave(string clave, bool entra, string guarda)
    {
        await Guardar(desgloses: D("t", (clave, entra)));

        Assert.Equal(guarda, JsonDocument.Parse(Assert.Single(_agregados).Valores).RootElement.GetProperty(clave).GetString());
    }

    [Theory]
    [InlineData("peso", true)]
    [InlineData("valorMercancia", false)]
    [InlineData("peso", 0)]
    [InlineData("peso", 100000.01)]
    [InlineData("peso", "-5")]
    [InlineData("peso", "1.500.000")]
    [InlineData("peso", "1e3")]
    [InlineData("peso", "abc")]
    [InlineData("valorMercancia", "-1")]
    [InlineData("valorMercancia", "1,000,000")]
    [InlineData("exclusivo", "quizás")]
    [InlineData("exclusivo", 1)]
    [InlineData("tipoVehiculo", "x")]
    public async Task Un_valor_que_no_cumple_es_VALOR_DESGLOSE_INVALIDO_y_no_se_guarda_nada(string clave, object valor)
    {
        // «tipoVehiculo = x» sí es válido: se usa como control de que el texto corto pasa.
        if (clave == "tipoVehiculo")
        {
            await Guardar(desgloses: D("t", (clave, valor)));
            Assert.Single(_agregados);
            return;
        }

        Assert.Equal("VALOR_DESGLOSE_INVALIDO", await Rechaza(Guardar(desgloses: D("t", (clave, valor)))));
    }

    [Fact]
    public async Task Un_json_1e3_se_toma_tal_como_viene_escrito_y_no_vale()
    {
        var sinValor = new clsDesgloseInput("t", new Dictionary<string, JsonElement> { ["peso"] = JsonDocument.Parse("1e3").RootElement.Clone() });

        Assert.Equal("VALOR_DESGLOSE_INVALIDO", await Rechaza(Guardar(desgloses: sinValor)));
    }

    [Fact]
    public async Task Un_objeto_o_una_lista_como_valor_y_una_clave_desconocida_se_rechazan_con_el_texto_y_la_clave()
    {
        var objeto = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Guardar(desgloses: new clsDesgloseInput("Turbo 4.5", new Dictionary<string, JsonElement> { ["peso"] = J(new { a = 1 }) })));
        var lista = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Guardar(desgloses: new clsDesgloseInput("t", new Dictionary<string, JsonElement> { ["tipoVehiculo"] = J(new[] { "a" }) })));
        var clave = await Assert.ThrowsAsync<clsValidationFailedException>(() => Guardar(desgloses: D("t", ("inventado", "x"))));

        Assert.Equal("VALOR_DESGLOSE_INVALIDO", objeto.Code);
        Assert.Contains("«peso»", objeto.Message);
        Assert.Contains("«Turbo 4.5»", objeto.Message);
        Assert.Equal("VALOR_DESGLOSE_INVALIDO", lista.Code);
        Assert.Equal("CAMPO_DESGLOSE_INVALIDO", clave.Code);
        Assert.Contains("lineaNegocio", clave.Message);
        Assert.Contains("«inventado»", clave.Message);
    }

    [Fact]
    public async Task Un_texto_de_mas_de_150_caracteres_en_un_valor_de_texto_es_invalido()
    {
        Assert.Equal("VALOR_DESGLOSE_INVALIDO", await Rechaza(Guardar(desgloses: D("t", ("ciudadDevolucion", new string('c', 151))))));
    }

    [Fact]
    public async Task La_clave_se_guarda_con_la_escritura_canonica_aunque_llegue_en_otras_mayusculas()
    {
        await Guardar(desgloses: D("t", ("TIPOVEHICULO", "2L2"), ("Peso", 10)));

        Assert.Equal("""{"peso":"10","tipoVehiculo":"2L2"}""", Assert.Single(_agregados).Valores);
    }

    // ---------------------------------------------------------------- guardar: validación del request

    [Theory]
    [InlineData(null, "CAMPO_REQUERIDO")]
    [InlineData("  ", "CAMPO_REQUERIDO")]
    [InlineData("ignorar", "CAMPO_INVALIDO")]
    [InlineData("noExiste", "CAMPO_INVALIDO")]
    public async Task El_campo_es_obligatorio_y_tiene_que_ser_uno_de_NEXO_menos_ignorar(string? campo, string codigo)
    {
        Assert.Equal(codigo, await Rechaza(Guardar(campo: campo, desgloses: D("t", ("tipoVehiculo", "2L2")))));
    }

    [Fact]
    public async Task Los_textos_y_las_listas_tienen_sus_limites_y_un_elemento_null_es_TEXTO_REQUERIDO_no_un_500()
    {
        Assert.Equal("TEXTO_REQUERIDO", await Rechaza(Guardar(desgloses: D(null, ("tipoVehiculo", "2L2")))));
        Assert.Equal("TEXTO_REQUERIDO", await Rechaza(Guardar(desgloses: D("   ", ("tipoVehiculo", "2L2")))));
        Assert.Equal("TEXTO_REQUERIDO", await Rechaza(Guardar(desgloses: new clsDesgloseInput?[] { null })));
        Assert.Equal("TEXTO_DEMASIADO_LARGO", await Rechaza(Guardar(desgloses: D(new string('t', 151), ("tipoVehiculo", "2L2")))));
        Assert.Equal("DEMASIADOS_DESGLOSES", await Rechaza(Guardador().Handle(new clsGuardarDesglosesClienteCommand(
            Cliente, null, "tipoVehiculo", null, Enumerable.Range(0, 301).Select(i => D($"t{i}", ("tipoVehiculo", "2L2"))).ToList()))));
        Assert.Equal("INSTRUCCIONES_DEMASIADO_LARGAS", await Rechaza(Guardar(instrucciones: new string('i', 4001))));
    }

    [Fact]
    public async Task Si_algo_del_cuerpo_no_pasa_no_se_guarda_nada_ni_se_crea_el_cliente_por_NIT()
    {
        _dw.Setup(d => d.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new clsClienteDwDto("BP1", "900123456", "Real SAS")]);

        var codigo = await Rechaza(Guardador().Handle(new clsGuardarDesglosesClienteCommand(null, "900123456", "tipoVehiculo", "explicación", [D("ok", ("tipoVehiculo", "2L2")), D("malo", ("peso", "x"))])));

        Assert.Equal("VALOR_DESGLOSE_INVALIDO", codigo);
        Assert.Empty(_clientesAgregados);
        Assert.Null(_instruccionesAgregadas);
    }

    // ---------------------------------------------------------------- guardar: la explicación

    [Fact]
    public async Task La_explicacion_sin_enviar_o_null_deja_la_guardada_con_texto_la_reemplaza_y_vacia_la_borra()
    {
        _instrucciones = new clsInstruccionesDesgloseCliente { ClienteId = Cliente, Campo = "tipoVehiculo", Instrucciones = "la guardada" };

        var sinEnviar = await Guardar(instrucciones: null, desgloses: D("t", ("tipoVehiculo", "2L2")));
        Assert.Equal("la guardada", sinEnviar.Instrucciones);

        var nueva = await Guardar(instrucciones: "  toma   el  tope ");
        Assert.Equal("toma el tope", nueva.Instrucciones);
        Assert.Equal("toma el tope", _instrucciones.Instrucciones);
        Assert.NotNull(_instrucciones.UpdatedAt);

        var borrada = await Guardar(instrucciones: "   ");
        Assert.Null(borrada.Instrucciones);
        Assert.True(_instruccionesEliminadas);

        var vacia = await Guardar(instrucciones: "");
        Assert.Null(vacia.Instrucciones);
    }

    [Fact]
    public async Task Borrar_una_explicacion_que_no_existia_no_hace_nada()
    {
        var r = await Guardar(instrucciones: "");

        Assert.Null(r.Instrucciones);
        Assert.False(_instruccionesEliminadas);
        Assert.Null(_instruccionesAgregadas);
    }

    // ---------------------------------------------------------------- guardar: el cliente

    [Fact]
    public async Task El_cliente_es_obligatorio_y_con_un_id_que_no_existe_es_CLIENTE_NO_ENCONTRADO_despues_de_validar_el_cuerpo()
    {
        var ninguno = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Guardador().Handle(new clsGuardarDesglosesClienteCommand(null, null, "tipoVehiculo", null, [D("t", ("tipoVehiculo", "2L2"))])));
        var inexistente = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Guardador().Handle(new clsGuardarDesglosesClienteCommand(Guid.NewGuid(), null, "tipoVehiculo", null, [D("t", ("tipoVehiculo", "2L2"))])));
        var cuerpoMalo = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Guardador().Handle(new clsGuardarDesglosesClienteCommand(Guid.NewGuid(), null, "tipoVehiculo", null, [D("t", ("peso", "x"))])));

        Assert.Equal(new[] { "CLIENTE_REQUERIDO", "CLIENTE_NO_ENCONTRADO", "VALOR_DESGLOSE_INVALIDO" }, new[] { ninguno.Code, inexistente.Code, cuerpoMalo.Code });
    }

    [Fact]
    public async Task Con_el_NIT_de_un_cliente_del_DW_sin_cliente_local_se_crea_y_manda_el_id_si_vienen_los_dos()
    {
        _dw.Setup(d => d.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new clsClienteDwDto("BP1", "900123456", "Real SAS")]);

        await Guardador().Handle(new clsGuardarDesglosesClienteCommand(null, "900.123.456-7", "tipoVehiculo", null, [D("t", ("tipoVehiculo", "2L2"))]));
        var nuevo = Assert.Single(_clientesAgregados);
        Assert.Equal(nuevo.Id, Assert.Single(_agregados).ClienteId);

        _agregados.Clear();
        await Guardador().Handle(new clsGuardarDesglosesClienteCommand(Cliente, "900123456", "tipoVehiculo", null, [D("t", ("tipoVehiculo", "2L2"))]));
        Assert.Equal(Cliente, Assert.Single(_agregados).ClienteId);
        Assert.Single(_clientesAgregados);

        var invalido = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Guardador().Handle(new clsGuardarDesglosesClienteCommand(null, "111", "tipoVehiculo", null, [])));
        Assert.Equal("CLIENTE_NIT_INVALIDO", invalido.Code);
    }

    // ---------------------------------------------------------------- guardar: un solo guardado y el choque de índice único

    [Fact]
    public async Task Todo_se_guarda_en_un_solo_SaveChanges_y_las_consultas_son_una_por_cliente_y_campo()
    {
        await Guardar(instrucciones: "x", desgloses: [D("a", ("tipoVehiculo", "2L2")), D("b", ("tipoVehiculo", "C2")), D("c", ("tipoVehiculo", "3S3"))]);

        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _repo.Verify(r => r.ListarParaEditarAsync(Cliente, "tipoVehiculo", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Ante_un_choque_de_indice_unico_se_repite_todo_una_vez_con_lo_que_ya_guardo_la_otra_peticion()
    {
        var llamadas = 0;
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            if (++llamadas == 1)
            {
                _existentes = [Guardado("Turbo", """{"tipoVehiculo":"2L2"}""")];
                throw ChoqueUnico;
            }
            return Task.FromResult(1);
        });

        var r = await Guardar(desgloses: D("Turbo", ("tipoVehiculo", "2L2")));

        Assert.Equal((0, 0, 0), (r.Creados, r.Actualizados, r.Borrados));
        _repo.Verify(x => x.DescartarCambiosPendientes(), Times.Once);

        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(ChoqueUnico);
        _existentes = [];
        await Assert.ThrowsAsync<InvalidOperationException>(() => Guardar(desgloses: D("Nuevo", ("tipoVehiculo", "2L2"))));
    }

    // ---------------------------------------------------------------- leer

    [Fact]
    public async Task Leer_trae_las_instrucciones_y_los_desgloses_por_texto_sin_importar_mayusculas_con_valores_como_texto_y_la_fecha_de_actualizacion()
    {
        var ayer = DateTimeOffset.UtcNow.AddDays(-1);
        var hoy = DateTimeOffset.UtcNow;
        _existentes =
        [
            new clsDesgloseCliente { Texto = "turbo", Valores = """{"peso":"4500","exclusivo":"Sí"}""", CreatedAt = ayer },
            new clsDesgloseCliente { Texto = "Alfa", Valores = """{"tipoVehiculo":"2L2"}""", CreatedAt = ayer, UpdatedAt = hoy },
            new clsDesgloseCliente { Texto = "Beta", Valores = """{"tipoVehiculo":"C2"}""", CreatedAt = ayer },
        ];
        _instrucciones = new clsInstruccionesDesgloseCliente { Instrucciones = "toma el tope" };

        var r = await Lector().Handle(new clsObtenerDesglosesClienteQuery(Cliente, null, "TIPOVEHICULO"));

        Assert.Equal("toma el tope", r.Instrucciones);
        Assert.Equal(["Alfa", "Beta", "turbo"], r.Desgloses.Select(d => d.Texto));
        Assert.Equal(hoy, r.Desgloses[0].ActualizadoEn);
        Assert.Equal(ayer, r.Desgloses[1].ActualizadoEn);
        Assert.Equal(("4500", "Sí"), (r.Desgloses[2].Valores["peso"], r.Desgloses[2].Valores["exclusivo"]));
        _repo.Verify(x => x.ListarAsync(Cliente, "tipoVehiculo", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Leer_valida_el_campo_primero_exige_cliente_y_un_cliente_o_NIT_sin_datos_devuelve_vacio_sin_crear_nada()
    {
        var sinNada = await Assert.ThrowsAsync<clsValidationFailedException>(() => Lector().Handle(new clsObtenerDesglosesClienteQuery(null, null, null)));
        var sinCliente = await Assert.ThrowsAsync<clsValidationFailedException>(() => Lector().Handle(new clsObtenerDesglosesClienteQuery(null, null, "tipoVehiculo")));
        var campoMalo = await Assert.ThrowsAsync<clsValidationFailedException>(() => Lector().Handle(new clsObtenerDesglosesClienteQuery(null, null, "ignorar")));
        Assert.Equal(new[] { "CAMPO_REQUERIDO", "CLIENTE_REQUERIDO", "CAMPO_INVALIDO" }, new[] { sinNada.Code, sinCliente.Code, campoMalo.Code });

        _existentes = [];
        var porNit = await Lector().Handle(new clsObtenerDesglosesClienteQuery(null, "900123456", "tipoVehiculo"));
        Assert.Null(porNit.Instrucciones);
        Assert.Empty(porNit.Desgloses);
        Assert.Empty(_clientesAgregados);
        _repo.Verify(x => x.ListarAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Leer_con_un_id_y_un_NIT_manda_el_id()
    {
        _clientes.Setup(c => c.ObtenerPorNitAsync("900123456", It.IsAny<CancellationToken>())).ReturnsAsync(new clsCliente { Id = Guid.NewGuid(), Nombre = "X", Nit = "900123456" });
        _existentes = [new clsDesgloseCliente { Texto = "a", Valores = "{}", CreatedAt = DateTimeOffset.UtcNow }];

        var r = await Lector().Handle(new clsObtenerDesglosesClienteQuery(Cliente, "900123456", "tipoVehiculo"));

        Assert.Single(r.Desgloses);
        _repo.Verify(x => x.ListarAsync(Cliente, "tipoVehiculo", It.IsAny<CancellationToken>()), Times.Once);
    }
}
