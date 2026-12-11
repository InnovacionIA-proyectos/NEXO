using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nexo.Api.Tests.Infra;

namespace Nexo.Api.Tests;

/// <summary>Municipio de origen y de destino en el API de servicios conexos: devolverlos, crear, editar y la carga por lote.</summary>
[Collection("api")]
public class clsServiciosConexosMunicipiosTests : IDisposable
{
    private const string Almacenamiento = "Almacenamiento";
    private const string Acompanamiento = "Acompañante vehicular total en moto";

    private readonly clsApiFixture _fx;
    private readonly List<string> _codigos = [];
    private readonly int[] _municipios;

    public clsServiciosConexosMunicipiosTests(clsApiFixture fx)
    {
        _fx = fx;
        _municipios = fx.WithDb(db => db.Municipios.OrderBy(m => m.Id).Select(m => m.Id).Take(3).ToArray());
        Assert.Equal(3, _municipios.Length);
    }

    private string Cod(string prefijo)
    {
        var codigo = $"{prefijo}_{Guid.NewGuid():N}"[..20];
        lock (_codigos) _codigos.Add(codigo);
        return codigo;
    }

    public void Dispose()
    {
        string[] codigos;
        lock (_codigos) codigos = [.. _codigos];
        try
        {
            _fx.WithDb(db =>
            {
                var ids = db.ServiciosConexos.Where(x => codigos.Contains(x.CodigoServicio)).Select(x => x.Id).ToList();
                db.AuditLogs.Where(a => a.Entidad == "servicios_conexos" && ids.Contains(a.EntidadId!.Value)).ExecuteDelete();
                db.ServiciosConexos.Where(x => ids.Contains(x.Id)).ExecuteDelete();
                return 0;
            });
        }
        catch (Microsoft.Data.SqlClient.SqlException) { }
    }

    private object Payload(string codigo, string tipo, int? origen, int? destino, string ciudad = "CIUDAD DE PRUEBA") => new
    {
        codigoServicio = codigo, tipoServicio = tipo, origen = ciudad, costoUnitario = 1000, unidad = "Por unidad", vigencia = "2026-12-31",
        origenMunicipioId = origen, destinoMunicipioId = destino,
    };

    [Fact]
    public async Task Crear_un_almacenamiento_guarda_el_municipio_y_el_catalogo_lo_devuelve()
    {
        var codigo = Cod("ALM");
        var resp = await _fx.Client("ServiciosLogisticos").PostJson("/api/servicios-conexos", Payload(codigo, Almacenamiento, _municipios[0], null));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var dto = await resp.Json();
        Assert.Equal(_municipios[0], dto.GetProperty("origenMunicipioId").GetInt32());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("destinoMunicipioId").ValueKind);

