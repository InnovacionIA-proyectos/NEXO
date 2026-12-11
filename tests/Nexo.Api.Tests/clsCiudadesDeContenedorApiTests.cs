using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nexo.Api.Tests.Infra;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Solicitudes.Entidades;

namespace Nexo.Api.Tests;

/// <summary>
/// Municipio de la ciudad de levante y de la de devolución del contenedor, contra la API y la base reales: los tres endpoints que crean líneas
/// aceptan <c>ciudadLevanteMunicipioId</c> / <c>ciudadDevolucionMunicipioId</c>, guardan el nombre oficial y el id, y <c>GET /api/solicitudes/{id}</c>
/// los devuelve. RIONEGRO existe dos veces: Antioquia (85) y Santander (911).
/// </summary>
[Collection("api")]
public class clsCiudadesDeContenedorApiTests(clsApiFixture fx)
{
    private const int RionegroAntioquia = 85;
    private const int RionegroSantander = 911;
    private const int IdInexistente = 2_000_000_000;

    private readonly List<Guid> _solicitudes = [];
    private readonly List<Guid> _rutas = [];

    private static string Marca() => $"T541{Guid.NewGuid():N}"[..12].ToUpperInvariant();

    private void Limpiar()
    {
        try
        {
            fx.WithDb(db =>
            {
                db.Cotizaciones.Where(c => _solicitudes.Contains(c.SolicitudId)).ExecuteDelete();
                db.LineasSolicitud.Where(l => _solicitudes.Contains(l.SolicitudId)).ExecuteDelete();
                db.Solicitudes.Where(s => _solicitudes.Contains(s.Id)).ExecuteDelete();
                db.Rutas.Where(r => _rutas.Contains(r.Id)).ExecuteDelete();
                return 0;
            });
        }
        catch (Microsoft.Data.SqlClient.SqlException) { }
    }

    private async Task<Guid> Capturar(object linea, string? notas = null)
    {
        var resp = await fx.Client().PostJson("/api/captura-solicitudes", new { clienteId = fx.AnyClienteId(), tipo = "spot", notas, lineas = new[] { linea } });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var id = (await resp.Json()).GetProperty("id").GetGuid();
        _solicitudes.Add(id);
        return id;
    }

    private async Task<JsonElement> PrimeraLinea(Guid solicitudId)
    {
        var resp = await fx.Client().GetAsync($"/api/solicitudes/{solicitudId}");
        Assert.True(resp.IsSuccessStatusCode, await resp.Content.ReadAsStringAsync());
        return (await resp.Json()).GetProperty("lineas")[0];
    }

    [Fact]
    public async Task La_captura_guarda_el_nombre_oficial_y_el_id_y_el_GET_los_devuelve()
    {
        try
        {
            var id = await Capturar(new
            {
                origen = "Medellín", destino = "Bogotá", peso = 10000,
                ciudadDevolucionMunicipioId = RionegroSantander, ciudadLevanteMunicipioId = RionegroAntioquia,
            });

            var linea = await PrimeraLinea(id);

            Assert.Equal("RIONEGRO", linea.GetProperty("ciudadDevolucionContenedor").GetString());
            Assert.Equal(RionegroSantander, linea.GetProperty("ciudadDevolucionMunicipioId").GetInt32());
            Assert.True(linea.GetProperty("retornaContenedor").GetBoolean());
            Assert.Equal("RIONEGRO", linea.GetProperty("ciudadLevanteContenedor").GetString());
            Assert.Equal(RionegroAntioquia, linea.GetProperty("ciudadLevanteMunicipioId").GetInt32());
            Assert.True(linea.GetProperty("levanteContenedorDiferente").GetBoolean());
        }
        finally { Limpiar(); }
    }

    [Fact]
    public async Task Una_linea_sin_ids_se_guarda_como_siempre_y_el_GET_devuelve_los_ids_en_null()
    {
        try
        {
            var id = await Capturar(new { origen = "Medellín", destino = "Bogotá", peso = 10000, ciudadDevolucionContenedor = "Cartagena", ciudadLevanteContenedor = "Cali" });

            var linea = await PrimeraLinea(id);

            Assert.Equal("Cartagena", linea.GetProperty("ciudadDevolucionContenedor").GetString());
            Assert.True(linea.GetProperty("retornaContenedor").GetBoolean());
            Assert.Equal("Cali", linea.GetProperty("ciudadLevanteContenedor").GetString());
            Assert.Equal(JsonValueKind.Null, linea.GetProperty("ciudadDevolucionMunicipioId").ValueKind);
            Assert.Equal(JsonValueKind.Null, linea.GetProperty("ciudadLevanteMunicipioId").ValueKind);
        }
        finally { Limpiar(); }
    }

