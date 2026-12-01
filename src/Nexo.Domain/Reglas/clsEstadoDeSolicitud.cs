using Nexo.Domain.Enums;

namespace Nexo.Domain.Reglas;

/// <summary>
/// El estado de una solicitud sigue a sus líneas: si tiene al menos una y todas quedaron con flete automático (<see cref="EstadoLinea.AutoResuelta"/>) es
/// <see cref="EstadoSolicitud.Autocosteada"/>; si una Autocosteada deja de cumplirlo vuelve a <see cref="EstadoSolicitud.EnCosteo"/>. Pendiente y En Costeo
/// no cambian por sí solas y una Entregada o Descartada nunca se toca.
/// </summary>
public static class clsEstadoDeSolicitud
{
    public static bool TodasAutoResueltas(IReadOnlyCollection<EstadoLinea> lineas) =>
        lineas.Count > 0 && lineas.All(l => l == EstadoLinea.AutoResuelta);

    /// <summary>El estado que le corresponde a una solicitud en <paramref name="actual"/> con las líneas dadas (el mismo si no cambia).</summary>
    public static EstadoSolicitud Calcular(EstadoSolicitud actual, IReadOnlyCollection<EstadoLinea> lineas)
    {
        if (actual is EstadoSolicitud.Entregada or EstadoSolicitud.Descartada) return actual;

        if (TodasAutoResueltas(lineas))
            return EstadoSolicitud.Autocosteada;

        return actual == EstadoSolicitud.Autocosteada ? EstadoSolicitud.EnCosteo : actual;
    }
}
