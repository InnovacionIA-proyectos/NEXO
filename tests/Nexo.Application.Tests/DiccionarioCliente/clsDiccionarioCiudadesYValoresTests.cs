using Moq;
using Nexo.Application.CasosDeUso.DiccionarioCliente;
using Nexo.Application.CasosDeUso.DiccionarioCliente.DTOs;
using Nexo.Application.CasosDeUso.DiccionarioCliente.Interfaces;
using Nexo.Application.CasosDeUso.Solicitudes;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common;
using Nexo.Application.Common.Abstractions;
using Nexo.Application.Common.Exceptions;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Catalogos.Entidades;

namespace Nexo.Application.Tests.DiccionarioCliente;

/// <summary>
/// Las ciudades del diccionario de un cliente (el concepto es el código DANE del municipio, nunca el nombre) y guardar varios valores de una vez:
/// upsert, contadores, errores por posición, repetidos, cliente, un solo guardado y reintento por choque de índice único.
/// </summary>
public class clsDiccionarioCiudadesYValoresTests
{
    private static readonly Guid ClienteId = Guid.NewGuid();
    private static readonly Exception ChoqueUnico = new InvalidOperationException("índice único");

    private readonly Mock<IDiccionarioClienteRepository> _repo = new();
    private readonly Mock<IMunicipiosRepository> _municipios = new();
    private readonly Mock<IAuditoriaPort> _auditoria = new();
    private readonly Mock<ICurrentUserPort> _usuario = new();
    private readonly Mock<IUnitOfWork> _uow = new();
    private readonly Mock<IClientesPort> _clientes = new();
    private readonly Mock<IClientesDwPort> _dw = new();
    private readonly Mock<IProspectosDwPort> _prospectos = new();
    private readonly List<clsCliente> _clientesAgregados = [];
    private readonly List<clsTerminoCliente> _agregados = [];
    private List<clsTerminoCliente> _existentes = [];

