namespace Nexo.Domain.Common;

/// <summary>
/// Fechas en hora de Colombia (UTC-5 fijo, sin horario de verano): el día cambia a las 00:00 de Bogotá, no a las 00:00 UTC.
/// Regla de vigencia de todo NEXO: lo que vence el día D sigue vigente durante todo el día D y está vencido desde el día D+1.
/// </summary>
public static class clsFechaColombia
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-5);

    /// <summary>El día calendario de Colombia al que pertenece un instante (con "ahora" es la fecha de hoy).</summary>
    public static DateOnly Hoy(DateTimeOffset ahora) => DateOnly.FromDateTime(ahora.ToOffset(Offset).DateTime);

    /// <summary>Hoy en Colombia como fecha a las 00:00, para comparar contra columnas de fecha (<see cref="DateTime"/>).</summary>
    public static DateTime InicioDeHoy(DateTimeOffset ahora) => Hoy(ahora).ToDateTime(TimeOnly.MinValue);

    /// <summary>Indica si lo que vence en <paramref name="limite"/> sigue vigente en <paramref name="ahora"/>: se compara por día de Colombia, no por instante.</summary>
    public static bool SigueVigente(DateTimeOffset limite, DateTimeOffset ahora) => Hoy(limite) >= Hoy(ahora);
}