    [Fact]
    public async Task Un_levante_con_el_mismo_id_del_origen_no_se_guarda_como_levante()
    {
        try
        {
            var id = await Capturar(new
            {
                origen = "Rionegro", destino = "Bogotá", peso = 10000,
                origenMunicipioId = RionegroSantander, ciudadLevanteMunicipioId = RionegroSantander,
            });

            var linea = await PrimeraLinea(id);

            Assert.False(linea.GetProperty("levanteContenedorDiferente").GetBoolean());
            Assert.Equal(JsonValueKind.Null, linea.GetProperty("ciudadLevanteContenedor").ValueKind);
            Assert.Equal(JsonValueKind.Null, linea.GetProperty("ciudadLevanteMunicipioId").ValueKind);
        }
        finally { Limpiar(); }
    }

    [Theory]
    [InlineData("ciudadLevanteMunicipioId", "levante")]
    [InlineData("ciudadDevolucionMunicipioId", "devolución")]
    public async Task Un_id_que_no_existe_es_400_MUNICIPIO_NO_ENCONTRADO_y_no_guarda_nada(string campo, string cual)
    {
        var notas = Marca();
        var linea = new Dictionary<string, object?> { ["origen"] = "Medellín", ["destino"] = "Bogotá", ["peso"] = 10000, [campo] = IdInexistente };
        try
        {
            var resp = await fx.Client().PostJson("/api/captura-solicitudes", new { clienteId = fx.AnyClienteId(), tipo = "spot", notas, lineas = new[] { linea } });

            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            Assert.Equal("MUNICIPIO_NO_ENCONTRADO", await resp.ErrorCode());
            Assert.Contains($"Línea 1: el municipio de {cual} {IdInexistente} no existe en el catálogo", await resp.Content.ReadAsStringAsync());
            Assert.Equal(0, fx.WithDb(db => db.Solicitudes.Count(s => s.CondicionesServicio != null && s.CondicionesServicio.Contains(notas))));
        }
        finally { Limpiar(); }
    }

    // ---------------------------------------------------------------- POST /api/solicitudes y lineas:bulk

    private Guid NuevaRuta(string marca)
    {
        var ruta = new clsRuta { Origen = $"{marca} ORIGEN", Destino = $"{marca} DESTINO", OrigenMunicipioId = RionegroSantander };
        fx.WithDb(db => { db.Rutas.Add(ruta); db.SaveChanges(); return 0; });
        _rutas.Add(ruta.Id);
        return ruta.Id;
    }

    private clsLineaSolicitud Linea(Guid solicitudId) => fx.WithDb(db => db.LineasSolicitud.AsNoTracking().Single(l => l.SolicitudId == solicitudId));

    [Fact]
    public async Task Crear_una_solicitud_guarda_las_ciudades_de_la_linea_con_su_municipio()
    {
        var rutaId = NuevaRuta(Marca());
        try
        {
            var resp = await fx.Client().PostJson("/api/solicitudes", new
            {
                clienteId = fx.AnyClienteId(), tipo = "spot",
                linea = new { rutaId, peso = 5000, ciudadLevanteMunicipioId = RionegroAntioquia, ciudadDevolucionMunicipioId = RionegroSantander },
            });
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var id = (await resp.Json()).GetProperty("id").GetGuid();
            _solicitudes.Add(id);

            var linea = Linea(id);
            Assert.Equal(("RIONEGRO", RionegroAntioquia, true), (linea.CiudadLevanteContenedor, linea.CiudadLevanteMunicipioId, linea.LevanteContenedorDiferente));
            Assert.Equal(("RIONEGRO", RionegroSantander, true), (linea.CiudadDevolucionContenedor, linea.CiudadDevolucionMunicipioId, linea.RetornaContenedor));
        }
        finally { Limpiar(); }
    }