    public clsDiccionarioCiudadesYValoresTests()
    {
        _usuario.SetupGet(u => u.Id).Returns(Guid.NewGuid());
        _repo.Setup(r => r.ClienteExisteAsync(ClienteId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _repo.Setup(r => r.BuscarDuplicadoAsync(It.IsAny<Guid?>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((clsTerminoCliente?)null);
        _repo.Setup(r => r.ValoresParaEditarAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _existentes);
        _repo.Setup(r => r.Agregar(It.IsAny<clsTerminoCliente>())).Callback<clsTerminoCliente>(_agregados.Add);
        _repo.Setup(r => r.EsChoqueUnico(It.IsAny<Exception>())).Returns<Exception>(e => ReferenceEquals(e, ChoqueUnico));
        _clientes.Setup(c => c.Agregar(It.IsAny<clsCliente>())).Callback<clsCliente>(_clientesAgregados.Add);
        _dw.SetupGet(d => d.Configurado).Returns(true);
        _dw.Setup(d => d.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _prospectos.SetupGet(p => p.Configurado).Returns(true);
        _prospectos.Setup(p => p.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _municipios.Setup(m => m.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new clsMunicipio { Id = 1, CodigoDane = "05001000", Municipio = "Medellín", Departamento = "Antioquia", Pais = "CO" },
            new clsMunicipio { Id = 2, CodigoDane = " 11001000 ", Municipio = "Bogotá", Departamento = "Bogotá D.C.", Pais = "CO" },
            new clsMunicipio { Id = 3, CodigoDane = "99999000", Municipio = "Caracas", Departamento = "Distrito Capital", Pais = "VE" },
        ]);
    }

    private clsClienteDeImportacion Importacion() => new(_clientes.Object, _dw.Object, _prospectos.Object);

    private clsCrearTerminoClienteCommandHandler Crear() => new(_repo.Object, _auditoria.Object, _usuario.Object, _uow.Object, Importacion(), _municipios.Object);

    private clsEditarTerminoClienteCommandHandler Editar() => new(_repo.Object, _auditoria.Object, _usuario.Object, _uow.Object, TimeProvider.System, _municipios.Object);

    private clsGuardarValoresClienteCommandHandler Guardador() =>
        new(_repo.Object, _municipios.Object, _auditoria.Object, _usuario.Object, _uow.Object, Importacion(), TimeProvider.System);

    private static clsValorClienteInput V(string? termino, string? contexto, string? concepto) => new(termino, contexto, concepto);

    private static clsTerminoCliente Guardado(string termino, string contexto, string concepto, bool activo = true, string? ejemplo = null) => new()
    {
        ClienteId = ClienteId, Termino = termino, TerminoNormalizado = clsResolucionDeCatalogos.Normalizar(termino), Tipo = clsTerminoCliente.TipoValor,
        Contexto = contexto, Concepto = concepto, Activo = activo, Ejemplo = ejemplo,
    };

    private Task<clsGuardarValoresClienteResultDto> Guardar(params clsValorClienteInput?[] valores) =>
        Guardador().Handle(new clsGuardarValoresClienteCommand(ClienteId, null, valores));

    // ---------------------------------------------------------------- ciudad como contexto

    [Fact]
    public async Task Las_opciones_del_diccionario_ofrecen_ciudad_como_contexto()
    {
        var o = await new clsObtenerOpcionesDiccionarioClienteQueryHandler().Handle(new clsObtenerOpcionesDiccionarioClienteQuery());

        Assert.Contains("ciudad", o.Contextos);
    }

    [Theory]
    [InlineData("05.001", "05001000")]
    [InlineData(" 05 001 ", "05001000")]
    [InlineData("05001000", "05001000")]
    [InlineData("11001", "11001000")]
    public async Task Una_ciudad_guarda_el_codigo_DANE_con_8_digitos(string escrito, string guardado)
    {
        await Crear().Handle(Comando(escrito));

        var t = Assert.Single(_agregados);
        Assert.Equal((guardado, "ciudad", "valor"), (t.Concepto, t.Contexto, t.Tipo));
    }

    private static clsCrearTerminoClienteCommand Comando(string concepto, Guid? cliente = null) =>
        new(cliente ?? ClienteId, "BODEGA NORTE-VIA ANTIGUA", "valor", concepto, "ciudad", null, true);

    [Theory]
    [InlineData("Medellín")]
    [InlineData("0500")]
    [InlineData("0500100")]
    [InlineData("050010000")]
    [InlineData("0500A")]
    public async Task Una_ciudad_con_un_nombre_u_otro_formato_es_CODIGO_DANE_INVALIDO(string concepto)
    {
        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => Crear().Handle(Comando(concepto)));

        Assert.Equal("CODIGO_DANE_INVALIDO", ex.Code);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("12345")]      // no existe
    [InlineData("99999")]      // existe, pero es de Venezuela
    public async Task Un_codigo_que_no_esta_en_Colombia_es_MUNICIPIO_NO_ENCONTRADO(string concepto)
    {
        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => Crear().Handle(Comando(concepto)));

        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex.Code);
    }

    [Fact]
    public async Task El_codigo_del_catalogo_se_compara_sin_espacios_a_los_lados()
    {
        await Crear().Handle(Comando("11001"));

        Assert.Equal("11001000", Assert.Single(_agregados).Concepto);
    }

    [Fact]
    public async Task Las_validaciones_del_DANE_van_antes_que_las_del_cliente()
    {
        var inexistente = Guid.NewGuid();
        _repo.Setup(r => r.ClienteExisteAsync(inexistente, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() => Crear().Handle(Comando("Medellín", inexistente)));
        Assert.Equal("CODIGO_DANE_INVALIDO", ex.Code);

        var ex2 = await Assert.ThrowsAsync<clsValidationFailedException>(() => Crear().Handle(Comando("12345", inexistente)));
        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex2.Code);
    }

    [Fact]
    public async Task Se_puede_crear_una_ciudad_general_sin_cliente()
    {
        await Crear().Handle(new clsCrearTerminoClienteCommand(null, "Medallo", "valor", "05001", "ciudad", null, true));

        var t = Assert.Single(_agregados);
        Assert.Null(t.ClienteId);
        Assert.Equal("05001000", t.Concepto);
    }

    [Fact]
    public async Task Un_valor_de_otro_contexto_no_se_valida_contra_municipios()
    {
        await Crear().Handle(new clsCrearTerminoClienteCommand(ClienteId, "Turbo", "valor", "2_7", "tipoVehiculo", null, true));

        Assert.Single(_agregados);
        _municipios.Verify(m => m.ListarAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Editar_una_ciudad_exige_el_municipio_cada_vez_aunque_solo_se_desactive()
    {
        var existente = Guardado("Bodega", "ciudad", "12345000");
        _repo.Setup(r => r.ObtenerAsync(existente.Id, It.IsAny<CancellationToken>())).ReturnsAsync(existente);

        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Editar().Handle(new clsEditarTerminoClienteCommand(existente.Id, "Bodega", "valor", "12345000", "ciudad", null, false)));

        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", ex.Code);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);

        var bien = await Editar().Handle(new clsEditarTerminoClienteCommand(existente.Id, "Bodega", "valor", "05001", "ciudad", null, true));
        Assert.Equal("05001000", bien.Concepto);
    }

    // ---------------------------------------------------------------- guardar varios: upsert y contadores

    [Fact]
    public async Task Crea_actualiza_reactiva_y_cuenta_los_iguales_con_un_solo_guardado_y_su_auditoria()
    {
        _existentes =
        [
            Guardado("TURBO 4.5", "tipoVehiculo", "C2"),                       // cambia el concepto
            Guardado("FURGON", "carroceria", "Furgón", activo: false),        // inactivo: se reactiva
            Guardado("ESTACAS", "carroceria", "Estacas"),                     // igual y activo
        ];

        var r = await Guardar(
            V("BODEGA NORTE-VIA ANTIGUA", "ciudad", "05001"),
            V("TURBO 4.5", "tipoVehiculo", "2L2"),
            V("Furgon", "carroceria", "Furgón"),
            V("estacas", "CARROCERIA", "Estacas"),
            V("Pueblo", "ciudad", "Pueblo"));

        Assert.Equal((1, 2, 1), (r.Creados, r.Actualizados, r.SinCambios));
        var error = Assert.Single(r.Errores);
        Assert.Equal((4, "Pueblo", "ciudad", "CODIGO_DANE_INVALIDO"), (error.Indice, error.Termino, error.Contexto, error.Codigo));
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _repo.Verify(x => x.ValoresParaEditarAsync(ClienteId, It.IsAny<CancellationToken>()), Times.Once);
        _auditoria.Verify(a => a.Registrar(It.IsAny<Guid?>(), "diccionario_cliente", It.IsAny<Guid>(), "editar_termino", It.IsAny<string>()), Times.Exactly(2));
        _auditoria.Verify(a => a.Registrar(It.IsAny<Guid?>(), "diccionario_cliente", It.IsAny<Guid>(), "crear_termino", It.IsAny<string>()), Times.Once);
        var nuevo = Assert.Single(_agregados);
        Assert.Equal((ClienteId, "BODEGA NORTE-VIA ANTIGUA", "05001000", "ciudad", true), (nuevo.ClienteId, nuevo.Termino, nuevo.Concepto, nuevo.Contexto, nuevo.Activo));
        Assert.Equal("2L2", _existentes[0].Concepto);
        Assert.True(_existentes[1].Activo);
    }

    [Fact]
    public async Task Al_actualizar_solo_cambian_el_concepto_el_estado_y_la_fecha_y_el_termino_y_el_ejemplo_se_quedan()
    {
        _existentes = [Guardado("Turbo  4.5", "tipoVehiculo", "C2", activo: false, ejemplo: "visto en el archivo")];

        await Guardar(V("TURBO 4.5", "tipoVehiculo", "2L2"));

        var t = _existentes[0];
        Assert.Equal(("Turbo  4.5", "visto en el archivo", "2L2", true), (t.Termino, t.Ejemplo, t.Concepto, t.Activo));
        Assert.NotNull(t.UpdatedAt);
    }

    [Fact]
    public async Task El_concepto_se_compara_exacto_asi_que_2l2_contra_2L2_cuenta_como_actualizado()
    {
        _existentes = [Guardado("Turbo", "tipoVehiculo", "2L2")];

        var r = await Guardar(V("Turbo", "tipoVehiculo", "2l2"));

        Assert.Equal((0, 1, 0), (r.Creados, r.Actualizados, r.SinCambios));
        Assert.Equal("2l2", _existentes[0].Concepto);
    }

    [Fact]
    public async Task Un_valor_igual_a_lo_guardado_y_activo_no_guarda_nada()
    {
        _existentes = [Guardado("Turbo", "tipoVehiculo", "2L2")];

        var r = await Guardar(V("TURBO", "tipoVehiculo", "2L2"));

        Assert.Equal((0, 0, 1), (r.Creados, r.Actualizados, r.SinCambios));
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Los_repetidos_cuentan_una_vez_y_vale_el_ultimo_valido_sin_distinguir_mayusculas_del_contexto()
    {
        var r = await Guardar(
            V("Turbo", "tipoVehiculo", "C2"),
            V("TURBO", "TIPOVEHICULO", "2L2"),
            V("turbo", "tipoVehiculo", "3S3"),
            V("Turbo", "tipoVehiculo", ""));          // el último es inválido: se reporta y vale el válido anterior

        Assert.Equal(1, r.Creados);
        var error = Assert.Single(r.Errores);
        Assert.Equal((3, "CONCEPTO_REQUERIDO"), (error.Indice, error.Codigo));
        Assert.Equal("3S3", Assert.Single(_agregados).Concepto);
    }

    [Fact]
    public async Task Los_valores_de_otro_contexto_con_el_mismo_termino_son_distintos()
    {
        var r = await Guardar(V("Grande", "tipoVehiculo", "3S3"), V("Grande", "carroceria", "Furgón"));

        Assert.Equal(2, r.Creados);
    }

    // ---------------------------------------------------------------- guardar varios: errores

    [Fact]
    public async Task Cada_valor_malo_vuelve_con_su_posicion_y_codigo_y_los_buenos_se_guardan()
    {
        var r = await Guardar(
            null,
            V("Bueno", "tipoVehiculo", "2L2"),
            V(null, "tipoVehiculo", "2L2"),
            V(new string('a', 201), "tipoVehiculo", "2L2"),
            V("Sin contexto", "otro", "2L2"),
            V("Sin concepto", "tipoVehiculo", new string('x', 101)),
            V("Ciudad rara", "ciudad", "Pueblo"),
            V("Ciudad lejana", "ciudad", "12345"));

        Assert.Equal(1, r.Creados);
        Assert.Equal(
            new[] { (0, "TERMINO_REQUERIDO"), (2, "TERMINO_REQUERIDO"), (3, "TERMINO_REQUERIDO"), (4, "CONTEXTO_INVALIDO"), (5, "CONCEPTO_REQUERIDO"), (6, "CODIGO_DANE_INVALIDO"), (7, "MUNICIPIO_NO_ENCONTRADO") },
            r.Errores.Select(e => (e.Indice, e.Codigo)).ToArray());
        Assert.Null(r.Errores[0].Termino);
        Assert.Null(r.Errores[0].Contexto);
        Assert.Equal("Sin contexto", r.Errores[3].Termino);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Una_ciudad_igual_a_la_guardada_cuyo_codigo_ya_no_esta_en_el_catalogo_es_error_y_no_sin_cambios()
    {
        _existentes = [Guardado("Bodega", "ciudad", "12345000")];

        var r = await Guardar(V("Bodega", "ciudad", "12345"));

        Assert.Equal(0, r.SinCambios);
        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", Assert.Single(r.Errores).Codigo);
    }

    [Fact]
    public async Task Si_ningun_valor_pasa_responde_con_todo_en_cero_y_no_toca_la_base()
    {
        var r = await Guardar(null, V("", "tipoVehiculo", "2L2"));

        Assert.Equal((0, 0, 0, 2), (r.Creados, r.Actualizados, r.SinCambios, r.Errores.Count));
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _repo.Verify(x => x.ValoresParaEditarAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Una_lista_vacia_responde_200_con_todo_en_cero_y_sin_lista_o_con_mas_de_500_se_rechaza()
    {
        var vacia = await Guardar();
        Assert.Equal((0, 0, 0, 0), (vacia.Creados, vacia.Actualizados, vacia.SinCambios, vacia.Errores.Count));

        var sinLista = await Assert.ThrowsAsync<clsValidationFailedException>(() => Guardador().Handle(new clsGuardarValoresClienteCommand(ClienteId, null, null)));
        Assert.Equal("VALORES_REQUERIDOS", sinLista.Code);

        var demasiados = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Guardador().Handle(new clsGuardarValoresClienteCommand(ClienteId, null, Enumerable.Range(0, 501).Select(i => V($"T{i}", "tipoVehiculo", "2L2")).ToList())));
        Assert.Equal("DEMASIADOS_VALORES", demasiados.Code);
    }

    [Fact]
    public async Task El_catalogo_de_municipios_solo_se_carga_si_hay_alguna_ciudad_y_una_sola_vez()
    {
        await Guardar(V("Turbo", "tipoVehiculo", "2L2"));
        _municipios.Verify(m => m.ListarAsync(It.IsAny<CancellationToken>()), Times.Never);

        await Guardar(V("Bodega 1", "ciudad", "05001"), V("Bodega 2", "ciudad", "11001"), V("Bodega 3", "ciudad", "05001"));
        _municipios.Verify(m => m.ListarAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------------------------------------------------------------- guardar varios: el cliente

    [Fact]
    public async Task El_cliente_es_obligatorio_no_puede_ser_ambiguo_y_tiene_que_existir()
    {
        var valores = new[] { V("Turbo", "tipoVehiculo", "2L2") };
        var ambos = await Assert.ThrowsAsync<clsValidationFailedException>(() => Guardador().Handle(new clsGuardarValoresClienteCommand(ClienteId, "900123456", valores)));
        var ninguno = await Assert.ThrowsAsync<clsValidationFailedException>(() => Guardador().Handle(new clsGuardarValoresClienteCommand(null, null, valores)));
        var otro = Guid.NewGuid();
        _repo.Setup(r => r.ClienteExisteAsync(otro, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var noExiste = await Assert.ThrowsAsync<clsValidationFailedException>(() => Guardador().Handle(new clsGuardarValoresClienteCommand(otro, null, valores)));

        Assert.Equal(new[] { "CLIENTE_AMBIGUO", "CLIENTE_REQUERIDO", "CLIENTE_NO_ENCONTRADO" }, new[] { ambos.Code, ninguno.Code, noExiste.Code });
    }

    [Fact]
    public async Task Con_el_NIT_de_un_cliente_del_DW_sin_cliente_local_lo_crea_y_los_valores_quedan_de_ese_cliente()
    {
        _dw.Setup(d => d.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new clsClienteDwDto("BP1", "900123456", "Real SAS")]);

        var r = await Guardador().Handle(new clsGuardarValoresClienteCommand(null, "900.123.456-7", [V("Turbo", "tipoVehiculo", "2L2")]));

        Assert.Equal(1, r.Creados);
        var cliente = Assert.Single(_clientesAgregados);
        Assert.Equal(cliente.Id, Assert.Single(_agregados).ClienteId);
    }

    [Fact]
    public async Task Un_NIT_invalido_es_CLIENTE_NIT_INVALIDO()
    {
        var ex = await Assert.ThrowsAsync<clsValidationFailedException>(() =>
            Guardador().Handle(new clsGuardarValoresClienteCommand(null, "123", [V("Turbo", "tipoVehiculo", "2L2")])));

        Assert.Equal("CLIENTE_NIT_INVALIDO", ex.Code);
    }

    [Fact]
    public async Task Si_ningun_valor_pasa_el_cliente_que_se_habria_creado_por_NIT_no_se_guarda()
    {
        _dw.Setup(d => d.ListarAsync(It.IsAny<CancellationToken>())).ReturnsAsync([new clsClienteDwDto("BP1", "900123456", "Real SAS")]);

        var r = await Guardador().Handle(new clsGuardarValoresClienteCommand(null, "900123456", [V("", "tipoVehiculo", "2L2")]));

        Assert.Single(r.Errores);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---------------------------------------------------------------- guardar varios: choque de índice único

    [Fact]
    public async Task Ante_un_choque_de_indice_unico_se_repite_todo_una_vez_y_lo_que_ya_guardo_la_otra_peticion_cuenta_como_sin_cambios()
    {
        var llamadas = 0;
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(() =>
        {
            llamadas++;
            if (llamadas == 1)
            {
                // Mientras tanto la otra petición guardó el mismo término.
                _existentes = [Guardado("Turbo", "tipoVehiculo", "2L2")];
                throw ChoqueUnico;
            }
            return Task.FromResult(1);
        });

        var r = await Guardar(V("Turbo", "tipoVehiculo", "2L2"));

        Assert.Equal((0, 0, 1), (r.Creados, r.Actualizados, r.SinCambios));
        _repo.Verify(x => x.DescartarCambiosPendientes(), Times.Once);
        Assert.Equal(1, llamadas);
    }

    [Fact]
    public async Task Si_vuelve_a_chocar_la_excepcion_sigue()
    {
        _uow.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(ChoqueUnico);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Guardar(V("Turbo", "tipoVehiculo", "2L2")));

        Assert.Same(ChoqueUnico, ex);
        _uow.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _repo.Verify(x => x.DescartarCambiosPendientes(), Times.Exactly(2));
    }
}
