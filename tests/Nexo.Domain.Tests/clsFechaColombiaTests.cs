using Nexo.Domain.Common;

namespace Nexo.Domain.Tests;

// La vigencia se mide por día calendario de Colombia (UTC-5): lo que vence el día D sigue vigente todo el día D y vence al empezar el día D+1.
public class clsFechaColombiaTests
{
    private static readonly TimeSpan Colombia = TimeSpan.FromHours(-5);

    private static DateTimeOffset EnColombia(int anio, int mes, int dia, int hora, int minuto = 0) =>
        new(anio, mes, dia, hora, minuto, 0, Colombia);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(12, 0)]
    [InlineData(19, 1)]
    [InlineData(23, 59)]
    public void Hoy_es_el_dia_de_Colombia_a_cualquier_hora_incluso_pasadas_las_7_pm_cuando_en_UTC_ya_es_manana(int hora, int minuto)
    {
        var ahora = EnColombia(2026, 12, 11, hora, minuto).ToUniversalTime();

        Assert.Equal(new DateOnly(2026, 12, 11), clsFechaColombia.Hoy(ahora));
    }

    [Fact]
    public void El_dia_cambia_a_la_medianoche_de_Colombia()
    {
        Assert.Equal(new DateOnly(2026, 12, 12), clsFechaColombia.Hoy(EnColombia(2026, 12, 12, 0, 1)));
    }

    [Fact]
    public void InicioDeHoy_es_la_fecha_de_Colombia_a_las_00_00()
    {
        var ahora = EnColombia(2026, 12, 11, 21, 30).ToUniversalTime(); // ya es 12-dic en UTC

        Assert.Equal(new DateTime(2026, 12, 11, 0, 0, 0), clsFechaColombia.InicioDeHoy(ahora));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(12, 0)]
    [InlineData(19, 1)]
    [InlineData(23, 59)]
    public void Un_limite_de_hoy_sigue_vigente_todo_el_dia(int hora, int minuto)
    {
        var limite = EnColombia(2026, 12, 11, 0);

        Assert.True(clsFechaColombia.SigueVigente(limite, EnColombia(2026, 12, 11, hora, minuto)));
    }

    [Fact]
    public void Un_limite_de_ayer_ya_esta_vencido_desde_las_00_01_de_hoy()
    {
        var limite = EnColombia(2026, 12, 11, 0);

        Assert.False(clsFechaColombia.SigueVigente(limite, EnColombia(2026, 12, 12, 0, 1)));
    }

    [Fact]
    public void Un_limite_con_hora_distinta_de_medianoche_tambien_se_mide_por_dia()
    {
        var limite = EnColombia(2026, 12, 11, 8, 30);

        Assert.True(clsFechaColombia.SigueVigente(limite, EnColombia(2026, 12, 11, 23, 59)));
        Assert.False(clsFechaColombia.SigueVigente(limite, EnColombia(2026, 12, 12, 0, 1)));
    }

    [Fact]
    public void Un_limite_futuro_esta_vigente()
    {
        Assert.True(clsFechaColombia.SigueVigente(EnColombia(2026, 12, 15, 0), EnColombia(2026, 12, 11, 12)));
    }
}