    [Fact]
    public async Task Crear_una_solicitud_con_un_levante_igual_al_origen_de_la_ruta_no_lo_guarda_como_levante()
    {
        var rutaId = NuevaRuta(Marca());
        try
        {
            var resp = await fx.Client().PostJson("/api/solicitudes", new
            {
                clienteId = fx.AnyClienteId(), tipo = "spot", linea = new { rutaId, peso = 5000, ciudadLevanteMunicipioId = RionegroSantander },
            });
            var id = (await resp.Json()).GetProperty("id").GetGuid();
            _solicitudes.Add(id);

            var linea = Linea(id);
            Assert.False(linea.LevanteContenedorDiferente);
            Assert.Null(linea.CiudadLevanteContenedor);
            Assert.Null(linea.CiudadLevanteMunicipioId);
        }
        finally { Limpiar(); }
    }

    [Fact]
    public async Task Crear_una_solicitud_con_un_id_inexistente_es_400_y_no_guarda_la_solicitud()
    {
        var rutaId = NuevaRuta(Marca());
        try
        {
            var antes = fx.WithDb(db => db.Solicitudes.Count());

            var resp = await fx.Client().PostJson("/api/solicitudes", new
            {
                clienteId = fx.AnyClienteId(), tipo = "spot", linea = new { rutaId, peso = 5000, ciudadDevolucionMunicipioId = IdInexistente },
            });

            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            Assert.Equal("MUNICIPIO_NO_ENCONTRADO", await resp.ErrorCode());
            Assert.Equal(antes, fx.WithDb(db => db.Solicitudes.Count()));
        }
        finally { Limpiar(); }
    }

    [Fact]
    public async Task Cargar_lineas_en_bulk_guarda_las_ciudades_de_cada_linea_y_rechaza_el_lote_con_un_id_inexistente()
    {
        var rutaId = NuevaRuta(Marca());
        try
        {
            var crear = await fx.Client().PostJson("/api/solicitudes", new { clienteId = fx.AnyClienteId(), tipo = "licitacion" });
            Assert.Equal(HttpStatusCode.Created, crear.StatusCode);
            var id = (await crear.Json()).GetProperty("id").GetGuid();
            _solicitudes.Add(id);

            var malo = await fx.Client().PostJson($"/api/solicitudes/{id}/lineas:bulk", new
            {
                lineas = new object[] { new { rutaId, peso = 1000, ciudadDevolucionMunicipioId = RionegroSantander }, new { rutaId, peso = 1000, ciudadLevanteMunicipioId = IdInexistente } },
            });
            Assert.Equal(HttpStatusCode.BadRequest, malo.StatusCode);
            Assert.Contains("Línea 2: el municipio de levante", await malo.Content.ReadAsStringAsync());
            Assert.Equal(0, fx.WithDb(db => db.LineasSolicitud.Count(l => l.SolicitudId == id)));

            var bueno = await fx.Client().PostJson($"/api/solicitudes/{id}/lineas:bulk", new
            {
                lineas = new object[]
                {
                    new { rutaId, peso = 1000, ciudadDevolucionMunicipioId = RionegroSantander },
                    new { rutaId, peso = 1000, ciudadLevanteMunicipioId = RionegroAntioquia },
                    new { rutaId, peso = 1000 },
                },
            });
            Assert.Equal(HttpStatusCode.Accepted, bueno.StatusCode);

            var lineas = fx.WithDb(db => db.LineasSolicitud.AsNoTracking().Where(l => l.SolicitudId == id).OrderBy(l => l.NumeroLinea).ToList());
            Assert.Equal(3, lineas.Count);
            Assert.Equal(("RIONEGRO", RionegroSantander, true), (lineas[0].CiudadDevolucionContenedor, lineas[0].CiudadDevolucionMunicipioId, lineas[0].RetornaContenedor));
            Assert.Equal(("RIONEGRO", RionegroAntioquia, true), (lineas[1].CiudadLevanteContenedor, lineas[1].CiudadLevanteMunicipioId, lineas[1].LevanteContenedorDiferente));
            Assert.Equal((null, null, false), (lineas[2].CiudadDevolucionContenedor, lineas[2].CiudadDevolucionMunicipioId, lineas[2].RetornaContenedor));
        }
        finally { Limpiar(); }
    }
}
