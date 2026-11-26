using Nexo.Domain.Enums;
using Nexo.Domain.Reglas;

namespace Nexo.Domain.Tests;

/// <summary>Las transiciones del estado de la solicitud, con «Autocosteada», y cómo el estado sigue a las líneas.</summary>
public class clsMaquinaEstadosSolicitudTests
{
    [Theory]
    [InlineData(EstadoSolicitud.Pendiente, EstadoSolicitud.EnCosteo)]
    [InlineData(EstadoSolicitud.Pendiente, EstadoSolicitud.Autocosteada)]
    [InlineData(EstadoSolicitud.Pendiente, EstadoSolicitud.Entregada)]
    [InlineData(EstadoSolicitud.Pendiente, EstadoSolicitud.Descartada)]
    [InlineData(EstadoSolicitud.EnCosteo, EstadoSolicitud.Autocosteada)]
    [InlineData(EstadoSolicitud.EnCosteo, EstadoSolicitud.Entregada)]
    [InlineData(EstadoSolicitud.EnCosteo, EstadoSolicitud.Descartada)]
    [InlineData(EstadoSolicitud.Autocosteada, EstadoSolicitud.EnCosteo)]
    [InlineData(EstadoSolicitud.Autocosteada, EstadoSolicitud.Entregada)]
    [InlineData(EstadoSolicitud.Autocosteada, EstadoSolicitud.Descartada)]
    public void Las_transiciones_permitidas(EstadoSolicitud desde, EstadoSolicitud hacia) =>
        Assert.True(clsMaquinaEstados.PuedeTransicionar(desde, hacia));

    [Theory]
    [InlineData(EstadoSolicitud.EnCosteo, EstadoSolicitud.Pendiente)]
    [InlineData(EstadoSolicitud.Autocosteada, EstadoSolicitud.Pendiente)]
    [InlineData(EstadoSolicitud.Entregada, EstadoSolicitud.Autocosteada)]
    [InlineData(EstadoSolicitud.Entregada, EstadoSolicitud.EnCosteo)]
    [InlineData(EstadoSolicitud.Descartada, EstadoSolicitud.Autocosteada)]
    [InlineData(EstadoSolicitud.Descartada, EstadoSolicitud.Pendiente)]
    [InlineData(EstadoSolicitud.Entregada, EstadoSolicitud.Descartada)]
    public void Las_transiciones_que_no_existen(EstadoSolicitud desde, EstadoSolicitud hacia) =>
        Assert.False(clsMaquinaEstados.PuedeTransicionar(desde, hacia));

    [Theory]
    [InlineData(EstadoSolicitud.Pendiente)]
    [InlineData(EstadoSolicitud.EnCosteo)]
    [InlineData(EstadoSolicitud.Autocosteada)]
    [InlineData(EstadoSolicitud.Entregada)]
    [InlineData(EstadoSolicitud.Descartada)]
    public void Pasar_al_mismo_estado_es_idempotente(EstadoSolicitud estado) =>
        Assert.True(clsMaquinaEstados.PuedeTransicionar(estado, estado));

    [Theory]
    [InlineData(EstadoSolicitud.Pendiente, true)]
    [InlineData(EstadoSolicitud.EnCosteo, true)]
    [InlineData(EstadoSolicitud.Autocosteada, true)]
    [InlineData(EstadoSolicitud.Entregada, false)]
    [InlineData(EstadoSolicitud.Descartada, false)]
    public void Autocosteada_sigue_siendo_editable(EstadoSolicitud estado, bool editable) =>
        Assert.Equal(editable, clsMaquinaEstados.EsEditable(estado));

    [Theory]
    [InlineData(EstadoSolicitud.Pendiente, true)]
    [InlineData(EstadoSolicitud.EnCosteo, true)]
    [InlineData(EstadoSolicitud.Autocosteada, false)]
    [InlineData(EstadoSolicitud.Entregada, false)]
    [InlineData(EstadoSolicitud.Descartada, false)]
    public void Solo_Pendiente_y_EnCosteo_estan_en_costeo(EstadoSolicitud estado, bool enCosteo) =>
        Assert.Equal(enCosteo, clsMaquinaEstados.EstaEnCosteo(estado));

    // ---- el estado sigue a las líneas

    private static readonly EstadoLinea[] Auto = [EstadoLinea.AutoResuelta, EstadoLinea.AutoResuelta];

    [Theory]
    [InlineData(EstadoSolicitud.Pendiente)]
    [InlineData(EstadoSolicitud.EnCosteo)]
    [InlineData(EstadoSolicitud.Autocosteada)]
    public void Con_todas_las_lineas_automaticas_queda_Autocosteada(EstadoSolicitud actual) =>
        Assert.Equal(EstadoSolicitud.Autocosteada, clsEstadoDeSolicitud.Calcular(actual, Auto));

    [Theory]
    [InlineData(EstadoLinea.PorCostear)]
    [InlineData(EstadoLinea.Revisada)]
    [InlineData(EstadoLinea.Rechazada)]
    public void Una_Autocosteada_con_una_linea_que_no_es_automatica_vuelve_a_EnCosteo(EstadoLinea otra) =>
        Assert.Equal(EstadoSolicitud.EnCosteo, clsEstadoDeSolicitud.Calcular(EstadoSolicitud.Autocosteada, [EstadoLinea.AutoResuelta, otra]));

    [Theory]
    [InlineData(EstadoSolicitud.Pendiente)]
    [InlineData(EstadoSolicitud.EnCosteo)]
    public void Pendiente_y_EnCosteo_no_cambian_si_alguna_linea_no_es_automatica(EstadoSolicitud actual) =>
        Assert.Equal(actual, clsEstadoDeSolicitud.Calcular(actual, [EstadoLinea.AutoResuelta, EstadoLinea.PorCostear]));

    [Theory]
    [InlineData(EstadoSolicitud.Entregada)]
    [InlineData(EstadoSolicitud.Descartada)]
    public void Una_Entregada_o_Descartada_nunca_se_toca(EstadoSolicitud actual)
    {
        Assert.Equal(actual, clsEstadoDeSolicitud.Calcular(actual, Auto));
        Assert.Equal(actual, clsEstadoDeSolicitud.Calcular(actual, [EstadoLinea.PorCostear]));
    }

    [Fact]
    public void Sin_lineas_no_hay_nada_que_autocostear()
    {
        Assert.Equal(EstadoSolicitud.Pendiente, clsEstadoDeSolicitud.Calcular(EstadoSolicitud.Pendiente, []));
        Assert.Equal(EstadoSolicitud.EnCosteo, clsEstadoDeSolicitud.Calcular(EstadoSolicitud.Autocosteada, []));
    }

    [Fact]
    public void Todos_los_cambios_que_calcula_son_transiciones_validas()
    {
        foreach (var actual in Enum.GetValues<EstadoSolicitud>())
            foreach (var lineas in new[] { Auto, [EstadoLinea.PorCostear], [EstadoLinea.Rechazada, EstadoLinea.AutoResuelta], Array.Empty<EstadoLinea>() })
                Assert.True(clsMaquinaEstados.PuedeTransicionar(actual, clsEstadoDeSolicitud.Calcular(actual, lineas)));
    }
}
