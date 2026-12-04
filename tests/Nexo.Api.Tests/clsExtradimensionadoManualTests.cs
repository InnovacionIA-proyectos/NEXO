using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexo.Api.Tests.Infra;
using Nexo.Application.CasosDeUso.Costeo.Interfaces;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Costeo.Reglas;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;

namespace Nexo.Api.Tests;

/// <summary>
/// Una línea de clase de viaje Extradimensionado nunca se costea sola: la propuesta sale con el motivo de pendiente (aunque haya valor recomendado) y por eso
/// la línea queda por costear al capturar y la solicitud no pasa a Autocosteada. Las demás clases de viaje siguen igual.
/// </summary>
[Collection("api")]
public class clsExtradimensionadoManualTests(clsApiFixture fx) : IDisposable
{
    private const string Detalle = "T-extradimensionado-manual";
    private readonly List<Guid> _solicitudes = [];

    public void Dispose()
    {
        Guid[] ids;
        lock (_solicitudes) ids = [.. _solicitudes];
        try
        {
            fx.WithDb(db =>
            {
                db.TarifasPlaza.Where(t => t.LineaNegocio == Detalle).ExecuteDelete();
                db.Cotizaciones.Where(c => ids.Contains(c.SolicitudId)).ExecuteDelete();
                db.LineasSolicitud.Where(l => ids.Contains(l.SolicitudId)).ExecuteDelete();
                db.Solicitudes.Where(s => ids.Contains(s.Id)).ExecuteDelete();
                db.Rutas.Where(r => r.Origen.Contains("(test532-") && !db.LineasSolicitud.Any(l => l.RutaId == r.Id)).ExecuteDelete();
                return 0;
            });
        }
        catch (Microsoft.Data.SqlClient.SqlException) { }
    }

    /// <summary>Una tarifa propia Buenaventura→Pereira 2S2 de la banda de 10.000 kg, vigente: es el valor que la Biblioteca recomienda para la línea.</summary>
    private void TarifaPropiaVigente() => fx.WithDb(db =>
    {
        var banda = db.RangosPeso.First(r => r.PesoMinimo <= 10_000 && (r.PesoMaximo == null || 10_000 <= r.PesoMaximo)).Id;
        db.TarifasPlaza.Add(new Nexo.Domain.Costeo.Entidades.clsTarifaPlaza
        {
            LineaNegocio = Detalle, ClaseViaje = "Contenedor", OrigenMunicipioId = 1012, DestinoMunicipioId = 832,
            ClaseContenedor = "CNT40.HC", PesoId = banda, TipoVehiculo = "2S2", Valor = 3_300_000m,
            Vigencia = Nexo.Domain.Common.clsFechaColombia.Hoy(DateTimeOffset.UtcNow).AddDays(30), DetallesTarifa = Detalle,
        });
        return db.SaveChanges();
    });

    private Guid LineaConTarifa(ClaseViaje? claseViaje) => fx.WithDb(db =>
    {
        var solicitud = new clsSolicitud
        {
            ClienteId = db.Clientes.First().Id, Tipo = TipoSolicitud.Spot, Estado = EstadoSolicitud.Pendiente, CreadoPor = db.Usuarios.First().Id,
            CondicionesServicio = "{\"tiemposLogisticos\":{\"horasCargue\":4,\"horasDescargue\":4}}",
        };
        var sufijo = Guid.NewGuid().ToString("N")[..8];
        var ruta = new clsRuta
        {
            Origen = $"Buenaventura (test532-{sufijo})", Destino = $"Pereira (test532-{sufijo})", OrigenMunicipioId = 1012, DestinoMunicipioId = 832,
        };
        var vehiculo = new clsConfiguracionVehiculo { TipoVehiculo = "2S2" };
        var linea = new clsLineaSolicitud
        {
            SolicitudId = solicitud.Id, clsRuta = ruta, RutaId = ruta.Id, clsConfiguracionVehiculo = vehiculo, ConfigVehiculoId = vehiculo.Id,
            Peso = 10000, ClaseViaje = claseViaje,
        };
        solicitud.Lineas.Add(linea);
        db.Rutas.Add(ruta);
        db.ConfiguracionesVehiculo.Add(vehiculo);
        db.Solicitudes.Add(solicitud);
        db.SaveChanges();
        lock (_solicitudes) _solicitudes.Add(solicitud.Id);
        return linea.Id;
    });

    [Fact]
    public async Task Una_linea_de_Extradimensionado_con_tarifa_en_la_Biblioteca_sale_pendiente_con_el_valor_recomendado_a_la_vista()
    {
        TarifaPropiaVigente();
        var extradimensionada = LineaConTarifa(ClaseViaje.Extradimensionado);
        var comun = LineaConTarifa(null);

        using var scope = fx.Factory.Services.CreateScope();
        var propuestas = scope.ServiceProvider.GetRequiredService<IPropuestaDeLineaPort>();
        var decision = await propuestas.ProponerParaLineaAsync(extradimensionada);
        var control = await propuestas.ProponerParaLineaAsync(comun);

        Assert.NotNull(decision.Resultado.Valor);
        Assert.Equal(clsReglaDeCosteo.MotivoExtradimensionado, decision.MotivoPendiente);
        Assert.False(decision.Autocosteable);
        // Las demás líneas se costean igual que antes: con valor y sin motivo, se guardan solas.
        Assert.NotNull(control.Resultado.Valor);
        Assert.Null(control.MotivoPendiente);
        Assert.True(control.Autocosteable);
    }

    [Fact]
    public async Task Capturar_solo_lineas_de_Extradimensionado_las_deja_por_costear_con_su_motivo_y_la_solicitud_sin_autocostear()
    {
        TarifaPropiaVigente();
        var resp = await fx.Client().PostJson("/api/captura-solicitudes", new
        {
            clienteId = fx.AnyClienteId(),
            tipo = "spot",
            lineas = new[]
            {
                new { origen = "Buenaventura", destino = "Pereira", origenMunicipioId = 1012, destinoMunicipioId = 832, tipoVehiculo = "2S2", peso = 10000, claseViaje = "extradimensionado" },
                new { origen = "Buenaventura", destino = "Pereira", origenMunicipioId = 1012, destinoMunicipioId = 832, tipoVehiculo = "2S2", peso = 9000, claseViaje = "extradimensionado" },
            },
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var id = (await resp.Json()).GetProperty("id").GetGuid();
        lock (_solicitudes) _solicitudes.Add(id);

        var (estado, lineas) = fx.WithDb(db => (
            db.Solicitudes.AsNoTracking().Single(s => s.Id == id).Estado,
            db.LineasSolicitud.AsNoTracking().Where(l => l.SolicitudId == id).Select(l => new { l.EstadoLinea, l.MotivoPendiente }).ToList()));

        Assert.Equal(EstadoSolicitud.Pendiente, estado);
        Assert.Equal(2, lineas.Count);
        Assert.All(lineas, l =>
        {
            Assert.Equal(EstadoLinea.PorCostear, l.EstadoLinea);
            Assert.Equal(clsReglaDeCosteo.MotivoExtradimensionado, l.MotivoPendiente);
        });
    }
}
