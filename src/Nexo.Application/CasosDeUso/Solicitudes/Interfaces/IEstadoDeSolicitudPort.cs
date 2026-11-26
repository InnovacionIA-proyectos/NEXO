namespace Nexo.Application.CasosDeUso.Solicitudes.Interfaces;

/// <summary>Mantiene el estado de la solicitud en línea con el de sus líneas (ver <c>clsEstadoDeSolicitud</c>).</summary>
public interface IEstadoDeSolicitudPort
{
    /// <summary>
    /// Recalcula el estado con las líneas YA GUARDADAS y lo guarda si cambia: se llama después de confirmar el cambio de las líneas, para ver lo que quedó en la base.
    /// El cambio es condicional al estado que se leyó, así dos costeos que terminan a la vez no se pisan y la última línea siempre ve a todas las demás.
    /// </summary>
    Task RecalcularAsync(Guid solicitudId, CancellationToken ct);
}
