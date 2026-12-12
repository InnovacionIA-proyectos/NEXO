using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nexo.Api.Tests.Infra;
using Nexo.Domain.BibliotecaTarifas.Entidades;
using Nexo.Domain.Catalogos.Entidades;
using Nexo.Domain.Enums;
using Nexo.Domain.Solicitudes.Entidades;

namespace Nexo.Api.Tests;

/// <summary>
/// <c>GET /api/solicitudes/{id}</c> trae las tarifas históricas de todas las líneas en una sola consulta por lote: cada línea recibe las 5 más
/// recientes de SU ruta con SU tipología (o sin tipología), de la más nueva a la más vieja, igual que cuando se consultaba línea por línea.
/// </summary>
[Collection("api")]
public class clsMesaHistoricasPorLoteTests(clsApiFixture fx)
{
    private readonly List<Guid> _rutas = [];
    private readonly List<Guid> _solicitudes = [];

    private static string Marca() => $"T541{Guid.NewGuid():N}"[..12].ToUpperInvariant();

    private void Limpiar()
    {
        try
        {
            fx.WithDb(db =>
            {
                db.TarifasHistoricas.Where(h => h.RutaId != null && _rutas.Contains(h.RutaId.Value)).ExecuteDelete();
                db.LineasSolicitud.Where(l => _solicitudes.Contains(l.SolicitudId)).ExecuteDelete();
                db.Solicitudes.Where(s => _solicitudes.Contains(s.Id)).ExecuteDelete();
                db.Rutas.Where(r => _rutas.Contains(r.Id)).ExecuteDelete();
                return 0;
            });
        }
        catch (Microsoft.Data.SqlClient.SqlException) { }
    }

    private static clsTarifaHistorica Historica(Guid rutaId, decimal valor, int diasAtras, TipologiaCarga? tipologia) => new()
    {
        RutaId = rutaId, Valor = valor, Tipologia = tipologia, Fecha = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-diasAtras),
    };

    [Fact]
    public async Task Cada_linea_recibe_las_5_mas_recientes_de_su_ruta_y_tipologia_y_las_de_otras_rutas_no_se_mezclan()
    {
        var marca = Marca();
        try
        {
            var (solicitudId, rutaA, rutaB, rutaSin) = fx.WithDb(db =>
            {
                var a = new clsRuta { Origen = $"{marca} A", Destino = $"{marca} X" };
                var b = new clsRuta { Origen = $"{marca} B", Destino = $"{marca} X" };
                var sin = new clsRuta { Origen = $"{marca} C", Destino = $"{marca} X" };
                db.Rutas.AddRange(a, b, sin);
                // Ruta A: 7 con tipología Contenedor (valores 100..106, de la más reciente a la más vieja) y 2 sin tipología (200, 201) y 3 de otra tipología.
                for (var i = 0; i < 7; i++) db.TarifasHistoricas.Add(Historica(a.Id, 100 + i, 10 + i * 2, TipologiaCarga.Contenedor));
                db.TarifasHistoricas.Add(Historica(a.Id, 200, 1, null));
                db.TarifasHistoricas.Add(Historica(a.Id, 201, 30, null));
                for (var i = 0; i < 3; i++) db.TarifasHistoricas.Add(Historica(a.Id, 300 + i, 2 + i, TipologiaCarga.GranelSolido));
                db.TarifasHistoricas.Add(Historica(b.Id, 400, 5, TipologiaCarga.Contenedor));

                var solicitud = new clsSolicitud
                {
                    ClienteId = db.Clientes.First().Id, Tipo = TipoSolicitud.Licitacion, Estado = EstadoSolicitud.Pendiente, CreadoPor = db.Usuarios.First().Id,
                };
                solicitud.Lineas.Add(new clsLineaSolicitud { SolicitudId = solicitud.Id, RutaId = a.Id, Tipologia = TipologiaCarga.Contenedor, NumeroLinea = 1, Peso = 1000 });
                solicitud.Lineas.Add(new clsLineaSolicitud { SolicitudId = solicitud.Id, RutaId = a.Id, Tipologia = null, NumeroLinea = 2, Peso = 1000 });
                solicitud.Lineas.Add(new clsLineaSolicitud { SolicitudId = solicitud.Id, RutaId = b.Id, Tipologia = TipologiaCarga.Contenedor, NumeroLinea = 3, Peso = 1000 });
                solicitud.Lineas.Add(new clsLineaSolicitud { SolicitudId = solicitud.Id, RutaId = sin.Id, Tipologia = TipologiaCarga.Contenedor, NumeroLinea = 4, Peso = 1000 });
                db.Solicitudes.Add(solicitud);
                db.SaveChanges();
                return (solicitud.Id, a.Id, b.Id, sin.Id);
            });
            _solicitudes.Add(solicitudId);
            _rutas.AddRange([rutaA, rutaB, rutaSin]);

            var resp = await fx.Client().GetAsync($"/api/solicitudes/{solicitudId}");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            var lineas = (await resp.Json()).GetProperty("lineas");

            static decimal[] Valores(JsonElement linea) => linea.GetProperty("historicas").EnumerateArray().Select(h => h.GetProperty("valor").GetDecimal()).ToArray();

            // Línea 1 (Contenedor): 5 de las 9 que cumplen (7 de Contenedor + 2 sin tipología), la más reciente primero: 200 (1 día), 100 (10), 101 (12), 102 (14), 103 (16).
            Assert.Equal(new[] { 200m, 100m, 101m, 102m, 103m }, Valores(lineas[0]));
            // Línea 2 (sin tipología): solo las que no tienen tipología.
            Assert.Equal(new[] { 200m, 201m }, Valores(lineas[1]));
            // Otra ruta con la misma tipología: solo la suya.
            Assert.Equal(new[] { 400m }, Valores(lineas[2]));
            // Sin históricas: lista vacía, no ausente.
            Assert.Empty(Valores(lineas[3]));
        }
        finally { Limpiar(); }
    }
}
