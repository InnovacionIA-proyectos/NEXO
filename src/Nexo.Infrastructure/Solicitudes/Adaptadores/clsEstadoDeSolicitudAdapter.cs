using Microsoft.EntityFrameworkCore;
using Nexo.Application.CasosDeUso.Solicitudes.Interfaces;
using Nexo.Domain.Enums;
using Nexo.Domain.Reglas;
using Nexo.Infrastructure.Persistence;

namespace Nexo.Infrastructure.Solicitudes.Adaptadores;

public sealed class clsEstadoDeSolicitudAdapter(clsNexoDbContext db, TimeProvider clock) : IEstadoDeSolicitudPort
{
    public async Task RecalcularAsync(Guid solicitudId, CancellationToken ct)
    {
        var actual = await db.Solicitudes.AsNoTracking()
            .Where(s => s.Id == solicitudId).Select(s => (EstadoSolicitud?)s.Estado).FirstOrDefaultAsync(ct);
        if (actual is not { } estado) return;

        var lineas = await db.LineasSolicitud.AsNoTracking()
            .Where(l => l.SolicitudId == solicitudId).Select(l => l.EstadoLinea).ToListAsync(ct);
        var nuevo = clsEstadoDeSolicitud.Calcular(estado, lineas);
        if (nuevo == estado || !clsMaquinaEstados.PuedeTransicionar(estado, nuevo)) return;

        var ahora = clock.GetUtcNow();
        var porId = db.Solicitudes.Where(s => s.Id == solicitudId && s.Estado == estado);
        if (nuevo == EstadoSolicitud.Autocosteada)
            await porId.ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Estado, EstadoSolicitud.Autocosteada)
                .SetProperty(s => s.AutocosteadaAt, ahora)
                .SetProperty(s => s.UpdatedAt, ahora), ct);
        else
            await porId.ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Estado, nuevo)
                .SetProperty(s => s.UpdatedAt, ahora), ct);

        // La solicitud que el contexto ya tenga en memoria queda con el estado y la versión nuevos.
        var enMemoria = db.ChangeTracker.Entries<Nexo.Domain.Solicitudes.Entidades.clsSolicitud>()
            .FirstOrDefault(e => e.Entity.Id == solicitudId && e.State == EntityState.Unchanged);
        if (enMemoria is not null) await enMemoria.ReloadAsync(ct);
    }
}