        var listado = await (await _fx.Client("Admin").GetAsync($"/api/servicios-conexos?q={codigo}")).Json();
        var item = listado.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("codigoServicio").GetString() == codigo);
        Assert.Equal(_municipios[0], item.GetProperty("origenMunicipioId").GetInt32());
    }

    [Fact]
    public async Task Crear_un_acompanamiento_guarda_origen_y_destino()
    {
        var resp = await _fx.Client("Admin").PostJson("/api/servicios-conexos", Payload(Cod("ACO"), Acompanamiento, _municipios[0], _municipios[1]));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var dto = await resp.Json();
        Assert.Equal(_municipios[0], dto.GetProperty("origenMunicipioId").GetInt32());
        Assert.Equal(_municipios[1], dto.GetProperty("destinoMunicipioId").GetInt32());
    }

    [Theory]
    [InlineData(Almacenamiento, null, null)]
    [InlineData(Almacenamiento, int.MaxValue, null)]
    [InlineData(Acompanamiento, 0, null)]
    public async Task Crear_sin_municipio_o_con_uno_que_no_existe_devuelve_400(string tipo, int? origen, int? destino)
    {
        // 0 se reemplaza por un municipio real para probar el destino faltante.
        if (origen == 0) origen = _municipios[0];
        var resp = await _fx.Client("Admin").PostJson("/api/servicios-conexos", Payload(Cod("MUN"), tipo, origen, destino));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", await resp.ErrorCode());
    }

    [Fact]
    public async Task Crear_un_precinto_no_lleva_municipio()
    {
        var resp = await _fx.Client("Admin").PostJson("/api/servicios-conexos",
            Payload(Cod("PRE"), "Precinto (Sello) Barra Satelital", _municipios[0], _municipios[1]));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var dto = await resp.Json();
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("origenMunicipioId").ValueKind);
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("destinoMunicipioId").ValueKind);
    }

    [Fact]
    public async Task Editar_cambia_el_municipio_que_viene_y_no_toca_el_que_no_viene()
    {
        var admin = _fx.Client("Admin");
        var id = (await (await admin.PostJson("/api/servicios-conexos", Payload(Cod("EDI"), Almacenamiento, _municipios[0], null))).Json()).GetProperty("id").GetGuid();

        var cambiado = await (await admin.PatchJson($"/api/servicios-conexos/{id}", new { origenMunicipioId = _municipios[1] })).Json();
        Assert.Equal(_municipios[1], cambiado.GetProperty("origenMunicipioId").GetInt32());

        var sinTocar = await (await admin.PatchJson($"/api/servicios-conexos/{id}", new { costoUnitario = 1200 })).Json();
        Assert.Equal(_municipios[1], sinTocar.GetProperty("origenMunicipioId").GetInt32());

        var invalido = await admin.PatchJson($"/api/servicios-conexos/{id}", new { origenMunicipioId = int.MaxValue });
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
        Assert.Equal("MUNICIPIO_NO_ENCONTRADO", await invalido.ErrorCode());
    }

    [Fact]
    public async Task Lote_crea_las_validas_y_omite_las_que_no_tienen_municipio_con_su_fila()
    {
        var a = Cod("LOA"); var b = Cod("LOB"); var c = Cod("LOC"); var d = Cod("LOD");
        var filas = new object[]
        {
            Payload(a, Almacenamiento, _municipios[0], null),
            Payload(b, Almacenamiento, null, null),
            Payload(c, Acompanamiento, _municipios[0], int.MaxValue),
            Payload(d, "Precinto (Sello) Barra Satelital", null, null),
        };

        var resp = await _fx.Client("ServiciosLogisticos").PostJson("/api/servicios-conexos/lote", filas);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var r = await resp.Json();
        Assert.Equal(2, r.GetProperty("creadas").GetInt32());
        var omitidas = r.GetProperty("omitidas").EnumerateArray().ToList();
        Assert.Equal(new[] { 2, 3 }, omitidas.Select(o => o.GetProperty("fila").GetInt32()).ToArray());
        Assert.Equal("Fila 2: el municipio de origen no está en el catálogo", omitidas[0].GetProperty("motivo").GetString());
        Assert.Equal("Fila 3: el municipio de destino no está en el catálogo", omitidas[1].GetProperty("motivo").GetString());

        var guardados = _fx.WithDb(db => db.ServiciosConexos.Where(s => s.CodigoServicio == a || s.CodigoServicio == b || s.CodigoServicio == d)
            .ToDictionary(s => s.CodigoServicio, s => s.OrigenMunicipioId));
        Assert.Equal(_municipios[0], guardados[a]);
        Assert.False(guardados.ContainsKey(b));
        Assert.Null(guardados[d]);
    }

    [Fact]
    public async Task Lote_omite_un_servicio_que_ya_existe()
    {
        var codigo = Cod("LOX");
        var admin = _fx.Client("Admin");
        await admin.PostJson("/api/servicios-conexos", Payload(codigo, Almacenamiento, _municipios[0], null));

        var r = await (await admin.PostJson("/api/servicios-conexos/lote", new[] { Payload(codigo, Almacenamiento, _municipios[0], null) })).Json();

        Assert.Equal(0, r.GetProperty("creadas").GetInt32());
        Assert.Contains("Ya existe", r.GetProperty("omitidas")[0].GetProperty("motivo").GetString());
    }

    // ---- zonas SAP de los servicios de región

    private string[] Zonas() => _zonas ??= _fx.WithDb(db => db.Municipios.Where(m => m.ZonaTarificacion != null)
        .Select(m => m.ZonaTarificacion!).Distinct().OrderBy(z => z).Take(3).ToArray());

    private string[]? _zonas;

    private static string[] Lista(JsonElement e) => e.EnumerateArray().Select(x => x.GetString()!).OrderBy(x => x, StringComparer.Ordinal).ToArray();

    private object PayloadDeRegion(string codigo, string[]? origenZonas, string[]? destinoZonas = null, int? origenMunicipio = null) => new
    {
        codigoServicio = codigo, tipoServicio = Almacenamiento, origen = "REGION DE PRUEBA", costoUnitario = 1000, unidad = "Por unidad", vigencia = "2026-12-31",
        origenMunicipioId = origenMunicipio, origenZonas, destinoZonas,
    };

    [Fact]
    public async Task Crear_un_servicio_de_region_guarda_sus_zonas_sin_municipio_y_el_catalogo_las_devuelve()
    {
        var zonas = Zonas();
        var codigo = Cod("REG");
        var resp = await _fx.Client("ServiciosLogisticos").PostJson("/api/servicios-conexos", PayloadDeRegion(codigo, [zonas[0], zonas[1]]));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var dto = await resp.Json();
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("origenMunicipioId").ValueKind);
        Assert.Equal(new[] { zonas[0], zonas[1] }.OrderBy(z => z, StringComparer.Ordinal).ToArray(), Lista(dto.GetProperty("origenZonas")));
        Assert.Equal(0, dto.GetProperty("destinoZonas").GetArrayLength());

        var listado = await (await _fx.Client("Admin").GetAsync($"/api/servicios-conexos?q={codigo}")).Json();
        var item = listado.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("codigoServicio").GetString() == codigo);
        Assert.Equal(2, item.GetProperty("origenZonas").GetArrayLength());
    }

    [Fact]
    public async Task Un_servicio_sin_zonas_las_devuelve_vacias()
    {
        var resp = await _fx.Client("Admin").PostJson("/api/servicios-conexos", Payload(Cod("SIN"), Almacenamiento, _municipios[0], null));

        var dto = await resp.Json();
        Assert.Equal(0, dto.GetProperty("origenZonas").GetArrayLength());
        Assert.Equal(0, dto.GetProperty("destinoZonas").GetArrayLength());
    }

    [Fact]
    public async Task Editar_el_precio_deja_las_zonas_igual_y_mandar_zonas_reemplaza_las_que_habia()
    {
        var zonas = Zonas();
        var admin = _fx.Client("Admin");
        var id = (await (await admin.PostJson("/api/servicios-conexos", PayloadDeRegion(Cod("REE"), [zonas[0], zonas[1]]))).Json()).GetProperty("id").GetGuid();

        var precio = await (await admin.PatchJson($"/api/servicios-conexos/{id}", new { costoUnitario = 1500 })).Json();
        Assert.Equal(1500m, precio.GetProperty("costoUnitario").GetDecimal());
        Assert.Equal(JsonValueKind.Null, precio.GetProperty("origenMunicipioId").ValueKind);
        Assert.Equal(2, precio.GetProperty("origenZonas").GetArrayLength());

        var cambio = await (await admin.PatchJson($"/api/servicios-conexos/{id}", new { origenZonas = new[] { zonas[1], zonas[2] } })).Json();
        Assert.Equal(new[] { zonas[1], zonas[2] }.OrderBy(z => z, StringComparer.Ordinal).ToArray(), Lista(cambio.GetProperty("origenZonas")));
        Assert.Equal(2, _fx.WithDb(db => db.ServiciosConexosZonas.Count(z => z.ServicioConexoId == id)));
    }

    [Fact]
    public async Task Municipio_y_zonas_a_la_vez_o_una_zona_inexistente_se_rechazan()
    {
        var zonas = Zonas();
        var admin = _fx.Client("Admin");

        var ambos = await admin.PostJson("/api/servicios-conexos", PayloadDeRegion(Cod("AMB"), [zonas[0]], origenMunicipio: _municipios[0]));
        Assert.Equal(HttpStatusCode.BadRequest, ambos.StatusCode);
        Assert.Equal("MUNICIPIO_Y_ZONAS", await ambos.ErrorCode());

        var falsa = await admin.PostJson("/api/servicios-conexos", PayloadDeRegion(Cod("FAL"), ["ZTC_NO_EXISTE"]));
        Assert.Equal(HttpStatusCode.BadRequest, falsa.StatusCode);
        Assert.Equal("ZONA_NO_ENCONTRADA", await falsa.ErrorCode());
    }

    [Fact]
    public async Task Lote_guarda_las_zonas_y_omite_las_filas_con_municipio_y_zonas_o_con_zonas_inexistentes()
    {
        var zonas = Zonas();
        var a = Cod("LZA"); var b = Cod("LZB"); var c = Cod("LZC");
        var filas = new object[]
        {
            PayloadDeRegion(a, [zonas[0]]),
            PayloadDeRegion(b, [zonas[0]], origenMunicipio: _municipios[0]),
            PayloadDeRegion(c, ["ZTC_NO_EXISTE"]),
        };

        var r = await (await _fx.Client("Admin").PostJson("/api/servicios-conexos/lote", filas)).Json();

        Assert.Equal(1, r.GetProperty("creadas").GetInt32());
        var omitidas = r.GetProperty("omitidas").EnumerateArray().Select(o => o.GetProperty("motivo").GetString()).ToArray();
        Assert.Equal(new[] { "Fila 2: el origen lleva municipio o zonas, no los dos", "Fila 3: la zona ZTC_NO_EXISTE no está en el catálogo de municipios" }, omitidas);
        Assert.Equal(1, _fx.WithDb(db => db.ServiciosConexosZonas.Count(z => z.Servicio!.CodigoServicio == a)));
    }

    [Fact]
    public async Task Al_borrar_un_servicio_la_base_borra_sus_zonas()
    {
        var zonas = Zonas();
        var id = (await (await _fx.Client("Admin").PostJson("/api/servicios-conexos", PayloadDeRegion(Cod("BOR"), [zonas[0], zonas[1]]))).Json()).GetProperty("id").GetGuid();

        _fx.WithDb(db => db.ServiciosConexos.Where(s => s.Id == id).ExecuteDelete());

        Assert.Equal(0, _fx.WithDb(db => db.ServiciosConexosZonas.Count(z => z.ServicioConexoId == id)));
    }

    [Fact]
    public async Task Lote_vacio_devuelve_400_y_un_rol_sin_permiso_devuelve_403()
    {
        var vacio = await _fx.Client("Admin").PostJson("/api/servicios-conexos/lote", Array.Empty<object>());
        Assert.Equal(HttpStatusCode.BadRequest, vacio.StatusCode);
        Assert.Equal("SERVICIOS_REQUERIDOS", await vacio.ErrorCode());

        var sinPermiso = await _fx.Client("AdminBiblioteca").PostJson("/api/servicios-conexos/lote", new[] { Payload("X", Almacenamiento, 1, null) });
        Assert.Equal(HttpStatusCode.Forbidden, sinPermiso.StatusCode);
    }
}
