using Nexo.Infrastructure.Solicitudes.Repositorios;

namespace Nexo.Api.Tests.Costeo;

/// <summary>
/// Etiqueta de vigencia de la tarifa histórica sugerida (vigente hasta 5 días, por vencer 6 y 7, vencida desde 8). Los días se cuentan por día
/// calendario de Colombia: la etiqueta cambia a la medianoche de Bogotá y no a las 7:00 p. m., cuando en UTC ya es el día siguiente.
/// Es lógica pura, sin base de datos.
/// </summary>
public class clsVigenciaHistoricaTests
{
    private static readonly DateOnly Fecha = new(2026, 12, 6);

    private static DateTimeOffset EnColombia(int dia, int hora, int minuto) => new(2026, 12, dia, hora, minuto, 0, TimeSpan.FromHours(-5));

    [Theory]
    [InlineData(6, 0, 1, "vigente")]
    [InlineData(11, 12, 0, "vigente")]
    [InlineData(11, 19, 1, "vigente")]   // en UTC ya es el 12-dic: antes salía por_vencer
    [InlineData(11, 23, 59, "vigente")]
    [InlineData(12, 0, 1, "por_vencer")]
    [InlineData(13, 23, 59, "por_vencer")]
    [InlineData(14, 0, 1, "vencida")]
    public void La_etiqueta_cambia_a_la_medianoche_de_Colombia(int dia, int hora, int minuto, string esperada)
    {
        var ahora = EnColombia(dia, hora, minuto).ToUniversalTime();

        Assert.Equal(esperada, clsEfTarifasCosteoRepository.VigenciaHistorica(Fecha, ahora));
    }
}
