using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Application.Common.Dtos;
using Nexo.Application.Common.Ports;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Cotizaciones.Entidades;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;

namespace Nexo.Api.Tests;

/// <summary>
/// El estado «Autocosteada» contra la API y la base reales: la solicitud sigue a sus líneas (todas con flete automático = Autocosteada) al capturar y
/// cada vez que cambian sus líneas, y abrir la Mesa no la mueve.
/// </summary>
[Collection("api")]
public class clsEstadoAutocosteadaTests(clsApiFixture fx) : IDisposable
{
    private readonly List<Guid> _solicitudes = [];

    /// <summary>La Biblioteca de mentira: todas las líneas con valor propuesto, salvo la última si <paramref name="ultimaSinValor"/>.</summary>
    private sealed class PropuestaDeMentira(clsApiFixture fx, bool ultimaSinValor) : IPropuestaTarifaPort
    {
        public Task<clsPropuestaSolicitudDto> ProponerAsync(Guid solicitudId, CancellationToken ct = default)
        {
            var ids = fx.WithDb(db => db.LineasSolicitud.Where(l => l.SolicitudId == solicitudId).OrderBy(l => l.NumeroLinea).Select(l => l.Id).ToList());
            IReadOnlyList<clsPropuestaLineaDto> lineas = ids
                .Select((id, i) => new clsPropuestaLineaDto(id, null, null, null, null, null, null,
                    ultimaSinValor && i == ids.Count - 1 ? null : 1_000_000m, "plaza", "prueba"))
                .ToList();
            return Task.FromResult(new clsPropuestaSolicitudDto(solicitudId, lineas, []));
        }

        public Task<clsCandidatoTarifaDto?> EstimarAprovisionamientoAsync(string ciudadLevante, string origen, string? configuracion, CancellationToken ct = default, string? carroceria = null) =>
            Task.FromResult<clsCandidatoTarifaDto?>(null);

        public Task<clsPisoSicetacVigenteDto?> PisoSicetacVigenteAsync(string origen, string destino, string? vehiculo, TipologiaCarga? tipologia, string? carroceria, CancellationToken ct = default, string? origenDane = null, string? destinoDane = null) =>
            Task.FromResult<clsPisoSicetacVigenteDto?>(null);

        public Task<string?> MotivoSicetacNoUsadoAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private HttpClient ClienteConBiblioteca(bool ultimaSinValor)
    {
        var fabrica = fx.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IPropuestaTarifaPort>();
            s.AddSingleton<IPropuestaTarifaPort>(new PropuestaDeMentira(fx, ultimaSinValor));
        }));
        var c = fabrica.CreateClient();
        c.DefaultRequestHeaders.Add(clsTestAuthHandler.RoleHeader, "Admin");
        return c;
    }

    private EstadoSolicitud EstadoDe(Guid id) => fx.WithDb(db => db.Solicitudes.AsNoTracking().Single(s => s.Id == id).Estado);

    private Guid Capturar(bool ultimaSinValor)
    {
        var resp = ClienteConBiblioteca(ultimaSinValor).PostJson("/api/captura-solicitudes", new
        {
            clienteId = fx.AnyClienteId(),
            tipo = "spot",
            lineas = new[]
            {
                new { origen = "Medellín", destino = "Bogotá", peso = 10000 },
                new { origen = "Cali", destino = "Bogotá", peso = 8000 },
            },
        }).GetAwaiter().GetResult();
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var id = resp.Json().GetAwaiter().GetResult().GetProperty("id").GetGuid();
        _solicitudes.Add(id);
        return id;
    }

    /// <summary>Una solicitud con un borrador de cotización y una línea por cada elemento: su estado y si ya tiene flete en la cotización.</summary>
    private (Guid Solicitud, Guid Cotizacion, Guid[] Lineas) Sembrar(EstadoSolicitud estado, params (EstadoLinea Estado, bool ConFlete)[] lineas) => fx.WithDb(db =>
    {
        var s = new clsSolicitud
        {
            ClienteId = db.Clientes.First().Id, Tipo = TipoSolicitud.Spot, Estado = estado, CreadoPor = db.Usuarios.First().Id,
            AutocosteadaAt = estado == EstadoSolicitud.Autocosteada ? DateTimeOffset.UtcNow.AddMinutes(-5) : null,
        };
        var c = new clsCotizacion { SolicitudId = s.Id, Estado = EstadoCotizacion.Borrador, EsAutoCosteo = true };
        var sufijo = Guid.NewGuid().ToString("N")[..8];
        for (var i = 0; i < lineas.Length; i++)
        {
            var ruta = new clsRuta { Origen = $"Cali (test465-{sufijo}-{i})", Destino = $"Bogotá (test465-{sufijo}-{i})" };
            db.Rutas.Add(ruta);
            var l = new clsLineaSolicitud { SolicitudId = s.Id, clsRuta = ruta, RutaId = ruta.Id, Peso = 1000 + i, NumeroLinea = i + 1, EstadoLinea = lineas[i].Estado };
            s.Lineas.Add(l);
            if (lineas[i].ConFlete) c.Lineas.Add(new clsCotizacionLinea { LineaSolicitudId = l.Id, ValorFlete = 1_000_000m, Fuente = FuenteFlete.Tarifario });
        }
        s.Cotizaciones.Add(c);
        db.Solicitudes.Add(s);
        db.SaveChanges();
        lock (_solicitudes) _solicitudes.Add(s.Id);
        return (s.Id, c.Id, s.Lineas.OrderBy(l => l.NumeroLinea).Select(l => l.Id).ToArray());
    });

    public void Dispose()
    {
        Guid[] ids;
        lock (_solicitudes) ids = [.. _solicitudes];
        try
        {
            fx.WithDb(db =>
            {
                db.AuditLogs.Where(a => a.EntidadId != null && db.Cotizaciones.Any(c => c.Id == a.EntidadId && ids.Contains(c.SolicitudId))).ExecuteDelete();
                db.Cotizaciones.Where(c => ids.Contains(c.SolicitudId)).ExecuteDelete();
                db.LineasSolicitud.Where(l => ids.Contains(l.SolicitudId)).ExecuteDelete();
                db.Solicitudes.Where(s => ids.Contains(s.Id)).ExecuteDelete();
                db.Rutas.Where(r => r.Origen.Contains("(test465-") && !db.LineasSolicitud.Any(l => l.RutaId == r.Id)).ExecuteDelete();
                return 0;
            });
        }
        catch (Microsoft.Data.SqlClient.SqlException) { }
    }

    // ---- captura

    [Fact]
    public async Task Capturar_con_todas_las_lineas_autocosteadas_deja_la_solicitud_Autocosteada_y_abrir_la_Mesa_no_la_mueve()
    {
        var id = Capturar(ultimaSinValor: false);

        Assert.Equal(EstadoSolicitud.Autocosteada, EstadoDe(id));
        Assert.NotNull(AutocosteadaAt(id));

        var mesa = await ClienteConBiblioteca(false).GetAsync($"/api/solicitudes/{id}");
        Assert.Equal(HttpStatusCode.OK, mesa.StatusCode);
        Assert.Equal("Autocosteada", (await mesa.Json()).GetProperty("solicitud").GetProperty("estado").GetString());
        Assert.Equal(EstadoSolicitud.Autocosteada, EstadoDe(id));
    }

    [Fact]
    public async Task Capturar_con_todas_las_lineas_autocosteadas_ya_cuenta_en_el_tiempo_de_costeo_del_Tablero()
    {
        var antes = DateTimeOffset.UtcNow.AddMinutes(-1);
        var id = Capturar(ultimaSinValor: false);

        var url = $"/api/metricas/kpis-piloto?desde={Uri.EscapeDataString(antes.ToString("o"))}";
        var resp = await fx.Client("LiderProceso").GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var kpis = await resp.Json();

        Assert.True(kpis.GetProperty("pliegosResueltos").GetInt32() >= 1);
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, kpis.GetProperty("tiempoPromedioResolucionMinutos").ValueKind);
        Assert.True(AutocosteadaAt(id) >= antes);
    }

    [Fact]
    public async Task Una_captura_de_mas_de_10_lineas_deja_su_momento_de_costeo_automatico_cuando_termina_en_segundo_plano()
    {
        var resp = await ClienteConBiblioteca(ultimaSinValor: false).PostJson("/api/captura-solicitudes", new
        {
            clienteId = fx.AnyClienteId(),
            tipo = "spot",
            lineas = Enumerable.Range(1, 11).Select(i => new { origen = "Medellín", destino = "Bogotá", peso = 1000 + i }).ToArray(),
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var json = await resp.Json();
        var id = json.GetProperty("id").GetGuid();
        _solicitudes.Add(id);
        Assert.True(json.GetProperty("costeoEnProceso").GetBoolean());

        var limite = DateTime.UtcNow.AddSeconds(30);
        while (AutocosteadaAt(id) is null && DateTime.UtcNow < limite) await Task.Delay(250);

        Assert.Equal(EstadoSolicitud.Autocosteada, EstadoDe(id));
        Assert.NotNull(AutocosteadaAt(id));
    }

    [Fact]
    public async Task Capturar_con_una_linea_sin_valor_deja_la_solicitud_Pendiente_y_al_abrir_la_Mesa_pasa_a_EnCosteo()
    {
        var id = Capturar(ultimaSinValor: true);
        Assert.Equal(EstadoSolicitud.Pendiente, EstadoDe(id));

        var mesa = await ClienteConBiblioteca(true).GetAsync($"/api/solicitudes/{id}");

        Assert.Equal(HttpStatusCode.OK, mesa.StatusCode);
        Assert.Equal(EstadoSolicitud.EnCosteo, EstadoDe(id));
    }

    // ---- el estado sigue a las líneas

    private async Task Recalcular(Guid id)
    {
        using var scope = fx.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IEstadoDeSolicitudPort>().RecalcularAsync(id, CancellationToken.None);
    }

    private void PonerLinea(Guid linea, EstadoLinea estado) =>
        fx.WithDb(db => db.LineasSolicitud.Where(l => l.Id == linea).ExecuteUpdate(l => l.SetProperty(x => x.EstadoLinea, estado)));

    private DateTimeOffset? AutocosteadaAt(Guid id) => fx.WithDb(db => db.Solicitudes.AsNoTracking().Single(s => s.Id == id).AutocosteadaAt);

    [Fact]
    public async Task El_estado_sigue_a_las_lineas_en_los_dos_sentidos_y_guarda_cuando_quedo_Autocosteada()
    {
        var (id, _, lineas) = Sembrar(EstadoSolicitud.Pendiente, (EstadoLinea.AutoResuelta, true), (EstadoLinea.AutoResuelta, true));

        await Recalcular(id);
        Assert.Equal(EstadoSolicitud.Autocosteada, EstadoDe(id));
        var primera = AutocosteadaAt(id);
        Assert.NotNull(primera);

        PonerLinea(lineas[1], EstadoLinea.PorCostear);
        await Recalcular(id);
        Assert.Equal(EstadoSolicitud.EnCosteo, EstadoDe(id));

        // Vuelve a costearse sola: vuelve a Autocosteada y la fecha se actualiza.
        await Task.Delay(20);
        PonerLinea(lineas[1], EstadoLinea.AutoResuelta);
        await Recalcular(id);
        Assert.Equal(EstadoSolicitud.Autocosteada, EstadoDe(id));
        Assert.True(AutocosteadaAt(id) > primera);
    }

    [Theory]
    [InlineData(EstadoLinea.Revisada)]
    [InlineData(EstadoLinea.Rechazada)]
    [InlineData(EstadoLinea.PorCostear)]
    public async Task Una_linea_que_no_es_automatica_saca_a_la_solicitud_de_Autocosteada(EstadoLinea estado)
    {
        var (id, _, lineas) = Sembrar(EstadoSolicitud.Autocosteada, (EstadoLinea.AutoResuelta, true), (EstadoLinea.AutoResuelta, true));
        PonerLinea(lineas[0], estado);

        await Recalcular(id);

        Assert.Equal(EstadoSolicitud.EnCosteo, EstadoDe(id));
    }

    [Theory]
    [InlineData(EstadoSolicitud.Entregada)]
    [InlineData(EstadoSolicitud.Descartada)]
    public async Task Una_solicitud_Entregada_o_Descartada_nunca_se_toca(EstadoSolicitud estado)
    {
        var (id, _, _) = Sembrar(estado, (EstadoLinea.AutoResuelta, true));

        await Recalcular(id);

        Assert.Equal(estado, EstadoDe(id));
        Assert.Null(AutocosteadaAt(id));
    }

    [Fact]
    public async Task Pendiente_con_lineas_sin_costear_y_una_solicitud_sin_lineas_no_cambian()
    {
        var conPendiente = Sembrar(EstadoSolicitud.Pendiente, (EstadoLinea.AutoResuelta, true), (EstadoLinea.PorCostear, false));
        var sinLineas = Sembrar(EstadoSolicitud.EnCosteo);

        await Recalcular(conPendiente.Solicitud);
        await Recalcular(sinLineas.Solicitud);

        Assert.Equal(EstadoSolicitud.Pendiente, EstadoDe(conPendiente.Solicitud));
        Assert.Equal(EstadoSolicitud.EnCosteo, EstadoDe(sinLineas.Solicitud));
    }

    // ---- lo que hace el administrador

    [Fact]
    public async Task Abrir_la_Mesa_no_cambia_una_Autocosteada()
    {
        var (id, _, _) = Sembrar(EstadoSolicitud.Autocosteada, (EstadoLinea.AutoResuelta, true));

        var resp = await fx.Client("AdminTarifas").GetAsync($"/api/solicitudes/{id}");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoSolicitud.Autocosteada, EstadoDe(id));
    }

    [Fact]
    public async Task Poner_un_flete_a_mano_en_una_linea_de_una_Autocosteada_la_pasa_a_EnCosteo()
    {
        var (id, cot, lineas) = Sembrar(EstadoSolicitud.Autocosteada, (EstadoLinea.AutoResuelta, true), (EstadoLinea.PorCostear, false));

        var resp = await fx.Client("AdminTarifas").PostJson($"/api/cotizaciones/{cot}/lineas",
            new { lineaSolicitudId = lineas[1], valorFlete = 500_000, fuente = "manual" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoSolicitud.EnCosteo, EstadoDe(id));
    }

    [Fact]
    public async Task Editar_a_mano_el_flete_automatico_deja_la_linea_Revisada_y_la_solicitud_en_EnCosteo()
    {
        var (id, cot, lineas) = Sembrar(EstadoSolicitud.Autocosteada, (EstadoLinea.AutoResuelta, true));

        var resp = await fx.Client("AdminTarifas").PutJson($"/api/cotizaciones/{cot}/lineas/{lineas[0]}",
            new { valorFlete = 1_200_000, confirmarSinPiso = true });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoLinea.Revisada, fx.WithDb(db => db.LineasSolicitud.AsNoTracking().Single(l => l.Id == lineas[0]).EstadoLinea));
        Assert.Equal(EstadoSolicitud.EnCosteo, EstadoDe(id));
    }

    [Fact]
    public async Task Rechazar_una_linea_pasa_la_Autocosteada_a_EnCosteo_y_deshacer_el_rechazo_la_deja_ahi()
    {
        var (id, cot, lineas) = Sembrar(EstadoSolicitud.Autocosteada, (EstadoLinea.AutoResuelta, true), (EstadoLinea.PorCostear, false));
        var admin = fx.Client("AdminTarifas");

        var rechazo = await admin.PostJson($"/api/cotizaciones/{cot}/lineas/{lineas[1]}/rechazo", new { motivo = "No se puede costear" });
        Assert.Equal(HttpStatusCode.OK, rechazo.StatusCode);
        Assert.Equal(EstadoSolicitud.EnCosteo, EstadoDe(id));

        var deshacer = await admin.DeleteAsync($"/api/cotizaciones/{cot}/lineas/{lineas[1]}/rechazo");
        Assert.Equal(HttpStatusCode.OK, deshacer.StatusCode);
        Assert.Equal(EstadoSolicitud.EnCosteo, EstadoDe(id));
    }

    [Fact]
    public async Task Una_Autocosteada_se_puede_descartar()
    {
        var (id, _, _) = Sembrar(EstadoSolicitud.Autocosteada, (EstadoLinea.AutoResuelta, true));

        var resp = await fx.Client("Admin").PostJson($"/api/solicitudes/{id}/rechazar", new { motivo = "precio" });

        Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);
        Assert.Equal(EstadoSolicitud.Descartada, EstadoDe(id));
    }
}
