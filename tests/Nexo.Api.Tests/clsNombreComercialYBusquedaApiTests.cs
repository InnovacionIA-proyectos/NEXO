using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nexo.Api.Tests.Infra;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;
using Nexo.Domain.Usuarios.Entidades;

namespace Nexo.Api.Tests;

/// <summary>
/// El nombre del comercial: se guarda con la solicitud al capturar (el que manda Cotifly o, si no, el del usuario autenticado) y vuelve en el costeo y en la Bandeja.
/// Y la búsqueda de la Bandeja por cliente, NIT o comercial, sobre todas las solicitudes y sin mayúsculas ni tildes.
/// </summary>
[Collection("api")]
public class clsNombreComercialYBusquedaApiTests(clsApiFixture fx)
{
    private readonly clsDatosDePrueba _datos = new(fx);

    private Task<HttpResponseMessage> Capturar(string referencia, object? nombreComercial, bool incluirCampo = true)
    {
        var cuerpo = new Dictionary<string, object?>
        {
            ["clienteId"] = fx.AnyClienteId(), ["tipo"] = "spot", ["referencia"] = referencia,
            ["lineas"] = new[] { new { origen = "Bogotá", destino = "Medellín", tipoVehiculo = "3S3", peso = 1000 } },
        };
        if (incluirCampo) cuerpo["nombreComercial"] = nombreComercial;
        return fx.Client("Comercial").PostJson("/api/captura-solicitudes", cuerpo);
    }

    private string? Guardado(Guid id) => fx.WithDb(db => db.Solicitudes.AsNoTracking().Single(s => s.Id == id).NombreComercial);

    // ---------------------------------------------------------------- captura

