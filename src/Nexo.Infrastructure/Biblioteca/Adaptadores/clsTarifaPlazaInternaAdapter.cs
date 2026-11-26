using System.Globalization;
using System.Text;
using Nexo.Application.CasosDeUso.Biblioteca.Interfaces;
using Nexo.Application.CasosDeUso.Costeo.Interfaces;
using Nexo.Application.Common.Dtos;
using Nexo.Domain.Common;
using Nexo.Domain.Costeo.Entidades;
using Nexo.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Nexo.Infrastructure.Biblioteca.Adaptadores;

/// <summary>
/// Implementa los puertos de plaza interna e histórico contra <c>tbl_tarifas_plaza</c>/<c>tbl_tarifas_plaza_historico</c>, con una fila unificada de 8 dimensiones (la última, la carrocería, es opcional).
/// En el histórico la dedup es por TarifaPlazaId y la ventana por ReemplazadoAt.
/// </summary>
public sealed class clsTarifaPlazaInternaAdapter(clsNexoDbContext db, TimeProvider clock, IMemoryCache cache, IMapeoVehiculoTarifarioPort mapeo)
    : ITarifaPlazaInternaPort, IHistoricoPlazaInternoPort
{
    private const int VentanaMesesHistorico = 3;

    internal sealed record clsFila(
        Guid? TarifaPlazaId, decimal Valor, string DetallesTarifa,
        string LineaNegocio, string ClaseViaje, string? ClaseContenedor, int? PesoId, string? TipoVehiculo, DateOnly? Vigencia = null, string? Carroceria = null);

    public async Task<clsResultadoPlazaInterna> BuscarAsync(clsConsultaTarifaPlazaInterna consulta, CancellationToken ct = default)
    {
        var (origenIds, destinoIds) = await ResolverMunicipiosAsync(consulta, ct);
        if (origenIds.Count == 0 || destinoIds.Count == 0) return new clsResultadoPlazaInterna(null, null);

        // La vigencia es la fecha HASTA la que vale la tarifa (el día del vencimiento todavía cuenta), en hora de Colombia.
        var hoy = clsFechaColombia.Hoy(clock.GetUtcNow());
        var todas = await db.TarifasPlaza.AsNoTracking()
            .Where(t => origenIds.Contains(t.OrigenMunicipioId) && destinoIds.Contains(t.DestinoMunicipioId))
            .Select(t => new clsFila(null, t.Valor, t.DetallesTarifa, t.LineaNegocio, t.ClaseViaje, t.ClaseContenedor, t.PesoId, t.TipoVehiculo, t.Vigencia, t.Carroceria))
            .ToListAsync(ct);
        var vigentes = todas.Where(f => f.Vigencia >= hoy).ToList();

        var pesoId = await PesoIdAsync(consulta.Peso, ct);
        var top = await SeleccionarAsync(vigentes, consulta, pesoId, ct);
        if (top is not null) return new clsResultadoPlazaInterna(Candidato(top.Value, vigentes.Count, hoy), null);

        // Sin vigente, la vencida queda como referencia (igual que con SAP).
        var vencidas = todas.Where(f => f.Vigencia < hoy).ToList();
        var referencia = await SeleccionarAsync(vencidas, consulta, pesoId, ct);
        return new clsResultadoPlazaInterna(null, referencia is null ? null : Candidato(referencia.Value, vencidas.Count, hoy));
    }

    private static clsCandidatoTarifaDto Candidato((clsFila Fila, decimal Valor, string Criterio, bool VehiculoRelajado) top, int coincidencias, DateOnly hoy)
    {
        var vigencia = top.Fila.Vigencia;
        var texto = vigencia is null ? string.Empty
            : $"{(vigencia < hoy ? "venció el" : "vigente hasta")} {vigencia:yyyy-MM-dd}";
        return new clsCandidatoTarifaDto(
            "plaza", top.Valor,
            texto + (top.Fila.DetallesTarifa is { Length: > 0 } ? (texto.Length > 0 ? " · " : "") + top.Fila.DetallesTarifa : ""),
            $"tbl_tarifas_plaza (propia) · {top.Criterio}", coincidencias,
            Advertencia: top.VehiculoRelajado ? AdvertenciaVehiculo : null, TablaOrigen: "NEXO",
            VehiculoRelajado: top.VehiculoRelajado);
    }

    Task<clsCandidatoTarifaDto?> IHistoricoPlazaInternoPort.BuscarAsync(clsConsultaTarifaPlazaInterna consulta, CancellationToken ct) =>
        BuscarHistoricoAsync(consulta, ct);

    private async Task<clsCandidatoTarifaDto?> BuscarHistoricoAsync(clsConsultaTarifaPlazaInterna consulta, CancellationToken ct)
    {
        var (origenIds, destinoIds) = await ResolverMunicipiosAsync(consulta, ct);
        if (origenIds.Count == 0 || destinoIds.Count == 0) return null;

        var hoy = clock.GetUtcNow();
        var desde = hoy.AddMonths(-VentanaMesesHistorico);

        // Dedup al último reemplazo por TarifaPlazaId antes de aplicar el nivel de matching (una tarifa pudo archivarse varias veces; solo la más reciente compite).
        // Se materializa antes del GroupBy/First: EF Core no traduce ese GroupBy encadenado con otra proyección (KeyNotFoundException "EmptyProjectionMember"); la tabla es chica.
        var enVentana = await db.TarifasPlazaHistorico.AsNoTracking()
            .Where(t => origenIds.Contains(t.OrigenMunicipioId) && destinoIds.Contains(t.DestinoMunicipioId) && t.ReemplazadoAt >= desde)
            .ToListAsync(ct);
        var ultimos = enVentana
            .GroupBy(t => t.TarifaPlazaId)
            .Select(g => g.OrderByDescending(x => x.ReemplazadoAt).First())
            .Select(t => new clsFila(t.TarifaPlazaId, t.Valor, t.DetallesTarifa, t.LineaNegocio, t.ClaseViaje, t.ClaseContenedor, t.PesoId, t.TipoVehiculo, null, t.Carroceria))
            .ToList();

        var pesoId = await PesoIdAsync(consulta.Peso, ct);
        var top = await SeleccionarAsync(ultimos, consulta, pesoId, ct);
        if (top is null) return null;

        return new clsCandidatoTarifaDto(
            "historico_sap", top.Value.Valor,
            $"últimos {VentanaMesesHistorico} meses" + (top.Value.Fila.DetallesTarifa is { Length: > 0 } ? $" · {top.Value.Fila.DetallesTarifa}" : ""),
            $"tbl_tarifas_plaza_historico (propia) · {top.Value.Criterio} · último registro por tarifa", ultimos.Count,
            Advertencia: top.Value.VehiculoRelajado ? AdvertenciaVehiculo : null, TablaOrigen: "NEXO",
            VehiculoRelajado: top.Value.VehiculoRelajado);
    }

    /// <summary>
    /// Nivel exacto (las dimensiones además de municipio) y, si deja 0 filas, nivel tolerante: cada filtro se aplica solo si deja al menos una fila.
    /// Descarta Valor &lt;= 0 y toma el de mayor valor.
    /// </summary>
    private async Task<(clsFila Fila, decimal Valor, string Criterio, bool VehiculoRelajado)?> SeleccionarAsync(
        List<clsFila> filas, clsConsultaTarifaPlazaInterna c, int? pesoId, CancellationToken ct)
    {
        filas = filas.Where(f => f.Valor > 0).ToList();
        if (filas.Count == 0) return null;

        var (exactas, nivel, vehiculoRelajado) = NivelDeMatching(filas, c, pesoId, await TiposDeVehiculoAceptadosAsync(c.TipoVehiculo, ct));
        var top = ElegirMejor(exactas);
        if (top is null) return null;

        return (top, top.Valor, nivel, vehiculoRelajado);
    }

    /// <summary>Entre las que aplican: la que tiene carrocería (la de la línea) gana a la que no la tiene aunque valga menos; después, la de mayor valor.</summary>
    internal static clsFila? ElegirMejor(IEnumerable<clsFila> aplicables) =>
        aplicables.OrderByDescending(f => f.Carroceria is not null).ThenByDescending(f => f.Valor).FirstOrDefault();

    /// <summary>
    /// Códigos con los que una fila de <c>tbl_tarifas_plaza</c> puede nombrar el vehículo: el de Plaza/SAP según el mapeo (Sencillo C2 es 2; Turbo 2L1/2L3 se tarifa como 2L2)
    /// y también el propio del vehículo, porque la carga inicial de la tabla usó códigos de SICE-TAC (3S2, 2L3).
    /// </summary>
    private async Task<HashSet<string>?> TiposDeVehiculoAceptadosAsync(string? tipoVehiculo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tipoVehiculo)) return null;

        var aceptados = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { tipoVehiculo.Trim() };
        var plaza = await mapeo.PlazaAsync(tipoVehiculo, ct);
        if (plaza.Codigo is not null) aceptados.Add(plaza.Codigo);
        return aceptados;
    }

    private const string AdvertenciaVehiculo =
        "No hay tarifas del vehículo de la línea en esta ruta: el valor corresponde a otro vehículo y solo sirve de referencia.";

    internal static (List<clsFila> Filas, string Criterio, bool VehiculoRelajado) NivelDeMatching(
        List<clsFila> filas, clsConsultaTarifaPlazaInterna c, int? pesoId, IReadOnlySet<string>? tiposDeVehiculo = null)
    {
        bool LineaNegocioOk(clsFila f) => c.LineaNegocio is null || Normalizar(f.LineaNegocio) == Normalizar(c.LineaNegocio);
        bool ClaseViajeOk(clsFila f) => c.ClaseViaje is null || Normalizar(f.ClaseViaje) == Normalizar(c.ClaseViaje);
        bool ClaseContenedorOk(clsFila f) => c.ClaseContenedor is null || Normalizar(f.ClaseContenedor ?? "") == Normalizar(c.ClaseContenedor);
        bool TipoVehiculoOk(clsFila f) => c.TipoVehiculo is null
            || (tiposDeVehiculo is null ? f.TipoVehiculo == c.TipoVehiculo : f.TipoVehiculo is not null && tiposDeVehiculo.Contains(f.TipoVehiculo));
        bool PesoOk(clsFila f) => pesoId is null || f.PesoId == pesoId;

        // La carrocería es un filtro estricto que no se relaja en el nivel tolerante: una tarifa de estacas nunca se usa para una línea de furgón, y una línea sin carrocería
        // solo toma tarifas sin carrocería. Una tarifa sin carrocería aplica a cualquiera.
        filas = filas.Where(f => f.Carroceria is null || (c.Carroceria is not null && Normalizar(f.Carroceria) == Normalizar(c.Carroceria))).ToList();
        if (filas.Count == 0) return (filas, "sin filas de la carrocería de la línea", false);

        // En una devolución de contenedor la clase de contenedor es obligatoria: una fila de otra clase no cuenta.
        if (c.ClaseContenedorEstricta && c.ClaseContenedor is not null)
        {
            filas = filas.Where(ClaseContenedorOk).ToList();
            if (filas.Count == 0) return (filas, "sin filas de la clase de contenedor de la línea", false);
        }

        var exactas = filas.Where(f => LineaNegocioOk(f) && ClaseViajeOk(f) && ClaseContenedorOk(f) && TipoVehiculoOk(f) && PesoOk(f)).ToList();
        if (exactas.Count > 0) return (exactas, "nivel exacto · municipios + línea de negocio + clase de viaje + clase de contenedor + vehículo + peso", false);

        // Tolerante: cada filtro se relaja si, aplicado sobre lo que queda, no deja nada.
        var candidatos = filas;
        var aplicados = new List<string>();
        void Relajar(Func<clsFila, bool> filtro, string nombre)
        {
            var f = candidatos.Where(filtro).ToList();
            if (f.Count > 0) { candidatos = f; aplicados.Add(nombre); }
        }
        Relajar(LineaNegocioOk, "línea de negocio");
        Relajar(ClaseViajeOk, "clase de viaje");
        Relajar(ClaseContenedorOk, "clase de contenedor");
        Relajar(TipoVehiculoOk, "vehículo");
        Relajar(PesoOk, "peso");

        var criterio = aplicados.Count > 0 ? $"nivel tolerante · municipios + {string.Join(" + ", aplicados)}" : "nivel tolerante · solo municipios";
        // El vehículo se pidió pero ninguna fila lo trae: el valor es de otro vehículo.
        var vehiculoRelajado = c.TipoVehiculo is not null && !aplicados.Contains("vehículo");
        return (candidatos, criterio, vehiculoRelajado);
    }

    private async Task<int?> PesoIdAsync(decimal? peso, CancellationToken ct)
    {
        if (peso is null) return null;
        return await db.RangosPeso.AsNoTracking()
            .Where(r => r.PesoMinimo <= peso && (r.PesoMaximo == null || peso <= r.PesoMaximo))
            .Select(r => (int?)r.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Si la ruta ya trae los Id de municipio se usan directo (resolver por texto sería peor: dos ciudades pueden calzar por contención con el mismo texto).
    /// Sin Id cae a buscar el municipio cuyo nombre normalizado está contenido en el texto de la ruta, o al revés; puede devolver varios Id y se usan todos como candidatos.
    /// </summary>
    private async Task<(IReadOnlyList<int> Origen, IReadOnlyList<int> Destino)> ResolverMunicipiosAsync(
        clsConsultaTarifaPlazaInterna consulta, CancellationToken ct)
    {
        // Atajo: con los dos Id resueltos no hace falta cargar el catálogo de municipios.
        if (consulta.OrigenMunicipioId is { } oId && consulta.DestinoMunicipioId is { } dId)
            return ([oId], [dId]);

        var municipios = await cache.GetOrCreateAsync("plaza-interna:municipios", async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return await db.Municipios.AsNoTracking()
                .Select(m => new { m.Id, m.Municipio })
                .ToListAsync(ct);
        });

        // Exacto primero, contención como último recurso: "BUENAVENTURA" por contención también calza "VENTURA" y "SAN BUENAVENTURA" (Ecuador), porque tbl_municipios
        // cubre Colombia/Venezuela/Ecuador. Un municipio exacto nunca es ambiguo; si hay alguno, los de contención ni se consideran.
        List<int> Coincide(string textoNorm)
        {
            var exactos = municipios!.Where(m => Normalizar(m.Municipio) == textoNorm).Select(m => m.Id).ToList();
            if (exactos.Count > 0) return exactos;

            return municipios!
                .Where(m => { var n = Normalizar(m.Municipio); return n.Length > 0 && (textoNorm.Contains(n) || n.Contains(textoNorm)); })
                .Select(m => m.Id)
                .ToList();
        }

        var origenIds = consulta.OrigenMunicipioId is { } idOrigen ? [idOrigen] : Coincide(Normalizar(consulta.Origen));
        var destinoIds = consulta.DestinoMunicipioId is { } idDestino ? [idDestino] : Coincide(Normalizar(consulta.Destino));
        return (origenIds, destinoIds);
    }

    private static string Normalizar(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        var limpio = string.Join(' ', sb.ToString().Normalize(NormalizationForm.FormC)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return limpio.ToUpperInvariant();
    }
}
