using System.Net;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Catalogos.Interfaces;
using Nexo.Domain.Cubicacion.Entidades;

namespace Nexo.Api.Tests;

/// <summary>
/// La carrocería contra la API y la base reales: la de la línea se guarda aunque no tenga vehículo (y en Contenedor es siempre Portacontenedores) y la de las tarifas de plaza
/// (crear, editar, importar y exportar) forma parte de lo que las hace distintas. Los catálogos de SAP son de mentira y las carrocerías del catálogo las siembra la prueba.
/// </summary>
[Collection("api")]
public class clsCarroceriaApiTests(clsApiFixture fx)
{
    private const string Linea = "Oferta de Expedición Nacional";
    private const string CuposYCajas = "Cupo";
    private readonly clsDatosDePrueba _datos = new(fx);

    private sealed class LineasDeMentira : ILineasNegocioPort
    {
        public Task<IReadOnlyList<clsLineaNegocioDto>> ListarAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<clsLineaNegocioDto>>([new(1, Linea)]);
    }

    private sealed class ClasesDeMentira : IClasesViajePort
    {
        public Task<IReadOnlyList<clsClaseViajeDto>> ListarAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<clsClaseViajeDto>>([new(1, CuposYCajas), new(2, "Contenedor")]);
    }

    private HttpClient Cliente(string rol)
    {
        var fabrica = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<ILineasNegocioPort>();
            s.RemoveAll<IClasesViajePort>();
            s.AddSingleton<ILineasNegocioPort>(new LineasDeMentira());
            s.AddSingleton<IClasesViajePort>(new ClasesDeMentira());
        }));
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add(clsTestAuthHandler.RoleHeader, rol);
        return c;
    }

    private sealed class CatalogoSembrado : IDisposable
    {
        private readonly clsApiFixture _fx;
        private readonly string _marca = "T491" + Guid.NewGuid().ToString("N")[..8];

        public CatalogoSembrado(clsApiFixture fx)
        {
            _fx = fx;
            _fx.WithDb(db =>
            {
                foreach (var (codigo, nombre) in new[] { ("FURGON", "Furgón"), ("ESTACAS", "Estacas"), ("PORTACONTENEDORES", "Portacontenedores") })
                    if (!db.TiposCarroceriaCatalogo.Any(c => c.CodigoCarroceria == codigo && c.Activo))
                        db.TiposCarroceriaCatalogo.Add(new clsTipoCarroceriaCatalogo { Id = $"{_marca}-{codigo}", CodigoCarroceria = codigo, NombreCarroceria = nombre, Activo = true, Version = 1 });
                return db.SaveChanges();
            });
        }

        public void Dispose() => _fx.WithDb(db => db.TiposCarroceriaCatalogo.Where(c => c.Id.StartsWith(_marca)).ExecuteDelete());
    }

    private (int Origen, int Destino) Municipios() => fx.WithDb(db =>
    {
        var ids = db.Municipios.Where(m => m.Pais == "CO").OrderBy(m => m.Id).Select(m => m.Id).Take(2).ToList();
        return (ids[0], ids[1]);
    });

    private static string Prefijo() => ("T491" + Guid.NewGuid().ToString("N"))[..12];

    private void LimpiarTarifas(string prefijo) => fx.WithDb(db =>
    {
        db.TarifasPlazaHistorico.Where(h => h.TipoVehiculo!.StartsWith(prefijo)).ExecuteDelete();
        return db.TarifasPlaza.Where(t => t.TipoVehiculo!.StartsWith(prefijo)).ExecuteDelete();
    });

    // ---------------------------------------------------------------- la línea

    private async Task<Guid> Capturar(object linea)
    {
        var resp = await fx.Client("Comercial").PostJson("/api/captura-solicitudes", new
        {
            clienteId = fx.AnyClienteId(), tipo = "spot", referencia = clsDatosDePrueba.NuevaReferencia(), lineas = new[] { linea },
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Json()).GetProperty("id").GetGuid();
    }

    private (string? Linea, string? Vehiculo) Guardada(Guid solicitud) => fx.WithDb(db =>
    {
        var l = db.LineasSolicitud.AsNoTracking().Include(x => x.clsConfiguracionVehiculo).Single(x => x.SolicitudId == solicitud);
        return (l.Carroceria, l.clsConfiguracionVehiculo?.Carroceria);
    });

    [Fact]
    public async Task Una_linea_de_Cupo_sin_vehiculo_y_con_carroceria_Furgon_guarda_Furgon_y_el_costeo_la_devuelve()
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var id = await Capturar(new { origen = "Bogotá", destino = "Medellín", carroceria = "Furgón", claseViaje = "cupo", peso = 1000 });
        try
        {
            Assert.Equal(("FURGON", (string?)null), Guardada(id));

            var costeo = await (await fx.Client("AdminTarifas").GetAsync($"/api/solicitudes/{id}")).Json();
            Assert.Equal("FURGON", costeo.GetProperty("lineas")[0].GetProperty("carroceria").GetString());
        }
        finally { _datos.Eliminar(id, inicio); }
    }

    [Fact]
    public async Task Una_linea_de_Contenedor_sin_vehiculo_queda_con_Portacontenedores()
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var id = await Capturar(new { origen = "Cartagena", destino = "Bogotá", claseViaje = "contenedor", claseContenedor = "CNT40.HC", peso = 20000 });
        try
        {
            Assert.Equal(("PORTACONTENEDORES", (string?)null), Guardada(id));

            var costeo = await (await fx.Client("AdminTarifas").GetAsync($"/api/solicitudes/{id}")).Json();
            Assert.Equal("PORTACONTENEDORES", costeo.GetProperty("lineas")[0].GetProperty("carroceria").GetString());
        }
        finally { _datos.Eliminar(id, inicio); }
    }

    [Fact]
    public async Task Una_linea_de_Contenedor_que_llega_con_otra_carroceria_y_con_vehiculo_queda_con_Portacontenedores_en_la_linea_y_en_el_vehiculo()
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var id = await Capturar(new { origen = "Cartagena", destino = "Bogotá", tipoVehiculo = "3S3", carroceria = "Furgón", claseViaje = "contenedor", claseContenedor = "CNT40.HC", peso = 20000 });
        try { Assert.Equal(("PORTACONTENEDORES", "PORTACONTENEDORES"), Guardada(id)); }
        finally { _datos.Eliminar(id, inicio); }
    }

    [Fact]
    public async Task Una_linea_con_vehiculo_y_carroceria_la_guarda_en_la_linea_y_en_el_vehiculo()
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var id = await Capturar(new { origen = "Bogotá", destino = "Medellín", tipoVehiculo = "3S3", carroceria = "Estacas", claseViaje = "cupo", peso = 1000 });
        try
        {
            var (deLaLinea, delVehiculo) = Guardada(id);
            Assert.Equal("ESTACAS", deLaLinea);
            // La carrocería del vehículo no se normaliza (es un campo propio, previo a esta PR): si ya existe una
            // configuración 3S3+Estacas en la base compartida, ResolverVehiculo la reutiliza tal como está guardada
            // (puede traer otra mayúscula/minúscula). Lo que importa es que SÍ quedó con "estacas", no la forma exacta.
            Assert.Equal("estacas", delVehiculo?.Trim().ToLowerInvariant());
        }
        finally { _datos.Eliminar(id, inicio); }
    }

    [Fact]
    public async Task Una_linea_sin_carroceria_no_inventa_ninguna()
    {
        var inicio = DateTimeOffset.UtcNow.AddMinutes(-1);
        var id = await Capturar(new { origen = "Bogotá", destino = "Medellín", claseViaje = "cupo", peso = 1000 });
        try { Assert.Equal(((string?)null, (string?)null), Guardada(id)); }
        finally { _datos.Eliminar(id, inicio); }
    }

    [Fact]
    public async Task Resolver_catalogos_devuelve_la_carroceria_de_cada_linea_tenga_o_no_vehiculo()
    {
        var resp = await fx.Client("Comercial").PostJson("/api/solicitudes/resolver-catalogos", new object[]
        {
            new { origen = "Bogotá", destino = "Medellín", carroceria = "Furgón" },
            new { origen = "Bogotá", destino = "Medellín" },
        });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var lineas = (await resp.Json()).EnumerateArray().ToList();
        Assert.Equal("FURGON", lineas[0].GetProperty("carroceria").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, lineas[1].GetProperty("carroceria").ValueKind);
    }

    // ---------------------------------------------------------------- tarifas de plaza

    private object Tarifa(string tipo, string? carroceria, string clase = CuposYCajas, decimal valor = 1_500_000m)
    {
        var (o, d) = Municipios();
        return new
        {
            lineaNegocio = Linea, claseViaje = clase, origenMunicipioId = o, destinoMunicipioId = d, tipoVehiculo = tipo, carroceria,
            valor, vigencia = "2026-12-31", detallesTarifa = "prueba #491",
        };
    }

    [Fact]
    public async Task Se_crea_y_se_edita_una_tarifa_con_carroceria_y_se_guarda_el_codigo_en_mayusculas()
    {
        using var _ = new CatalogoSembrado(fx);
        var p = Prefijo();
        var admin = Cliente("AdminTarifas");
        try
        {
            var crear = await admin.PostJson("/api/tarifas-plaza", Tarifa(p + "A", "Furgón"));
            Assert.Equal(HttpStatusCode.Created, crear.StatusCode);
            var dto = await crear.Json();
            Assert.Equal("FURGON", dto.GetProperty("carroceria").GetString());

            var editar = await admin.PutJson($"/api/tarifas-plaza/{dto.GetProperty("id").GetGuid()}", Tarifa(p + "A", "estacas"));
            Assert.Equal(HttpStatusCode.OK, editar.StatusCode);
            Assert.Equal("ESTACAS", (await editar.Json()).GetProperty("carroceria").GetString());
        }
        finally { LimpiarTarifas(p); }
    }

    [Fact]
    public async Task Dos_tarifas_que_solo_difieren_en_la_carroceria_conviven_y_una_igual_se_rechaza()
    {
        using var _ = new CatalogoSembrado(fx);
        var p = Prefijo();
        var admin = Cliente("AdminTarifas");
        try
        {
            Assert.Equal(HttpStatusCode.Created, (await admin.PostJson("/api/tarifas-plaza", Tarifa(p, "Furgón"))).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await admin.PostJson("/api/tarifas-plaza", Tarifa(p, "Estacas"))).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await admin.PostJson("/api/tarifas-plaza", Tarifa(p, null))).StatusCode);

            var repetida = await admin.PostJson("/api/tarifas-plaza", Tarifa(p, "FURGON"));
            Assert.Equal((HttpStatusCode.Conflict, "TARIFA_PLAZA_DUPLICADA"), (repetida.StatusCode, await repetida.ErrorCode()));
            var sinCarroceriaRepetida = await admin.PostJson("/api/tarifas-plaza", Tarifa(p, ""));
            Assert.Equal(HttpStatusCode.Conflict, sinCarroceriaRepetida.StatusCode);

            Assert.Equal(3, fx.WithDb(db => db.TarifasPlaza.Count(t => t.TipoVehiculo == p)));
        }
        finally { LimpiarTarifas(p); }
    }

    [Fact]
    public async Task Una_carroceria_fuera_del_catalogo_o_distinta_de_Portacontenedores_en_Contenedor_se_rechaza()
    {
        using var _ = new CatalogoSembrado(fx);
        var p = Prefijo();
        var admin = Cliente("AdminTarifas");
        try
        {
            var inexistente = await admin.PostJson("/api/tarifas-plaza", Tarifa(p, "Camabaja"));
            Assert.Equal(("CARROCERIA_INVALIDA", HttpStatusCode.BadRequest), (await inexistente.ErrorCode(), inexistente.StatusCode));

            var enContenedor = await admin.PostJson("/api/tarifas-plaza", Tarifa(p, "Furgón", clase: "Contenedor"));
            Assert.Equal("CARROCERIA_INVALIDA", await enContenedor.ErrorCode());

            var portacontenedores = await admin.PostJson("/api/tarifas-plaza", Tarifa(p, "Portacontenedores", clase: "Contenedor"));
            Assert.Equal(HttpStatusCode.Created, portacontenedores.StatusCode);
        }
        finally { LimpiarTarifas(p); }
    }

    private static HttpContent Excel(IEnumerable<string[]> filas, bool conCarroceria = true)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Datos");
        var cab = new List<string> { "LINEA DE NEGOCIO", "CLASE DE VIAJE", "ORIGEN", "DESTINO", "TIPO VEHICULO", "VALOR", "VIGENCIA", "DETALLES" };
        if (conCarroceria) cab.Add("CARROCERIA");
        for (var i = 0; i < cab.Count; i++) ws.Cell(1, i + 1).Value = cab[i];
        var r = 2;
        foreach (var f in filas)
        {
            // f: origen, destino, tipo, valor, carroceria
            ws.Cell(r, 1).Value = Linea; ws.Cell(r, 2).Value = CuposYCajas; ws.Cell(r, 3).Value = f[0]; ws.Cell(r, 4).Value = f[1]; ws.Cell(r, 5).Value = f[2];
            ws.Cell(r, 6).Value = decimal.Parse(f[3]); ws.Cell(r, 7).Value = "2026-12-31"; ws.Cell(r, 8).Value = "prueba #491";
            if (conCarroceria) ws.Cell(r, 9).Value = f[4];
            r++;
        }
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        var contenido = new MultipartFormDataContent();
        var parte = new ByteArrayContent(ms.ToArray());
        parte.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        contenido.Add(parte, "archivo", "tarifas.xlsx");
        return contenido;
    }

    [Fact]
    public async Task La_importacion_guarda_la_carroceria_y_una_fila_de_estacas_no_sobrescribe_la_de_furgon()
    {
        using var _ = new CatalogoSembrado(fx);
        var p = Prefijo();
        var admin = Cliente("AdminTarifas");
        var (o, d) = fx.WithDb(db => (db.Municipios.Where(m => m.Pais == "CO").OrderBy(m => m.Id).Select(m => m.Municipio).First(),
                                      db.Municipios.Where(m => m.Pais == "CO").OrderBy(m => m.Id).Select(m => m.Municipio).Skip(1).First()));
        try
        {
            var primera = await (await admin.PostAsync("/api/tarifas-plaza/importar-excel", Excel(
            [
                [o, d, p, "1000000", "Furgón"], [o, d, p, "2000000", "Estacas"], [o, d, p, "3000000", ""],
            ]))).Json();
            Assert.Equal((3, 0), (primera.GetProperty("insertadas").GetInt32(), primera.GetProperty("rechazadas").GetInt32()));

            // Reimportar solo la de estacas con otro valor: actualiza esa y no toca las demás.
            var segunda = await (await admin.PostAsync("/api/tarifas-plaza/importar-excel", Excel([[o, d, p, "2500000", "ESTACAS"]]))).Json();
            Assert.Equal((0, 1), (segunda.GetProperty("insertadas").GetInt32(), segunda.GetProperty("actualizadas").GetInt32()));

            var guardadas = fx.WithDb(db => db.TarifasPlaza.AsNoTracking().Where(t => t.TipoVehiculo == p).ToDictionary(t => t.Carroceria ?? "(ninguna)", t => t.Valor));
            Assert.Equal(1_000_000m, guardadas["FURGON"]);
            Assert.Equal(2_500_000m, guardadas["ESTACAS"]);
            Assert.Equal(3_000_000m, guardadas["(ninguna)"]);
        }
        finally { LimpiarTarifas(p); }
    }

    [Fact]
    public async Task Una_carroceria_invalida_en_una_fila_la_rechaza_con_su_fila_y_un_archivo_sin_la_columna_sigue_funcionando()
    {
        using var _ = new CatalogoSembrado(fx);
        var p = Prefijo();
        var admin = Cliente("AdminTarifas");
        var (o, d) = fx.WithDb(db => (db.Municipios.Where(m => m.Pais == "CO").OrderBy(m => m.Id).Select(m => m.Municipio).First(),
                                      db.Municipios.Where(m => m.Pais == "CO").OrderBy(m => m.Id).Select(m => m.Municipio).Skip(1).First()));
        try
        {
            var mala = await (await admin.PostAsync("/api/tarifas-plaza/importar-excel", Excel([[o, d, p, "1000000", "Camabaja"]]))).Json();
            Assert.Equal(1, mala.GetProperty("rechazadas").GetInt32());
            Assert.Contains("Fila 2", mala.GetProperty("errores")[0].GetString());

            var sinColumna = await (await admin.PostAsync("/api/tarifas-plaza/importar-excel", Excel([[o, d, p, "1000000", ""]], conCarroceria: false))).Json();
            Assert.Equal(1, sinColumna.GetProperty("insertadas").GetInt32());
            Assert.Null(fx.WithDb(db => db.TarifasPlaza.Single(t => t.TipoVehiculo == p).Carroceria));
        }
        finally { LimpiarTarifas(p); }
    }

    [Fact]
    public async Task La_exportacion_trae_la_columna_CARROCERIA_y_se_puede_reimportar_sin_duplicar()
    {
        using var _ = new CatalogoSembrado(fx);
        var p = Prefijo();
        var admin = Cliente("AdminTarifas");
        try
        {
            await admin.PostJson("/api/tarifas-plaza", Tarifa(p, "Furgón"));
            await admin.PostJson("/api/tarifas-plaza", Tarifa(p, "Estacas"));

            var export = await admin.GetAsync("/api/tarifas-plaza/exportar-excel");
            var bytes = await export.Content.ReadAsByteArrayAsync();
            using var wb = new XLWorkbook(new MemoryStream(bytes));
            var ws = wb.Worksheets.First();
            var columnas = ws.Row(1).CellsUsed().Select(c => c.GetString()).ToList();
            var cCarroceria = columnas.IndexOf("CARROCERIA") + 1;
            var cTipo = columnas.IndexOf("TIPO VEHICULO") + 1;
            Assert.True(cCarroceria > 0);
            var mias = ws.RowsUsed().Skip(1).Where(r => r.Cell(cTipo).GetString() == p).Select(r => r.Cell(cCarroceria).GetString()).Order().ToList();
            Assert.Equal(new[] { "ESTACAS", "FURGON" }, mias);

            // Solo las mías, para no tocar nada más al reimportar.
            foreach (var fila in ws.RowsUsed().Skip(1).Where(r => r.Cell(cTipo).GetString() != p).Reverse().ToList()) fila.Delete();
            using var ms = new MemoryStream();
            wb.SaveAs(ms);
            var contenido = new MultipartFormDataContent();
            contenido.Add(new ByteArrayContent(ms.ToArray()), "archivo", "tarifas.xlsx");
            var reimportada = await (await admin.PostAsync("/api/tarifas-plaza/importar-excel", contenido)).Json();

            Assert.Equal((0, 2, 0), (reimportada.GetProperty("insertadas").GetInt32(), reimportada.GetProperty("actualizadas").GetInt32(), reimportada.GetProperty("rechazadas").GetInt32()));
            Assert.Equal(2, fx.WithDb(db => db.TarifasPlaza.Count(t => t.TipoVehiculo == p)));
        }
        finally { LimpiarTarifas(p); }
    }
}