    [Fact]
    public async Task Una_captura_con_nombreComercial_guarda_ese_nombre_sin_espacios_sobrantes()
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var resp = await Capturar(clsDatosDePrueba.NuevaReferencia(), "  María Pérez Gómez ");

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var id = (await resp.Json()).GetProperty("id").GetGuid();
        try { Assert.Equal("María Pérez Gómez", Guardado(id)); }
        finally { _datos.Eliminar(id, inicio); }
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("   ", true)]
    [InlineData(null, false)]
    public async Task Sin_nombreComercial_se_guarda_el_nombre_del_usuario_autenticado(string? nombre, bool incluirCampo)
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var resp = await Capturar(clsDatosDePrueba.NuevaReferencia(), nombre, incluirCampo);

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var id = (await resp.Json()).GetProperty("id").GetGuid();
        try { Assert.Equal("Test User", Guardado(id)); }
        finally { _datos.Eliminar(id, inicio); }
    }

    [Fact]
    public async Task Un_nombre_de_200_caracteres_se_acepta_y_uno_de_mas_se_rechaza_sin_guardar_nada()
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var justo = await Capturar(clsDatosDePrueba.NuevaReferencia(), new string('A', 200));
        Assert.Equal(HttpStatusCode.Created, justo.StatusCode);
        var id = (await justo.Json()).GetProperty("id").GetGuid();
        try { Assert.Equal(200, Guardado(id)!.Length); }
        finally { _datos.Eliminar(id, inicio); }

        var referencia = clsDatosDePrueba.NuevaReferencia();
        var largo = await Capturar(referencia, new string('A', 201));
        Assert.Equal(HttpStatusCode.BadRequest, largo.StatusCode);
        Assert.False(fx.WithDb(db => db.Solicitudes.Any(s => s.CondicionesServicio != null && s.CondicionesServicio.Contains(referencia))));
    }

    [Fact]
    public async Task El_costeo_devuelve_el_nombre_del_comercial()
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var resp = await Capturar(clsDatosDePrueba.NuevaReferencia(), "Laura Ríos");
        var id = (await resp.Json()).GetProperty("id").GetGuid();
        try
        {
            var costeo = await (await fx.Client("AdminTarifas").GetAsync($"/api/solicitudes/{id}")).Json();

            Assert.Equal("Laura Ríos", costeo.GetProperty("solicitud").GetProperty("nombreComercial").GetString());
        }
        finally { _datos.Eliminar(id, inicio); }
    }

    // ---------------------------------------------------------------- bandeja

    private sealed class clsEscenario : IDisposable
    {
        private readonly clsApiFixture _fx;
        public Guid Comercial { get; } = Guid.NewGuid();
        public Guid Ajeno { get; } = Guid.NewGuid();
        public Guid Garcia { get; } = Guid.NewGuid();
        public Guid Otro { get; } = Guid.NewGuid();
        private readonly List<Guid> _solicitudes = [];

        public clsEscenario(clsApiFixture fx)
        {
            _fx = fx;
            var marca = Guid.NewGuid().ToString("N")[..6];
            _fx.WithDb(db =>
            {
                foreach (var id in new[] { Comercial, Ajeno })
                    db.Usuarios.Add(new clsUsuario { Id = id, Nombre = "Comercial 494 " + id.ToString("N")[..6], Email = $"c494-{id:N}@boterosoto.com.co", Rol = RolUsuario.Comercial });
                db.Clientes.Add(new clsCliente { Id = Garcia, Nombre = $"GARCÍA Y HIJOS {marca}", Nit = "900123456-7" });
                db.Clientes.Add(new clsCliente { Id = Otro, Nombre = $"Transportes del Sur {marca}", Nit = "800555111-2" });
                return db.SaveChanges();
            });
        }

        public Guid Crear(Guid cliente, string? comercialNombre, Guid creador, EstadoSolicitud estado = EstadoSolicitud.Pendiente)
        {
            var id = _fx.WithDb(db =>
            {
                var s = new clsSolicitud { ClienteId = cliente, Tipo = TipoSolicitud.Spot, Estado = estado, CreadoPor = creador, NombreComercial = comercialNombre };
                s.Lineas.Add(new clsLineaSolicitud { SolicitudId = s.Id, EstadoLinea = EstadoLinea.PorCostear, Peso = 1000 });
                db.Solicitudes.Add(s);
                db.SaveChanges();
                return s.Id;
            });
            _solicitudes.Add(id);
            return id;
        }

        public void Dispose() => _fx.WithDb(db =>
        {
            db.LineasSolicitud.Where(l => _solicitudes.Contains(l.SolicitudId)).ExecuteDelete();
            db.Solicitudes.Where(s => _solicitudes.Contains(s.Id)).ExecuteDelete();
            db.Clientes.Where(c => c.Id == Garcia || c.Id == Otro).ExecuteDelete();
            db.Usuarios.Where(u => u.Id == Comercial || u.Id == Ajeno).ExecuteDelete();
            return 0;
        });
    }

    private async Task<JsonElement> Bandeja(Guid comercial, string consulta, string rol = "Comercial")
    {
        var resp = await fx.Client(rol, comercial).GetAsync($"/api/solicitudes?pageSize=200&{consulta}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return await resp.Json();
    }

    private static HashSet<Guid> Ids(JsonElement pagina) => pagina.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToHashSet();

    [Fact]
    public async Task La_bandeja_trae_el_nombre_del_comercial_de_cada_solicitud()
    {
        using var e = new clsEscenario(fx);
        var s = e.Crear(e.Garcia, "José Rodríguez", e.Comercial);

        var item = (await Bandeja(e.Comercial, "")).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == s);

        Assert.Equal("José Rodríguez", item.GetProperty("nombreComercial").GetString());
    }

    [Theory]
    [InlineData("garcia")]
    [InlineData("GARCÍA")]
    [InlineData("hijos")]
    public async Task La_busqueda_por_cliente_no_distingue_mayusculas_ni_tildes(string q)
    {
        using var e = new clsEscenario(fx);
        var garcia = e.Crear(e.Garcia, "Ana", e.Comercial);
        var otro = e.Crear(e.Otro, "Ana", e.Comercial);

        var ids = Ids(await Bandeja(e.Comercial, $"q={Uri.EscapeDataString(q)}"));

        Assert.Contains(garcia, ids);
        Assert.DoesNotContain(otro, ids);
    }

    [Theory]
    [InlineData("900123456")]            // sin puntos ni dígito de verificación
    [InlineData("900.123.456-7")]        // tal como lo escribe el cliente
    [InlineData("123456")]               // un pedazo («contiene»)
    public async Task La_busqueda_por_NIT_compara_solo_los_digitos(string q)
    {
        using var e = new clsEscenario(fx);
        var garcia = e.Crear(e.Garcia, "Ana", e.Comercial);
        var otro = e.Crear(e.Otro, "Ana", e.Comercial);

        var ids = Ids(await Bandeja(e.Comercial, $"q={Uri.EscapeDataString(q)}"));

        Assert.Contains(garcia, ids);
        Assert.DoesNotContain(otro, ids);
    }

    [Theory]
    [InlineData("jose")]
    [InlineData("JOSÉ ro")]
    public async Task La_busqueda_por_comercial_no_distingue_mayusculas_ni_tildes(string q)
    {
        using var e = new clsEscenario(fx);
        var deJose = e.Crear(e.Garcia, "José Rodríguez", e.Comercial);
        var deAna = e.Crear(e.Otro, "Ana Torres", e.Comercial);

        var ids = Ids(await Bandeja(e.Comercial, $"q={Uri.EscapeDataString(q)}"));

        Assert.Contains(deJose, ids);
        Assert.DoesNotContain(deAna, ids);
    }

    [Fact]
    public async Task El_total_corresponde_a_lo_encontrado_se_combina_con_el_estado_y_no_se_limita_a_una_pagina()
    {
        using var e = new clsEscenario(fx);
        for (var i = 0; i < 4; i++) e.Crear(e.Garcia, "Ana", e.Comercial);
        var entregada = e.Crear(e.Garcia, "Ana", e.Comercial, EstadoSolicitud.Entregada);
        e.Crear(e.Otro, "Ana", e.Comercial);

        var resp = await fx.Client("Comercial", e.Comercial).GetAsync("/api/solicitudes?pageSize=2&page=2&q=garcia");
        var pagina = await resp.Json();
        Assert.Equal(4, pagina.GetProperty("total").GetInt32());          // las 4 pendientes de García, aunque la página traiga 2
        Assert.Equal(2, pagina.GetProperty("items").GetArrayLength());

        var entregadas = await Bandeja(e.Comercial, "q=garcia&estado=Entregada");
        Assert.Equal(entregada, Assert.Single(Ids(entregadas)));
    }

    [Fact]
    public async Task Un_Comercial_solo_encuentra_sus_propias_solicitudes_y_un_administrador_las_de_todos()
    {
        using var e = new clsEscenario(fx);
        var propia = e.Crear(e.Garcia, "Ana", e.Comercial);
        var ajena = e.Crear(e.Garcia, "Ana", e.Ajeno);

        var delComercial = Ids(await Bandeja(e.Comercial, "q=garcia"));
        var delAdmin = Ids(await Bandeja(e.Comercial, "q=garcia", rol: "AdminTarifas"));

        Assert.Equal(propia, Assert.Single(delComercial));
        Assert.Contains(propia, delAdmin);
        Assert.Contains(ajena, delAdmin);
    }

    [Fact]
    public async Task Los_comodines_de_LIKE_se_buscan_como_texto_y_no_traen_todo()
    {
        using var e = new clsEscenario(fx);
        e.Crear(e.Garcia, "Ana", e.Comercial);

        Assert.Empty(Ids(await Bandeja(e.Comercial, "q=%25")));
        Assert.Empty(Ids(await Bandeja(e.Comercial, "q=_")));
    }

    [Fact]
    public async Task Sin_q_la_bandeja_responde_como_siempre()
    {
        using var e = new clsEscenario(fx);
        var a = e.Crear(e.Garcia, "Ana", e.Comercial);
        var b = e.Crear(e.Otro, "Ana", e.Comercial);

        var ids = Ids(await Bandeja(e.Comercial, ""));
        Assert.Contains(a, ids);
        Assert.Contains(b, ids);
    }
}
