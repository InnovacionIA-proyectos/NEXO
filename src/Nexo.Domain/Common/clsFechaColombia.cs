namespace Nexo.Domain.Common;

/// <summary>La fecha de hoy en Colombia (UTC-5 fijo, sin horario de verano): el día cambia a las 00:00 de Bogotá, no a las 00:00 UTC.</summary>
public static class clsFechaColombia
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(-5);

    public static DateOnly Hoy(DateTimeOffset ahora) => DateOnly.FromDateTime(ahora.ToOffset(Offset).DateTime);
}
